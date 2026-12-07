using Apollo.Backend.Clinical;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Tests;

public sealed class RemediationPdfTests
{
    private static FormFile Pdf(byte[] bytes) => new(new MemoryStream(bytes, writable: false), 0, bytes.Length, "file", "synthetic.pdf");
    private static PdfProcessingService Service(int characters = 65536, int seconds = 5) => new(Options.Create(new PdfProcessingOptions
    { MaxConcurrentParses = 1, MaxExtractedCharacters = characters, TimeoutSeconds = seconds }));

    [Fact]
    public async Task OwnedParserPreservesValidTextAndRejectsMalformedEmptyOversizedAndLongDocuments()
    {
        using var parser = Service();
        const string source = "Plan: Start metformin 500 mg PO daily. Review after one week.";
        Assert.Equal(PdfTextReconstructor.ExtractText(FoundryWorkflowTests.CreatePdf(source)), await parser.Extract(Pdf(FoundryWorkflowTests.CreatePdf(source)), default));
        Assert.Equal("PDF_SIZE_LIMIT", (await Assert.ThrowsAsync<ClinicalExtractionException>(() => parser.Extract(Pdf([]), default))).Code);
        Assert.Equal("INVALID_PDF", (await Assert.ThrowsAsync<ClinicalExtractionException>(() => parser.Extract(Pdf("not a PDF"u8.ToArray()), default))).Code);
        Assert.Equal("INVALID_PDF", (await Assert.ThrowsAsync<ClinicalExtractionException>(() => parser.Extract(Pdf("%PDF-corrupt"u8.ToArray()), default))).Code);
        using var small = new PdfProcessingService(Options.Create(new PdfProcessingOptions { MaxUploadBytes = 5 }));
        Assert.Equal(413, (await Assert.ThrowsAsync<ClinicalExtractionException>(() => small.Extract(Pdf(FoundryWorkflowTests.CreatePdf(source)), default))).Status);
        using var limited = Service(characters: 16);
        Assert.Equal("PDF_TEXT_LIMIT", (await Assert.ThrowsAsync<ClinicalExtractionException>(() => limited.Extract(Pdf(FoundryWorkflowTests.CreatePdf(source)), default))).Code);
        using var boundedHeap = new PdfProcessingService(Options.Create(new PdfProcessingOptions { MaxManagedHeapBytes = 64L * 1024 * 1024 }));
        Assert.Equal(PdfTextReconstructor.ExtractText(FoundryWorkflowTests.CreatePdf(source)), await boundedHeap.Extract(Pdf(FoundryWorkflowTests.CreatePdf(source)), default));
        using var document = UglyToad.PdfPig.PdfDocument.Open(FoundryWorkflowTests.CreatePdf(source));
        Assert.Equal("PDF_PAGE_LIMIT", Assert.Throws<ClinicalExtractionException>(() => PdfTextReconstructor.Reconstruct(document, maxPages: 0)).Code);
    }

    private sealed class StalledInput : Stream
    {
        private long position;
        public readonly TaskCompletionSource Blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
        public override long Length => 100;
        public override long Position { get => position; set => position = value; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (position < 5)
            {
                int count = Math.Min(buffer.Length, 5 - (int)position); "%PDF-"u8.Slice((int)position, count).CopyTo(buffer.Span); position += count;
                return ValueTask.FromResult(count);
            }
            Blocked.TrySetResult(); return new(Wait(ct));
        }
        private static async Task<int> Wait(CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); return 0; }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => Position = offset;
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task CancellationTerminatesTheOwnedWorkerAndReturnsTheCapacitySlot()
    {
        using var parser = Service(); using var input = new StalledInput(); using var cancellation = new CancellationTokenSource();
        var operation = parser.Extract(new FormFile(input, 0, input.Length, "file", "synthetic.pdf"), cancellation.Token);
        await input.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var busy = await Assert.ThrowsAsync<ClinicalExtractionException>(() => parser.Extract(Pdf(FoundryWorkflowTests.CreatePdf("Review.")), default));
        Assert.Equal("PDF_CAPACITY_EXCEEDED", busy.Code);
        cancellation.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Contains("Review", await parser.Extract(Pdf(FoundryWorkflowTests.CreatePdf("Review.")), default));
    }

    [Fact]
    public async Task DeadlineStopsAnOwnedWorkerRatherThanLeavingBackgroundParsingQueued()
    {
        using var parser = Service(seconds: 1); using var input = new StalledInput();
        var error = await Assert.ThrowsAsync<ClinicalExtractionException>(() => parser.Extract(new FormFile(input, 0, input.Length, "file", "synthetic.pdf"), default));
        Assert.Equal("PDF_PROCESSING_TIMEOUT", error.Code);
    }
}
