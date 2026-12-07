// Lexical rules distinguishing true investigation orders or results from conditional threshold mentions.
using System.Text.RegularExpressions;

namespace Apollo.Backend.Clinical;

/// <summary>Productive source grammars, not code assignment or model predictions.</summary>
public static class InvestigationMentionRules
{
    /// <summary>
    /// Returns true when the local scope expresses a conditional threshold rule (e.g. "if potassium exceeds 5.5")
    /// without an explicit investigation ordering verb.
    /// </summary>
    public static bool IsThreshold(string scope) => Regex.IsMatch(scope,
        @"\b(?:if|when|unless)\b[^.;\n]*\b(?:exceeds?|remains?|falls?|rises?|above|below|greater|less)\b", RegexOptions.IgnoreCase) &&
        !Regex.IsMatch(scope, @"\b(?:order|obtain|check|send|measure|repeat)\b", RegexOptions.IgnoreCase);

}
