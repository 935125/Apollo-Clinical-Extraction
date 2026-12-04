using Apollo.Backend.Clinical;
namespace Apollo.Backend.Tests;
public class Stage7ClinicalRulesTests { [Fact] public void ThresholdValidationDoesNotPromoteOrders() { Assert.True(InvestigationMentionRules.IsThreshold("Start therapy if serum marker remains elevated.")); Assert.False(InvestigationMentionRules.IsThreshold("Order serum marker if symptoms persist.")); } }
