// Pre-inference PII/PHI zero-leakage detector and scrubber for clinical narratives.
// Blocks or redacts direct Indian/international patient identifiers (Aadhaar, ABHA, PAN, SSN, MRN,
// contact info, names, and HIPAA ages > 89) while exempting common clinical eponyms.
using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Apollo.Backend.Models;

namespace Apollo.Backend.Security;

// Thrown by ZeroLeakageValidator.Validate when one or more direct patient identifiers are detected.
public class PIILeakageException : Exception
{
    public string ErrorCode { get; } = "ERR_PII_LEAKAGE_DETECTED";
    public List<FlaggedPiiItem> Flagged { get; }
    public List<FlaggedPiiItem> FlaggedIdentifiers => Flagged;

    public PIILeakageException(string message, List<FlaggedPiiItem> flagged)
        : base(message)
    {
        Flagged = flagged;
    }
}

// Regex-based PII scanner, fail-closed validator, and redaction scrubber used before external inference or storage.
public partial class ZeroLeakageValidator
{
    // Medical eponyms that look like salutation/person names but represent diagnoses or devices rather than patient names.
    public static readonly FrozenSet<string> ClinicalEponyms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "parkinson", "parkinson's", "alzheimer", "alzheimer's",
        "st. jude", "hashimoto", "bell's palsy", "whipple",
        "crohn's", "kaposi", "hodgkin", "non-hodgkin",
        "raynaud", "barrett", "meniere", "graves"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // ========================================================================
    // Generated Regular Expressions for High-Performance Scanning
    // ========================================================================

    [GeneratedRegex(@"\b(?:https?://|www\.)[^\s<>""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b|\b(?:[0-9a-f]{1,4}:){7}[0-9a-f]{1,4}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IpAddressRegex();

    [GeneratedRegex(@"\b\d{4}[\s-]\d{4}[\s-]\d{4}\b(?!\s*\d)", RegexOptions.CultureInvariant)]
    private static partial Regex AadhaarRegex();

    [GeneratedRegex(@"\b\d{2}-\d{4}-\d{4}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex AbhaRegex();

    [GeneratedRegex(@"\b[A-Z]{5}\d{4}[A-Z]\b", RegexOptions.CultureInvariant)]
    private static partial Regex PanRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SsnRegex();

    [GeneratedRegex(@"\b(?:mrn|uhid|ip\s?(?:no|number|id)|op\s?(?:no|number|id)|patient\s+id|medical\s+record(?:\s+(?:no|number|#))?)\b\.?\s*[:#\-]?\s*[A-Za-z0-9/\-]{3,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MrnRegex();

    [GeneratedRegex(@"(?<![\w.])(?:\+?91[\s-]?)?[6-9]\d{4}[\s-]?\d{5}(?!\d)|(?<![\w.])\(?[2-9]\d{2}\)?[\s.\-]?[2-9]\d{2}[\s.\-]?\d{4}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\b(?:pin(?:\s?code)?|zip(?:\s?code)?|postal\s+code)\s*[:\-]?\s*\d{5,6}(?:-\d{4})?\b|\b\d{1,5}[A-Z]?[,/\- ]+(?:[A-Za-z0-9.']+\s+){0,5}(?:road|street|lane|marg|nagar|colony|avenue|sector|layout|apartments?|society|chowk|bazaar|enclave)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressRegex();

    // Extend the existing NAME detector; this is screening, not certified de-identification.
    [GeneratedRegex(@"(?<![\p{L}\p{M}])(?:patient(?:'s)?\s+name|pt\.?\s+name|name\s+of\s+(?:the\s+)?patient|full\s+name|first\s+name|last\s+name|\u0930\u094b\u0917\u0940\s*\u0915\u093e\s*\u0928\u093e\u092e|\u0928\u093e\u092e|\u0ba8\u0bcb\u0baf\u0bbe\u0bb3\u0bbf(?:\u0baf\u0bbf\u0ba9\u0bcd)?\s*\u0baa\u0bc6\u0baf\u0bb0\u0bcd|\u0baa\u0bc6\u0baf\u0bb0\u0bcd)\s*[:=]\s*[\p{L}\p{M}'\u2019\-]+(?:\s+[\p{L}\p{M}'\u2019\-]+){0,3}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex PatientNameLabelRegex();

    [GeneratedRegex(@"(?<![\p{L}\p{M}])(?i:mr|mrs|ms|miss|master|shri|smt|dr|prof|\u0936\u094d\u0930\u0940|\u0936\u094d\u0930\u0940\u092e\u0924\u0940|\u0ba4\u0bbf\u0bb0\u0bc1|\u0ba4\u0bbf\u0bb0\u0bc1\u0bae\u0ba4\u0bbf)\.?\s+[\p{Lu}\p{Lo}][\p{L}\p{M}'\u2019\-]+(?:\s+[\p{Lu}\p{Lo}][\p{L}\p{M}'\u2019\-]+){0,2}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex SalutationNameRegex();

    [GeneratedRegex(@"\b(?<n>\d{2,3})\s*(?:years?[- ]old|years?|yrs?|y/?o|yo|y\.o\.?)\b|\baged?\s*[:\-]?\s*(?<n>\d{2,3})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AgeRegex();

    // ========================================================================
    // Scan & Validate
    // ========================================================================

    // Scans text for direct identifier categories and returns category counts without exposing raw matched PII values.
    public static IReadOnlyList<FlaggedPiiItem> Scan(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Record(string category, int count)
        {
            if (count > 0)
            {
                counts[category] = counts.GetValueOrDefault(category, 0) + count;
            }
        }

        Record("AADHAAR", AadhaarRegex().Matches(text).Count);
        Record("ABHA", AbhaRegex().Matches(text).Count);
        Record("PAN", PanRegex().Matches(text).Count);
        Record("SSN", SsnRegex().Matches(text).Count);
        Record("EMAIL", EmailRegex().Matches(text).Count);
        Record("IP_ADDRESS", IpAddressRegex().Matches(text).Count);
        Record("URL", UrlRegex().Matches(text).Count);
        Record("MRN", MrnRegex().Matches(text).Count);
        Record("PHONE", PhoneRegex().Matches(text).Count);
        Record("GEOGRAPHIC", AddressRegex().Matches(text).Count);

        // Check for labelled patient name
        int nameMatches = PatientNameLabelRegex().Matches(text).Count;

        // Check salutation names outside eponym allowlist
        foreach (Match match in SalutationNameRegex().Matches(text))
        {
            string val = match.Value.ToLowerInvariant();
            bool isEponym = false;
            foreach (var ep in ClinicalEponyms)
            {
                if (val.Contains(ep))
                {
                    isEponym = true;
                    break;
                }
            }
            if (!isEponym)
            {
                nameMatches++;
            }
        }
        Record("NAME", nameMatches);

        // Check age > 89
        int overAgeMatches = 0;
        foreach (Match m in AgeRegex().Matches(text))
        {
            if (m.Groups["n"].Success && int.TryParse(m.Groups["n"].Value, out int age) && age > 89)
            {
                overAgeMatches++;
            }
        }
        Record("AGE>89", overAgeMatches);

        return counts.Select(kv => new FlaggedPiiItem(kv.Key, $"[{kv.Key}]", kv.Value)).ToList();
    }

    // Fail-closed gate: throws PIILeakageException if any direct patient identifier is found in the narrative.
    public static void Validate(string text)
    {
        var flagged = Scan(text);
        if (flagged.Count > 0)
        {
            int totalViolations = flagged.Sum(f => f.Count);
            throw new PIILeakageException(
                $"Direct patient identifiers detected in clinical narrative: {totalViolations} violation(s).",
                flagged.ToList()
            );
        }
    }

    // Replaces detected direct identifiers with bracketed category placeholders (e.g., [PHONE], [NAME]) for safe logging/quarantine context.
    public static string Scrub(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;

        string scrubbed = AadhaarRegex().Replace(text, "[AADHAAR]");
        scrubbed = AbhaRegex().Replace(scrubbed, "[ABHA]");
        scrubbed = PanRegex().Replace(scrubbed, "[PAN]");
        scrubbed = SsnRegex().Replace(scrubbed, "[SSN]");
        scrubbed = EmailRegex().Replace(scrubbed, "[EMAIL]");
        scrubbed = IpAddressRegex().Replace(scrubbed, "[IP_ADDRESS]");
        scrubbed = UrlRegex().Replace(scrubbed, "[URL]");
        scrubbed = MrnRegex().Replace(scrubbed, "[MRN]");
        scrubbed = PhoneRegex().Replace(scrubbed, "[PHONE]");
        scrubbed = AddressRegex().Replace(scrubbed, "[GEOGRAPHIC]");
        scrubbed = PatientNameLabelRegex().Replace(scrubbed, "[NAME]");

        scrubbed = SalutationNameRegex().Replace(scrubbed, m =>
        {
            string val = m.Value.ToLowerInvariant();
            foreach (var ep in ClinicalEponyms)
            {
                if (val.Contains(ep)) return m.Value;
            }
            return "[NAME]";
        });

        scrubbed = AgeRegex().Replace(scrubbed, m =>
        {
            if (m.Groups["n"].Success && int.TryParse(m.Groups["n"].Value, out int age) && age > 89)
            {
                return "[AGE>89]";
            }
            return m.Value;
        });

        return scrubbed;
    }
}
