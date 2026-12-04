using Apollo.Backend.Clinical;
using Apollo.Backend.Nlp;
using Apollo.Backend.Tests.Evaluation;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Apollo.Backend.Models;
using Microsoft.AspNetCore.Hosting;

namespace Apollo.Backend.Tests;

public class Stage7IntegrityTests
{

    [Fact]
    public async Task SecureRecordAccess_DeniesOtherRecordsAndUnconfiguredConnectors()
    {
        var allowed = new HashSet<string>();
        using var factory = new SecureApiFactory { AllowedRecordIds = allowed };
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SecureApiFactory.Token("ClinicalReviewer"));
        using var first = await client.PostAsJsonAsync("/api/v1/extractions", new ClinicalExtractionRequest("Plan: Start aspirin 81 mg PO daily.")); first.EnsureSuccessStatusCode();
        string ownId = (await first.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!.ExtractionId; allowed.Add(ownId);
        using var second = await client.PostAsJsonAsync("/api/v1/extractions", new ClinicalExtractionRequest("Plan: Start metformin 500 mg PO daily.")); second.EnsureSuccessStatusCode();
        string otherId = (await second.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!.ExtractionId;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/extractions/" + ownId)).StatusCode);
        foreach (string suffix in new[] { "", "/reviews", "/fhir" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/extractions/" + otherId + suffix)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/extractions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/extractions/search?q=aspirin")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Patient-ID", "allowed-record");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/extractions/other-record")).StatusCode);
        using var denied = new SecureApiFactory { DenyDataAccess = true };
        using var deniedClient = denied.CreateClient(new() { BaseAddress = new("https://localhost") });
        deniedClient.DefaultRequestHeaders.Authorization = new("Bearer", SecureApiFactory.Token("ClinicalAdministrator"));
        Assert.Equal(HttpStatusCode.NotFound, (await deniedClient.GetAsync("/api/v1/extractions/allowed-record")).StatusCode);
        using var httpClient = denied.CreateClient(new() { BaseAddress = new("http://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.BadRequest, (await httpClient.GetAsync("/api/v1/extractions/allowed-record")).StatusCode);
    }
}
