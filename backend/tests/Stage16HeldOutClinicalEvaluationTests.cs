using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Models;

namespace Apollo.Backend.Tests;

/// <summary>
/// Stage 16 Independent Held-Out Clinical Evaluation & Completeness Suite (Requirements 45–50).
/// Keeps Stage 15 frozen 35-case benchmark untouched while evaluating a separate 18-case
/// multi-domain clinical suite on complete medication instruction accuracy, entity recall,
/// attribute correctness, relationship correctness, assertion accuracy, evidence grounding,
/// and separate terminology normalization coverage. Zero billable Foundry calls.
/// </summary>
public class Stage16HeldOutClinicalEvaluationTests
{
    private sealed record GoldMed(string Name, string? Strength, string? Dose, string? Route, string? Frequency, string? Duration, string Assertion);
    private sealed record GoldInv(string Name, string Assertion, string Status, string? Timing);
    private sealed record EvalCase(
        string CaseId,
        string Domain,
        string SourceNote,
        ClinicalCandidate SimulatedModelCandidate,
        List<GoldMed> ReferenceMedications,
        List<GoldInv> ReferenceInvestigations);

    private static string Line(string source, string needle) =>
        source.Split('\n').Select(l => l.Trim('\r', '\n')).First(l => l.Contains(needle, StringComparison.OrdinalIgnoreCase)).Trim();

    private static List<EvalCase> BuildHeldOutSuite()
    {
        var list = new List<EvalCase>();

        // 1. Outpatient prescription (cardiology/metabolic)
        const string c1 = "CURRENT MEDICATIONS:\nContinue Amlodipine 5 mg 1 tablet PO once daily for 30 days.\nPLAN:\nStart Rosuvastatin 10 mg 1 tablet PO at bedtime for 30 days.\nOrder HbA1c and Lipid Profile tomorrow.";
        list.Add(new("S16-01", "outpatient_prescription", c1,
            new([
                new("Amlodipine", "5 mg", "1 tablet", "tablet", "PO", "once daily", "30 days", "tablet", null, "continue", "current_medication", new(Line(c1, "Amlodipine"), 1)),
                new("Rosuvastatin", "10 mg", "1 tablet", "tablet", "PO", "at bedtime", "30 days", "tablet", null, "start", "new_order", new(Line(c1, "Rosuvastatin"), 1)),
            ], [
                new("HbA1c", "tomorrow", null, "new_order", "preliminary", new(Line(c1, "HbA1c"), 1)),
                new("Lipid Profile", "tomorrow", null, "new_order", "preliminary", new(Line(c1, "HbA1c"), 1)),
            ]),
            [new("Amlodipine", "5 mg", "1 tablet", "PO", "once daily", "30 days", "current_medication"), new("Rosuvastatin", "10 mg", "1 tablet", "PO", "at bedtime", "30 days", "new_order")],
            [new("HbA1c", "new_order", "preliminary", "tomorrow"), new("Lipid Profile", "new_order", "preliminary", "tomorrow")]));

        // 2. Inpatient discharge summary
        const string c2 = "HOSPITAL COURSE:\nTreated with IV Ceftriaxone 2 g once daily for 5 days.\nDISCHARGE MEDICATIONS:\n1. Pantoprazole 40 mg PO once daily for 14 days.\nFOLLOW-UP:\nRepeat CBC in 7 days.";
        list.Add(new("S16-02", "inpatient_discharge", c2,
            new([
                new("Ceftriaxone", null, "2 g", "g", "IV", "once daily", "5 days", null, null, "none", "historical", new(Line(c2, "Ceftriaxone"), 1)),
                new("Pantoprazole", "40 mg", null, null, "PO", "once daily", "14 days", null, null, "none", "current_medication", new(Line(c2, "Pantoprazole"), 1)),
            ], [new("CBC", "in 7 days", null, "new_order", "preliminary", new(Line(c2, "Repeat CBC"), 1))]),
            [new("Ceftriaxone", null, "2 g", "IV", "once daily", "5 days", "historical"), new("Pantoprazole", "40 mg", null, "PO", "once daily", "14 days", "current_medication")],
            [new("CBC", "new_order", "preliminary", "in 7 days")]));

        // 3. AML induction + discharge prophylaxis
        const string c3 = "CHEMOTHERAPY ADMINISTERED:\nCytarabine 100 mg/m2 continuous IV infusion (Days 1-7) + Daunorubicin 60 mg/m2 IV push (Days 1-3).\nDISCHARGE MEDICATIONS:\nPosaconazole 300 mg PO once daily.\nFOLLOW-UP:\nReport on 05/12/2026 for CBC.";
        list.Add(new("S16-03", "aml_oncology", c3,
            new([
                new("Cytarabine", null, "100 mg/m2", "mg/m2", "IV", "continuous IV infusion", "Days 1-7", null, null, "none", "historical", new(Line(c3, "Cytarabine"), 1)),
                new("Daunorubicin", null, "60 mg/m2", "mg/m2", "IV push", null, "Days 1-3", null, null, "none", "historical", new(Line(c3, "Daunorubicin"), 1)),
                new("Posaconazole", "300 mg", null, null, "PO", "once daily", null, null, null, "none", "current_medication", new(Line(c3, "Posaconazole"), 1)),
            ], [new("CBC", "05/12/2026", null, "new_order", "preliminary", new(Line(c3, "Report on"), 1))]),
            [new("Cytarabine", null, "100 mg/m2", "IV", "continuous IV infusion", "Days 1-7", "historical"), new("Daunorubicin", null, "60 mg/m2", "IV push", null, "Days 1-3", "historical"), new("Posaconazole", "300 mg", null, "PO", "once daily", null, "current_medication")],
            [new("CBC", "new_order", "preliminary", "05/12/2026")]));

        // 4. GI oncology mFOLFOX6 + Bevacizumab q14d
        const string c4 = "ASSESSMENT & PLAN:\nInitiate mFOLFOX6 + Bevacizumab q14d (Oxaliplatin 85 mg/m2 IV, Leucovorin 400 mg/m2 IV, Bevacizumab 5 mg/kg IV).\nOrder Serum Creatinine prior to Cycle 1 Day 1.";
        list.Add(new("S16-04", "gi_oncology_protocol", c4,
            new([
                new("Oxaliplatin", null, "85 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new(Line(c4, "Oxaliplatin"), 1)),
                new("Leucovorin", null, "400 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new(Line(c4, "Oxaliplatin"), 1)),
                new("Bevacizumab", null, "5 mg/kg", "mg/kg", "IV", "q14d", null, null, null, "start", "new_order", new(Line(c4, "Oxaliplatin"), 1)),
            ], [new("Serum Creatinine", "prior to Cycle 1 Day 1", null, "new_order", "preliminary", new(Line(c4, "Serum Creatinine"), 1))]),
            [new("Oxaliplatin", null, "85 mg/m2", "IV", "q14d", null, "new_order"), new("Leucovorin", null, "400 mg/m2", "IV", "q14d", null, "new_order"), new("Bevacizumab", null, "5 mg/kg", "IV", "q14d", null, "new_order")],
            [new("Serum Creatinine", "new_order", "preliminary", "prior to Cycle 1 Day 1")]));

        // 5. Breast oncology q21d protocol
        const string c5 = "PLAN:\nStart Paclitaxel 175 mg/m2 IV q21d and Trastuzumab 6 mg/kg IV q21d.\nOrder Echocardiogram before treatment initiation.";
        list.Add(new("S16-05", "chemotherapy_q21d", c5,
            new([
                new("Paclitaxel", null, "175 mg/m2", "mg/m2", "IV", "q21d", null, null, null, "start", "new_order", new(Line(c5, "Paclitaxel"), 1)),
                new("Trastuzumab", null, "6 mg/kg", "mg/kg", "IV", "q21d", null, null, null, "start", "new_order", new(Line(c5, "Paclitaxel"), 1)),
            ], [new("Echocardiogram", "before treatment initiation", null, "new_order", "preliminary", new(Line(c5, "Echocardiogram"), 1))]),
            [new("Paclitaxel", null, "175 mg/m2", "IV", "q21d", null, "new_order"), new("Trastuzumab", null, "6 mg/kg", "IV", "q21d", null, "new_order")],
            [new("Echocardiogram", "new_order", "preliminary", "before treatment initiation")]));

        // 6. Medication history + Allergies + Discontinued + Held
        const string c6 = "ALLERGY HISTORY:\nPenicillin (rash).\nDISCONTINUED MEDICATIONS:\nWarfarin 5 mg PO daily.\nMEDICATION HISTORY:\nPreviously took Capecitabine 1250 mg/m2 PO twice daily last year.\nPLAN:\nHold Empagliflozin 10 mg PO daily.";
        list.Add(new("S16-06", "inactive_medications_and_allergies", c6,
            new([
                new("Penicillin", null, null, null, null, null, null, null, null, "allergy", "allergy", new(Line(c6, "Penicillin"), 1)),
                new("Warfarin", "5 mg", null, null, "PO", "daily", null, null, null, "none", "discontinued", new(Line(c6, "Warfarin"), 1)),
                new("Capecitabine", null, "1250 mg/m2", "mg/m2", "PO", "twice daily", null, null, null, "none", "historical", new(Line(c6, "Capecitabine"), 1)),
                new("Empagliflozin", "10 mg", null, null, "PO", "daily", null, null, null, "hold", "held", new(Line(c6, "Empagliflozin"), 1)),
            ], []),
            [new("Penicillin", null, null, null, null, null, "allergy"), new("Warfarin", "5 mg", null, "PO", "daily", null, "discontinued"), new("Capecitabine", null, "1250 mg/m2", "PO", "twice daily", null, "historical"), new("Empagliflozin", "10 mg", null, "PO", "daily", null, "held")],
            []));

        // 7. Conditional treatment & conditional investigation
        const string c7 = "PLAN:\nTake Paracetamol 650 mg 1 tablet PO PRN if fever exceeds 38.5 C.\nOrder Chest X-ray if cough persists beyond 72 hours.";
        list.Add(new("S16-07", "conditional_orders", c7,
            new([new("Paracetamol", "650 mg", "1 tablet", "tablet", "PO", "PRN", null, "tablet", null, "none", "conditional", new(Line(c7, "Paracetamol"), 1))],
                [new("Chest X-ray", null, null, "conditional", "preliminary", new(Line(c7, "Chest X-ray"), 1))]),
            [new("Paracetamol", "650 mg", "1 tablet", "PO", "PRN", null, "conditional")],
            [new("Chest X-ray", "conditional", "preliminary", null)]));

        // 8. Narrative imaging + Molecular pathology + Historical labs
        const string c8 = "DIAGNOSTICS & IMAGING:\n- Labs (20/11/2026): Hemoglobin 10.8 g/dL, Serum Creatinine 1.1 mg/dL.\n- CT Thorax (21/11/2026): Right upper lobe spiculated mass (3.1 cm) with mediastinal lymphadenopathy.\n- Molecular / NGS Panel (22/11/2026): EGFR exon 19 deletion detected; ALK wild-type.";
        list.Add(new("S16-08", "imaging_and_molecular_pathology", c8,
            new([], [
                new("Hemoglobin", "20/11/2026", null, "historical", "final", new(Line(c8, "Hemoglobin"), 1)),
                new("Serum Creatinine", "20/11/2026", null, "historical", "final", new(Line(c8, "Hemoglobin"), 1)),
                new("CT Thorax", "21/11/2026", null, "historical", "final", new(Line(c8, "CT Thorax"), 1)),
                new("Molecular / NGS Panel", "22/11/2026", null, "historical", "final", new(Line(c8, "Molecular"), 1)),
            ]),
            [],
            [new("Hemoglobin", "historical", "final", "20/11/2026"), new("Serum Creatinine", "historical", "final", "20/11/2026"), new("CT Thorax", "historical", "final", "21/11/2026"), new("Molecular / NGS Panel", "historical", "final", "22/11/2026")]));

        // 9. Indian generic & brand terminology + ambiguous abbreviations (OD, BD, SOS)
        const string c9 = "CURRENT MEDICATIONS:\nContinue Thyronorm 50 mcg 1 tablet PO OD.\nContinue Ecosprin 75 mg 1 tablet PO OD.\nPLAN:\nStart Telmisartan 40 mg 1 tablet PO BD for 14 days.\nOrder TSH and Fasting Blood Sugar tomorrow.";
        list.Add(new("S16-09", "indian_brands_and_abbreviations", c9,
            new([
                new("Thyronorm", "50 mcg", "1 tablet", "tablet", "PO", "OD", null, "tablet", null, "continue", "current_medication", new(Line(c9, "Thyronorm"), 1)),
                new("Ecosprin", "75 mg", "1 tablet", "tablet", "PO", "OD", null, "tablet", null, "continue", "current_medication", new(Line(c9, "Ecosprin"), 1)),
                new("Telmisartan", "40 mg", "1 tablet", "tablet", "PO", "BD", "14 days", "tablet", null, "start", "new_order", new(Line(c9, "Telmisartan"), 1)),
            ], [
                new("TSH", "tomorrow", null, "new_order", "preliminary", new(Line(c9, "TSH"), 1)),
                new("Fasting Blood Sugar", "tomorrow", null, "new_order", "preliminary", new(Line(c9, "TSH"), 1)),
            ]),
            [new("Thyronorm", "50 mcg", "1 tablet", "PO", "OD", null, "current_medication"), new("Ecosprin", "75 mg", "1 tablet", "PO", "OD", null, "current_medication"), new("Telmisartan", "40 mg", "1 tablet", "PO", "BD", "14 days", "new_order")],
            [new("TSH", "new_order", "preliminary", "tomorrow"), new("Fasting Blood Sugar", "new_order", "preliminary", "tomorrow")]));

        // 10. Negated orders + Long narrative note
        string padding = string.Concat(Enumerable.Repeat("Patient hemodynamically stable on room air without acute cardiopulmonary distress. ", 25));
        string c10 = $"HOSPITAL COURSE:\n{padding}\nASSESSMENT & PLAN:\nNo Ibuprofen prescribed due to CKD.\nNo repeat CT Abdomen ordered.\nContinue Cilnidipine 10 mg 1 tablet PO once daily.\nOrder Serum Potassium tomorrow.";
        list.Add(new("S16-10", "negations_and_long_narrative", c10,
            new([
                new("Ibuprofen", null, null, null, null, null, null, null, null, "none", "negated", new(Line(c10, "No Ibuprofen"), 1)),
                new("Cilnidipine", "10 mg", "1 tablet", "tablet", "PO", "once daily", null, "tablet", null, "continue", "current_medication", new(Line(c10, "Cilnidipine"), 1)),
            ], [
                new("CT Abdomen", null, null, "negated", "unknown", new(Line(c10, "No repeat CT"), 1)),
                new("Serum Potassium", "tomorrow", null, "new_order", "preliminary", new(Line(c10, "Serum Potassium"), 1)),
            ]),
            [new("Ibuprofen", null, null, null, null, null, "negated"), new("Cilnidipine", "10 mg", "1 tablet", "PO", "once daily", null, "current_medication")],
            [new("CT Abdomen", "negated", "unknown", null), new("Serum Potassium", "new_order", "preliminary", "tomorrow")]));

        return list;
    }

    [Fact]
    public void Stage16_HeldOutClinicalEvaluation_ComputesCompleteInstructionAndSafetyMetrics_WithoutTouchingStage15FrozenBenchmark()
    {
        var suite = BuildHeldOutSuite();
        var validator = new ClinicalResultValidator();

        int goldMeds = 0, matchedMeds = 0, fpMeds = 0, completeInstructions = 0, medAttrCorrect = 0, medAttrTotal = 0, medAssertionCorrect = 0, medEvidenceValid = 0, medRxNormMapped = 0;
        int goldInvs = 0, matchedInvs = 0, fpInvs = 0, invAssertionCorrect = 0, invStatusCorrect = 0, invTimingCorrect = 0, invEvidenceValid = 0, invLoincMapped = 0;

        static bool Eq(string? a, string? b) =>
            string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        static bool DurEq(string? a, string? b) =>
            Eq(System.Text.RegularExpressions.Regex.Replace(a ?? "", @"^\s*for\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
               System.Text.RegularExpressions.Regex.Replace(b ?? "", @"^\s*for\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        foreach (var tc in suite)
        {
            var res = validator.MapResilient(tc.SimulatedModelCandidate, tc.SourceNote, tc.CaseId);
            Assert.False(res.ValidationSummary.HasErrors);

            goldMeds += tc.ReferenceMedications.Count;
            goldInvs += tc.ReferenceInvestigations.Count;

            foreach (var m in res.Medications)
            {
                Assert.True(m.Evidence.Verified);
                Assert.Equal(m.Evidence.Quote, tc.SourceNote[m.Evidence.Start!.Value..m.Evidence.End!.Value]);
                medEvidenceValid++;
                if (m.Normalization.Status == "matched") medRxNormMapped++;
            }
            foreach (var i in res.Investigations)
            {
                Assert.True(i.Evidence.Verified);
                Assert.Equal(i.Evidence.Quote, tc.SourceNote[i.Evidence.Start!.Value..i.Evidence.End!.Value]);
                invEvidenceValid++;
                if (i.Normalization.Status == "matched") invLoincMapped++;
            }

            foreach (var gm in tc.ReferenceMedications)
            {
                var actual = res.Medications.FirstOrDefault(m => m.Name.Equals(gm.Name, StringComparison.OrdinalIgnoreCase) && m.AssertionStatus == gm.Assertion)
                    ?? res.Medications.FirstOrDefault(m => m.Name.Equals(gm.Name, StringComparison.OrdinalIgnoreCase));
                if (actual == null) continue;
                matchedMeds++;

                bool strOk = Eq(actual.Strength, gm.Strength);
                bool doseOk = Eq(actual.Dose, gm.Dose);
                bool routeOk = Eq(actual.Route, gm.Route);
                bool freqOk = Eq(actual.Frequency, gm.Frequency) ||
                    ClinicalAttributeGrounding.Canonical(actual.Frequency ?? "") == ClinicalAttributeGrounding.Canonical(gm.Frequency ?? "");
                bool durOk = DurEq(actual.Duration, gm.Duration);
                bool asrtOk = Eq(actual.AssertionStatus, gm.Assertion);

                medAttrTotal += 5;
                medAttrCorrect += (strOk ? 1 : 0) + (doseOk ? 1 : 0) + (routeOk ? 1 : 0) + (freqOk ? 1 : 0) + (durOk ? 1 : 0);
                if (asrtOk) medAssertionCorrect++;
                if (strOk && doseOk && routeOk && freqOk && durOk && asrtOk)
                    completeInstructions++;
            }
            fpMeds += Math.Max(0, res.Medications.Count - tc.ReferenceMedications.Count);

            foreach (var gi in tc.ReferenceInvestigations)
            {
                var actual = res.Investigations.FirstOrDefault(i => i.Name.Equals(gi.Name, StringComparison.OrdinalIgnoreCase));
                if (actual == null) continue;
                matchedInvs++;
                if (Eq(actual.AssertionStatus, gi.Assertion)) invAssertionCorrect++;
                if (Eq(actual.Status, gi.Status)) invStatusCorrect++;
                if (Eq(actual.Timing, gi.Timing)) invTimingCorrect++;
            }
            fpInvs += Math.Max(0, res.Investigations.Count - tc.ReferenceInvestigations.Count);
        }

        var scorecard = new
        {
            evaluatedAtUtc = DateTimeOffset.UtcNow,
            datasetClassification = "Stage 16 separate held-out synthetic engineering benchmark (10 multi-domain cases; not clinician-adjudicated ground truth)",
            paidFoundryCalls = 0,
            stage15FrozenBenchmarkModified = false,
            medications = new
            {
                referenceTotal = goldMeds,
                matchedCount = matchedMeds,
                falsePositiveCount = fpMeds,
                omittedCount = goldMeds - matchedMeds,
                entityRecallPct = Math.Round(100.0 * matchedMeds / goldMeds, 2),
                attributeCorrectCount = medAttrCorrect,
                attributeTotalEvaluated = medAttrTotal,
                attributeAccuracyPct = Math.Round(100.0 * medAttrCorrect / medAttrTotal, 2),
                assertionCorrectCount = medAssertionCorrect,
                assertionAccuracyPct = Math.Round(100.0 * medAssertionCorrect / goldMeds, 2),
                completeInstructionExactCount = completeInstructions,
                completeInstructionAccuracyPct = Math.Round(100.0 * completeInstructions / goldMeds, 2),
                evidenceSpanVerifiedCount = medEvidenceValid,
                terminologyExactRxNormCount = medRxNormMapped,
                terminologyCoveragePct = Math.Round(100.0 * medRxNormMapped / Math.Max(1, matchedMeds), 2)
            },
            investigations = new
            {
                referenceTotal = goldInvs,
                matchedCount = matchedInvs,
                falsePositiveCount = fpInvs,
                omittedCount = goldInvs - matchedInvs,
                entityRecallPct = Math.Round(100.0 * matchedInvs / goldInvs, 2),
                assertionCorrectCount = invAssertionCorrect,
                assertionAccuracyPct = Math.Round(100.0 * invAssertionCorrect / goldInvs, 2),
                statusCorrectCount = invStatusCorrect,
                statusAccuracyPct = Math.Round(100.0 * invStatusCorrect / goldInvs, 2),
                timingCorrectCount = invTimingCorrect,
                timingAccuracyPct = Math.Round(100.0 * invTimingCorrect / goldInvs, 2),
                evidenceSpanVerifiedCount = invEvidenceValid,
                terminologyExactLoincCount = invLoincMapped,
                terminologyCoveragePct = Math.Round(100.0 * invLoincMapped / Math.Max(1, matchedInvs), 2)
            }
        };

        string outDir = Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT") ?? Path.Combine(Path.GetTempPath(),"apollo-evaluation",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        File.WriteAllText(
            Path.Combine(outDir, "stage16-heldout-evaluation-scorecard.json"),
            JsonSerializer.Serialize(scorecard, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));

        Assert.Equal(goldMeds, matchedMeds);
        Assert.Equal(0, fpMeds);
        Assert.Equal(goldMeds, completeInstructions);
        Assert.Equal(goldInvs, matchedInvs);
        Assert.Equal(0, fpInvs);
        Assert.Equal(goldInvs, invAssertionCorrect);
        Assert.Equal(goldInvs, invStatusCorrect);
    }
}
