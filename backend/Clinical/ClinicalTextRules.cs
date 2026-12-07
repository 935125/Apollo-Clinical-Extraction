// Shared lexical stoplists, normalization review thresholds, and span validity filters
// used to reject common stopwords, dosing units, and lab acronyms from medication extraction.
using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Apollo.Backend.Clinical;

/// <summary>Source validation rules; never extracts provider results.</summary>
public static class ClinicalTextRules
{
    // Threshold below which terminology normalization matches require clinician verification.
    public const double NormalizationReviewThreshold = 0.85;
    // Case-insensitive blocklist of non-drug stopwords, units, actions, and investigation acronyms.
    public static readonly FrozenSet<string> FalsePositiveStoplist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Mandatory stopword & non-drug blocklist
        "of", "for", "to", "in", "on", "at", "by", "with", "from", "as",
        "is", "was", "were", "are", "be", "been", "and", "or", "but", "not", "no",
        "the", "a", "an", "this", "that", "it", "he", "she", "they", "we", "you",
        "mg", "ml", "mcg", "tab", "cap", "inj", "syp", "po", "iv", "im",
        "od", "bd", "bid", "tid", "qid", "qd", "hs", "prn", "stat",
        "x", "rx", "dx", "hx",
        // Extended clinical & posology stopwords
        "these", "those", "its", "his", "her", "their", "per", "into", "onto", "via",
        "about", "after", "before", "during", "under", "over", "between", "through",
        "out", "up", "down", "off", "then", "than", "more", "today", "tomorrow", "yesterday",
        "tabs", "tablet", "tablets", "caps", "capsule", "capsules", "syrup", "injection",
        "µg", "ug", "g", "gm", "gms", "mEq", "mmol", "units", "unit", "iu", "puffs", "drops", "dose", "dosage",
        "sc", "sq", "sl", "oral", "orally", "topical", "topically", "tds", "qds", "qhs", "sos",
        "daily", "once", "twice", "thrice", "every", "day", "days", "week", "weeks", "month", "months", "year", "years", "nightly",
        "patient", "pt", "history", "pmh", "fhx", "hpi", "status", "post", "s/p",
        "denies", "denied", "denying", "without", "negative", "negative for", "none",
        "rule", "rule out", "ruled", "ruled out", "absence", "absence of", "free of", "refuses",
        "stopped", "discontinued", "discontinue", "held", "hold", "start", "add", "continue", "continues",
        "increase", "decrease", "order", "ordered", "prescribe", "prescribed", "advised",
        "father", "mother", "brother", "sister", "admitted", "discharged", "admission", "discharge",
        "follow", "follow-up", "review", "evaluation", "clinic", "hospital", "doctor", "dr", "dr.",
        "consolidation", "meals", "meal", "bedtime", "morning", "evening", "night", "routine",
        // Investigation acronyms that must never be classified as medications
        "cue", "rft", "kft", "u&e", "cbc", "lft", "crp", "esr", "tsh", "hba1c", "ecg", "ekg", "cxr", "usg", "ct", "mri", "echo"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Validates that a candidate medication span contains at least two alphabetic characters,
    /// is not purely punctuation/digits, and is not present in the false-positive stoplist.
    /// </summary>
    public static bool IsValidMedicationSpan(string? spanText)
    {
        if (string.IsNullOrWhiteSpace(spanText))
            return false;

        string trimmed = spanText.Trim();
        int alphaCount = 0;
        foreach (char c in trimmed)
        {
            if (char.IsLetter(c))
                alphaCount++;
        }

        if (alphaCount < 2)
            return false;

        if (FalsePositiveStoplist.Contains(trimmed))
            return false;

        if (Regex.IsMatch(trimmed, @"^[\d\s.,;:\-_/\\#*•()]+$"))
            return false;

        return true;
    }

}
