using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;

namespace Apollo.Backend.Tests;

public sealed class RemediationAccessTests
{
    [Theory]
    [InlineData("")]
    [InlineData("none")]
    [InlineData(" NONE ")]
    [InlineData("invalid.view")]
    public void EntitlementViewCannotBeDisabledOrReplacedWithAnInvalidIdentifier(string view)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ClinicalWorkspace:Ehis:AccessView"] = view
        }).Build();
        Assert.Throws<Apollo.Backend.Clinical.ClinicalExtractionException>(() => EhisRecommendationSource.OptionalView(configuration));
    }

    [Fact]
    public void MissingViewSettingUsesTheEstablishedMandatoryView()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Equal("\"apollo_clinical_access\"", EhisRecommendationSource.OptionalView(configuration));
    }

    [Fact]
    public async Task EmptyClinicalSubjectIsDeniedBeforeOpeningAnyDatabase()
    {
        var source = new EhisRecommendationSource(new ConfigurationBuilder().Build());
        Assert.Null(await source.Search(Guid.Empty, "SYN-UHID", default));
        Assert.Null(await source.SearchByOpNumber(Guid.Empty, "SYN-OP", default));
        Assert.Null(await source.Load(Guid.Empty, "SYN-UHID", "SYN-OP", "1", default));
    }
}
