using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Exports;
using Apollo.Backend.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Apollo.Backend.Tests;

// Opt-in live test plumbing only: no shared application database, broker or unrecorded paid retries.
internal static class LiveFoundryTestHost
{
    internal static void Configure(IServiceCollection services)
    {
        TestHostIsolation.DisableBackgroundMessaging(services);
        services.RemoveAll<IInferenceExecutionLedger>();services.AddSingleton<IInferenceExecutionLedger,InMemoryInferenceExecutionLedger>();
        services.RemoveAll<IClinicalExportAudit>();services.AddSingleton<IClinicalExportAudit,InMemoryClinicalExportAudit>();
        services.PostConfigure<FoundryOptions>(o=>{o.MaxRetries=0;o.MaxEvidenceRepairRetries=0;o.TimeoutSeconds=90;});
        services.AddHttpClient<IFoundryClinicalExtractor,FoundryClinicalExtractor>().AddHttpMessageHandler(()=>new PaidRequestRecorder());
    }
}

internal sealed class PaidRequestRecorder : DelegatingHandler
{
    private static readonly object Gate=new();
    private static int calls;
    private static void Write(object entry)
    {
        string directory=Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT")??throw new InvalidOperationException("Live tests require an explicit fresh evidence root.");
        Directory.CreateDirectory(directory);
        lock(Gate)File.AppendAllText(Path.Combine(directory,"paid-requests.jsonl"),JsonSerializer.Serialize(entry)+Environment.NewLine);
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if(Interlocked.Increment(ref calls)>40)throw new InvalidOperationException("Live verification request cap exceeded before dispatch.");
        string body=await request.Content!.ReadAsStringAsync(ct);
        using var parsed=JsonDocument.Parse(body);var root=parsed.RootElement;
        string id=Guid.NewGuid().ToString("N");
        string source=root.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Write(new {type="dispatch",id,at=DateTimeOffset.UtcNow,synthetic=true,endpoint=request.RequestUri!.GetLeftPart(UriPartial.Path),
            deployment=root.GetProperty("model").GetString(),sourceSha256=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))),
            maxCompletionTokens=root.GetProperty("max_completion_tokens").GetInt32()});
        var watch=Stopwatch.StartNew();
        try
        {
            var response=await base.SendAsync(request,ct);
            await response.Content.LoadIntoBufferAsync(2*1024*1024,ct);
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));var reply=json.RootElement;
            Write(new {type="receipt",id,status=(int)response.StatusCode,durationMs=watch.Elapsed.TotalMilliseconds,
                model=reply.TryGetProperty("model",out var m)?m.GetString():null,
                usage=reply.TryGetProperty("usage",out var u)?u.Clone():(JsonElement?)null,estimatedCostUsd=(double?)null});
            return response;
        }
        catch(Exception error){Write(new {type="uncertain",id,durationMs=watch.Elapsed.TotalMilliseconds,error=error.GetType().Name,estimatedCostUsd=(double?)null});throw;}
    }
}
