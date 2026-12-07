using System.Net;
using System.Net.Http.Json;
using Apollo.Backend.Models;
using Apollo.Backend.Security;

namespace Apollo.Backend.Tests;

// All names are explicitly fictional; no fixture is sent to a live service.
public sealed class RemediationPrivacyTests
{
    [Theory]
    [InlineData("Patient name: काल्पनिक व्यक्ति\nReview after one week.")]
    [InlineData("नाम: काल्पनिक व्यक्ति\nContinue treatment.")]
    [InlineData("பெயர்: கற்பனை நபர்\nReview after one week.")]
    [InlineData("Patient name: கற்பனை நபர்\nReview.")]
    public async Task MultilingualLabelledNamesAreBlockedWithoutChangingSourceOrCallingFoundry(string note)
    {
        string original = note;
        Assert.Contains(ZeroLeakageValidator.Scan(note), item => item.Type == "NAME");
        Assert.Throws<PIILeakageException>(() => ZeroLeakageValidator.Validate(note));
        Assert.Equal(original, note);
        using var factory = new FoundryFactory(); using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/extractions", new ClinicalExtractionRequest(note));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode); Assert.Equal(0, factory.Azure.Calls);
        Assert.DoesNotContain(note, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("हिंदी clinical follow-up: Review after one week.")]
    [InlineData("தமிழ் clinical advice: Continue walking daily.")]
    [InlineData("Dr. Parkinson's disease assessment. MR imaging reviewed. Review after one week.")]
    public void OrdinaryMixedLanguageClinicalTextAndEponymsRemainUnmodified(string note)
    {
        Assert.DoesNotContain(ZeroLeakageValidator.Scan(note), item => item.Type == "NAME");
        ZeroLeakageValidator.Validate(note);
    }
}
