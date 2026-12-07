using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Clinical;

public sealed class PdfProcessingOptions
{
    public int MaxUploadBytes { get; set; } = 20 * 1024 * 1024;
    public int MaxPages { get; set; } = 100;
    public int MaxExtractedCharacters { get; set; } = 65536;
    public int TimeoutSeconds { get; set; } = 20;
    public int MaxConcurrentParses { get; set; } = 2;
    public long MaxManagedHeapBytes { get; set; } = 256L * 1024 * 1024;
}

public sealed record PdfWorkerResult(string? Text, string? Code, int Status);

// Parse in an owned subprocess so cancellation/deadlines can stop PdfPig even inside a synchronous parser call.
// Documents travel over redirected pipes, never a caller-supplied filesystem path or diagnostic log.
public sealed class PdfProcessingService : IDisposable
{
    private readonly PdfProcessingOptions options;
    private readonly SemaphoreSlim capacity;
    public PdfProcessingService(IOptions<PdfProcessingOptions> configured)
    {
        options = configured.Value;
        if (options.MaxUploadBytes is < 5 or > 20 * 1024 * 1024 || options.MaxPages is < 1 or > 1000
            || options.MaxExtractedCharacters is < 1 or > 65536 || options.TimeoutSeconds is < 1 or > 60
            || options.MaxConcurrentParses is < 1 or > 4 || options.MaxManagedHeapBytes is < 64L * 1024 * 1024 or > 1024L * 1024 * 1024)
            throw new OptionsValidationException("PdfProcessing", typeof(PdfProcessingOptions), ["Invalid PDF resource limits."]);
        capacity = new(options.MaxConcurrentParses, options.MaxConcurrentParses);
    }

    public async Task<string> Extract(IFormFile file, CancellationToken ct)
    {
        if (file.Length is < 5 || file.Length > options.MaxUploadBytes)
            throw new ClinicalExtractionException("PDF_SIZE_LIMIT", file.Length > options.MaxUploadBytes ? 413 : 400, "The PDF is empty or exceeds the configured upload limit.");
        if (!await capacity.WaitAsync(0, ct)) throw new ClinicalExtractionException("PDF_CAPACITY_EXCEEDED", 503, "PDF processing is busy. Retry later.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        using var process = new Process { StartInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
        bool started = false;
        Task<string>? output = null, errors = null;
        try
        {
            await using var source = file.OpenReadStream();
            byte[] magic = new byte[5]; await source.ReadExactlyAsync(magic, deadline.Token);
            if (!magic.AsSpan().SequenceEqual("%PDF-"u8)) throw new ClinicalExtractionException("INVALID_PDF", 400, "Upload a valid PDF document.");
            process.StartInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
            process.StartInfo.ArgumentList.Add("--pdf-worker");
            process.StartInfo.ArgumentList.Add(options.MaxPages.ToString(CultureInfo.InvariantCulture));
            process.StartInfo.ArgumentList.Add(options.MaxExtractedCharacters.ToString(CultureInfo.InvariantCulture));
            process.StartInfo.ArgumentList.Add(options.MaxManagedHeapBytes.ToString(CultureInfo.InvariantCulture));
            // Per-object-heap overrides take precedence, so the owned worker must not inherit them.
            foreach (string name in process.StartInfo.Environment.Keys.Where(k =>
                k.StartsWith("DOTNET_GCHeapHardLimit", StringComparison.OrdinalIgnoreCase)
                || k.StartsWith("COMPlus_GCHeapHardLimit", StringComparison.OrdinalIgnoreCase)).ToArray())
                process.StartInfo.Environment.Remove(name);
            process.StartInfo.Environment["DOTNET_GCHeapHardLimit"] = options.MaxManagedHeapBytes.ToString("X", CultureInfo.InvariantCulture);
            started = process.Start();
            output = ReadBounded(process.StandardOutput, options.MaxExtractedCharacters * 6 + 4096, deadline.Token);
            errors = ReadBounded(process.StandardError, 4096, deadline.Token);
            await process.StandardInput.BaseStream.WriteAsync(BitConverter.GetBytes((int)file.Length), deadline.Token);
            await process.StandardInput.BaseStream.WriteAsync(magic, deadline.Token);
            await source.CopyToAsync(process.StandardInput.BaseStream, deadline.Token);
            process.StandardInput.Close();
            string json = await output; _ = await errors;
            await process.WaitForExitAsync(deadline.Token);
            if (process.ExitCode != 0) throw new ClinicalExtractionException("PDF_PROCESSING_FAILED", 422, "This PDF could not be processed within the configured resource limits.");
            var result = JsonSerializer.Deserialize<PdfWorkerResult>(json) ?? throw new JsonException();
            if (result.Status != 200) throw new ClinicalExtractionException(result.Code ?? "INVALID_PDF", result.Status,
                result.Code == "OCR_REQUIRED" ? "No embedded text was found. Upload a text-based PDF or paste the note." : "This PDF is unsupported or exceeds the configured processing limits.");
            return result.Text ?? "";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new ClinicalExtractionException("PDF_PROCESSING_TIMEOUT", 422, "The PDF exceeded the processing deadline. Use a smaller text-based document."); }
        catch (Exception error) when (error is IOException or JsonException or System.ComponentModel.Win32Exception)
        { throw new ClinicalExtractionException("PDF_PROCESSING_FAILED", 503, "PDF processing could not complete. No extraction was submitted."); }
        finally
        {
            try
            {
                if (started)
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { /* Worker exited during termination. */ }
                    // Hold capacity until the owned worker has actually terminated, then observe pipe tasks.
                    await process.WaitForExitAsync(CancellationToken.None);
                    deadline.Cancel();
                    if (output is not null && errors is not null)
                        try { await Task.WhenAll(output, errors); }
                        catch (Exception error) when (error is IOException or OperationCanceledException) { /* Already represented by the safe processing error. */ }
                }
            }
            finally { capacity.Release(); }
        }
    }

    private static async Task<string> ReadBounded(StreamReader reader, int maximum, CancellationToken ct)
    {
        var result = new StringBuilder(); var buffer = new char[4096]; int count;
        while ((count = await reader.ReadAsync(buffer, ct)) > 0)
        {
            if (result.Length + count > maximum) throw new IOException("PDF worker output limit exceeded.");
            result.Append(buffer, 0, count);
        }
        return result.ToString();
    }

    internal static async Task<int> RunWorker(string[] arguments)
    {
        PdfWorkerResult result;
        try
        {
            if (arguments.Length != 4 || !int.TryParse(arguments[1], out int pages) || pages is < 1 or > 1000
                || !int.TryParse(arguments[2], out int characters) || characters is < 1 or > 65536
                || !long.TryParse(arguments[3], out long heapBytes) || heapBytes is < 64L * 1024 * 1024 or > 1024L * 1024 * 1024
                || !Environment.Is64BitProcess || GC.GetGCMemoryInfo().TotalAvailableMemoryBytes > heapBytes) return 2;
            using var input = new BinaryReader(Console.OpenStandardInput());
            int length = input.ReadInt32(); if (length is < 5 or > 20 * 1024 * 1024) return 2;
            byte[] bytes = input.ReadBytes(length); if (bytes.Length != length) return 2;
            using var stream = new MemoryStream(bytes, writable: false);
            var parsed = PdfTextReconstructor.Reconstruct(stream, pages, characters);
            result = string.IsNullOrWhiteSpace(parsed.ReconstructedText) ? new(null, "OCR_REQUIRED", 422) : new(parsed.ReconstructedText, null, 200);
        }
        catch (ClinicalExtractionException error) { result = new(null, error.Code, error.Status); }
        catch (Exception) { result = new(null, "INVALID_PDF", 400); }
        await Console.Out.WriteAsync(JsonSerializer.Serialize(result));
        return 0;
    }

    public void Dispose() => capacity.Dispose();
}
