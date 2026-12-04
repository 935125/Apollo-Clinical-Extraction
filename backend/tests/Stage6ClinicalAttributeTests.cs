using Apollo.Backend.Clinical;

namespace Apollo.Backend.Tests;

public class Stage6ClinicalAttributeTests
{
    [Fact]
    public void MissingNeighbourEntity_CannotSupplyMedicationAttributes()
    {
        const string source = "Start aspirin, and start unknownDrug 50 mg PO twice daily for 4 days.";
        var bound = new PosologyBinder().Bind(source, 6, 13, [(6,13)]);
        Assert.Null(bound.Strength); Assert.Null(bound.Route);
        Assert.Null(bound.Frequency); Assert.Null(bound.Duration);
    }

    [Theory]
    [InlineData("Start aspirin 81 mg 1 tablet PO every 8 hours as needed for pain.", "every 8 hours as needed")]
    [InlineData("Start aspirin 81 mg 1 tablet PO once weekly on Mondays, never daily.", "WEEKLY")]
    public void PrnAndWeeklyInstructionsRemainDistinct(string source, string expected)
    {
        int start = source.IndexOf("aspirin", StringComparison.Ordinal);
        Assert.Equal(expected, new PosologyBinder().Bind(source, start, start+7, [(start,start+7)]).Frequency);
    }
}
