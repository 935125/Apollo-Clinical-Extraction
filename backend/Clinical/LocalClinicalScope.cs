// Entity-local sentence, attribute-window, and assertion-scope calculators that isolate sibling entities
// and mask balanced parenthetical modifiers while preserving exact UTF-16 character offsets.
using System.Text.RegularExpressions;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Computes bounded character spans and clinical assertion scopes around individual entity mentions
/// so neighboring drugs or tests do not cross-contaminate posology or assertion cues.
/// </summary>
public static class LocalClinicalScope
{
    internal const string Actions = @"\b(?:start(?:ed)?|initiat\w*|prescrib\w*|add(?:ed)?|giv(?:e|en)|administer\w*|continu(?:e|es|ed|ing)|stop(?:ped)?|discontinu\w*|withh(?:old|eld)|hold|held|avoid|increas\w*|decreas\w*|taper\w*|order\w*|obtain|repeat|check|send)\b";

    /// <summary>
    /// Case-insensitive, culture-invariant regex convenience helper.
    /// </summary>
    public static bool Has(string text, string pattern) =>
        Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Replaces balanced parenthetical remarks "(...)" within a slice with spaces of identical UTF-16 length
    /// so parenthetical modifiers on one medication (e.g., "(held 2 days prior to dental procedure, restarting today)"
    /// or "(documented severe penicillin allergy)") never leak action/comma boundaries onto adjacent siblings,
    /// while preserving 1:1 character offsets and leaving unclosed regimen headers ("mFOLFOX6 q14d (") intact.
    /// </summary>
    public static string MaskBalancedParentheses(string slice)
    {
        if (string.IsNullOrEmpty(slice) || !slice.Contains('(') || !slice.Contains(')'))
            return slice;

        char[] chars = slice.ToCharArray();
        var openStack = new Stack<int>();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '(')
            {
                openStack.Push(i);
            }
            else if (chars[i] == ')' && openStack.Count > 0)
            {
                int openIdx = openStack.Pop();
                for (int k = openIdx; k <= i; k++)
                {
                    if (chars[k] is not ('\r' or '\n'))
                        chars[k] = ' ';
                }
            }
        }
        return new string(chars);
    }

    /// <summary>
    /// Finds the enclosing single-line sentence span around the given character range.
    /// </summary>
    public static (int Start, int End) Sentence(string source, int start, int end)
    {
        bool Break(int i) => source[i] is '\r' or '\n' or ';' or '!' or '?' ||
            source[i] == '.' && (i + 1 == source.Length || char.IsWhiteSpace(source[i + 1]));
        int left = start, right = end;
        while (left > 0 && !Break(left - 1)) left--;
        while (right < source.Length && !Break(right)) right++;
        return (left, right);
    }

    private static bool IsInsideBalancedParentheses(string slice, int relStart, int relEnd)
    {
        if (relStart < 0 || relEnd > slice.Length || relStart >= relEnd)
            return false;
        string masked = MaskBalancedParentheses(slice);
        for (int i = relStart; i < relEnd; i++)
        {
            if (masked[i] != ' ')
                return false;
        }
        return slice[relStart..relEnd].Any(c => !char.IsWhiteSpace(c));
    }

    private static bool IsSubordinateLabConditionOnMedication(string source, LocalEntitySpan entity, LocalEntitySpan candidateNext)
    {
        if (entity.Category == "INVESTIGATION" || candidateNext.Category != "INVESTIGATION")
            return false;
        if (candidateNext.Start < entity.End)
            return false;
        string between = source[entity.End..candidateNext.Start];
        // e.g. "hold aspirin 75 mg pending INR check today" or "do not restart telmisartan until repeat K+ and creatinine reviewed"
        return Has(between, @"\b(?:pending|until|after|once|guided\s+by|based\s+on)\b") &&
               !Has(between, @"\b(?:and\s+order|;\s*order)\b");
    }

    /// <summary>
    /// Computes the tight attribute-binding character range for a single entity by trimming at sibling entity
    /// boundaries and action verbs while allowing subordinate lab conditions on medications (e.g. "pending INR").
    /// </summary>
    public static (int Start, int End) Attributes(string source, LocalEntitySpan entity, IReadOnlyList<LocalEntitySpan> all)
    {
        var (left, right) = Sentence(source, entity.Start, entity.End);
        string preSlice = source[left..entity.Start];

        var previous = all
            .Where(e => e.End <= entity.Start && e.End > left &&
                        !IsInsideBalancedParentheses(preSlice, e.Start - left, e.End - left))
            .MaxBy(e => e.End);

        if (previous != null)
        {
            string rawGap = source[previous.End..entity.Start];
            string maskedGap = MaskBalancedParentheses(rawGap);
            var markers = Regex.Matches(maskedGap, @"\b(?:and|but|while|whereas)\b|[,+]", RegexOptions.IgnoreCase);
            left = markers.Count > 0 ? previous.End + markers[^1].Index + markers[^1].Length : entity.Start;
            var action = Regex.Matches(maskedGap, Actions, RegexOptions.IgnoreCase);
            if (action.Count > 0)
            {
                Match? validAction = action.Cast<Match>().LastOrDefault(m =>
                    !Has(maskedGap[..m.Index], @"\b(?:pending|until|prior\s+to|before|after)\s+(?:[A-Za-z0-9+/]+\s+){0,2}$"));
                if (validAction != null)
                    left = previous.End + validAction.Index;
            }
        }

        string postSentenceSlice = source[entity.End..right];
        var next = all
            .Where(e => e.Start >= entity.End && e.Start < right &&
                        !IsInsideBalancedParentheses(postSentenceSlice, e.Start - entity.End, e.End - entity.End) &&
                        !IsSubordinateLabConditionOnMedication(source, entity, e))
            .MinBy(e => e.Start);

        if (next != null)
        {
            right = next.Start;
            string maskedPost = MaskBalancedParentheses(source[entity.End..right]);
            var actions = Regex.Matches(maskedPost, Actions, RegexOptions.IgnoreCase);
            foreach (Match m in actions)
            {
                // Ignore subordinate lab verbs such as "pending INR check" or "until repeat K+"
                if (Has(maskedPost[..m.Index], @"\b(?:pending|until|prior\s+to|before|after)\s+(?:[A-Za-z0-9+/]+\s+){0,3}$"))
                    continue;
                right = entity.End + m.Index;
                break;
            }
        }
        return (left, right);
    }

    /// <summary>
    /// Builds the effective lexical scope used for assertion classification by combining the entity's attribute window
    /// with inherited sentence-leading list headers/verbs and shared trailing conditionals when syntactically valid.
    /// </summary>
    public static string AssertionScope(string source, LocalEntitySpan entity, IReadOnlyList<LocalEntitySpan> all)
    {
        var range = Attributes(source, entity, all);
        var sentence = Sentence(source, entity.Start, entity.End);
        string local = source[range.Start..range.End];

        if (range.Start > sentence.Start)
        {
            // Coordinated lists may inherit a genuine sentence/list-leading action, negation, or home-med header,
            // never a parenthetical remark or a post-modifier ("if fever > 38.5C") belonging to an earlier drug.
            string maskedPrefix = MaskBalancedParentheses(source[sentence.Start..range.Start]);
            int firstEntityInSentence = all
                .Where(e => e.Start >= sentence.Start && e.Start <= entity.Start)
                .Select(e => e.Start)
                .DefaultIfEmpty(entity.Start)
                .Min();
            string sentenceLeadBeforeFirstEntity = source[sentence.Start..Math.Clamp(firstEntityInSentence, sentence.Start, source.Length)];

            if (!Has(MaskBalancedParentheses(source[range.Start..entity.Start]), Actions))
            {
                if (Has(sentenceLeadBeforeFirstEntity, @"\b(?:current\s+(?:home\s+)?med(?:ication)?s?\b|home\s+med(?:ication)?s?\b)"))
                {
                    local = "current home meds " + local;
                }
                else
                {
                    // Sentence-leading conditionals ("If ..., start X and Y") may only come from before the first entity.
                    var leadCond = Regex.Matches(sentenceLeadBeforeFirstEntity, @"\b(?:if|unless|when(?!\s+(?:required|needed)\b)|consider)\b", RegexOptions.IgnoreCase);
                    var cues = Regex.Matches(
                        maskedPrefix,
                        Actions + @"|\b(?:not taking|no|denies|previously|historical|allergic to|report|attend|scheduled|booked)\b",
                        RegexOptions.IgnoreCase);

                    if (cues.Count > 0)
                        local = cues[^1].Value + " " + local;
                    else if (leadCond.Count > 0)
                        local = leadCond[^1].Value + " " + local;
                }
            }
        }

        if (range.End < sentence.End && !Has(MaskBalancedParentheses(source[entity.End..sentence.End]), Actions))
        {
            // Coordinated items governed by a single verb (e.g., "Order CBC and ESR if erythema spreads") share a trailing conditional clause,
            // UNLESS an intervening sibling carries its own independent medication posology (e.g., "Ondansetron 4 mg SOS..., paracetamol 650 mg SOS if fever > 38.5C").
            string tailSlice = source[range.End..sentence.End];
            var trailingCond = Regex.Match(tailSlice, @"\b(?:if|unless|when(?!\s+(?:required|needed)\b)|depending on)\b[^\r\n;]*", RegexOptions.IgnoreCase);
            if (trailingCond.Success)
            {
                string interveningBeforeCond = tailSlice[..trailingCond.Index];
                bool interveningHasOwnPosology = Has(
                    interveningBeforeCond,
                    @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|µg|ug|g|mL|units?|IU)\b|\b(?:SOS|PRN|as\s+needed|once\s+daily|twice\s+daily|BD|BID|TDS|TID|QID)\b");
                if (!interveningHasOwnPosology)
                {
                    string condValue = trailingCond.Value;
                    int commaAndIdx = Regex.Match(condValue, @",\s*(?:and\s+)?[A-Za-z]+\s+\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|units?)", RegexOptions.IgnoreCase) is { Success: true } cm
                        ? cm.Index : condValue.Length;
                    local = local + " " + condValue[..commaAndIdx];
                }
            }
        }

        return local;
    }
}
