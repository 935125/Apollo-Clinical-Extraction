// Projects validated Microsoft Foundry extraction results into legacy NER, structured medication,
// micro-card, and optional FHIR R4 bundle response contracts without invoking a second model.
using Apollo.Backend.Fhir;
using Apollo.Backend.Models;

namespace Apollo.Backend.Clinical;

/// <summary>Compatibility projection of validated Foundry fields, without a second inference path.</summary>
public static class FoundryNerProjection
{
    /// <summary>
    /// Converts a validated <see cref="ClinicalExtractionResponse"/> into a <see cref="ClinicalNERResponse"/>,
    /// preserving assertion certainty, temporality, terminology codes, micro-cards, and optional FHIR bundles.
    /// </summary>
    public static ClinicalNERResponse Map(ClinicalExtractionResponse result,ClinicalNERRequest request)
    {
        var entities=new List<ClinicalEntityResponse>();var medications=new List<StructuredMedicationResponse>();
        foreach(var medication in result.Medications)
        {
            var context=medication.Provenance!.ClinicalContext!;
            string certainty=medication.AssertionStatus=="negated"?"Negated":medication.AssertionStatus is "uncertain" or "conditional"?"Possible":"Positive";
            string? code=request.EnableGrounding && medication.Normalization.MatchedCode is { } rx ? "RxNorm:"+rx:null;
            entities.Add(new("MEDICATION",medication.Name,context.SourceStart,context.SourceEnd,null,
                Assertion:context.Assertion,Certainty:certainty,Temporality:context.Temporality,Experiencer:context.Assertion=="other_experiencer"?"Other":"Patient",
                Section:context.Section,ConceptCode:code,CanonicalName:request.EnableGrounding?medication.Normalization.DisplayName:null));
            medications.Add(new(medication.Name,[context.SourceStart,context.SourceEnd],medication.Dose,medication.Dose,medication.Frequency,
                medication.Route,medication.Duration,certainty,context.Assertion=="other_experiencer"?"Other":"Patient",code));
        }
        foreach(var investigation in result.Investigations)
        {
            var context=investigation.Provenance!.ClinicalContext!;
            entities.Add(new("INVESTIGATION",investigation.Name,context.SourceStart,context.SourceEnd,null,
                Assertion:context.Assertion,Certainty:investigation.AssertionStatus=="negated"?"Negated":"Positive",Temporality:context.Temporality,
                Experiencer:"Patient",Section:context.Section,ConceptCode:request.EnableGrounding && investigation.MatchedCode is { } loinc?"LOINC:"+loinc:null,
                CanonicalName:request.EnableGrounding?investigation.Normalization.DisplayName:null));
        }
        entities.Sort((a,b)=>a.StartChar.CompareTo(b.StartChar));
        // Disabling assertion decoration must never turn a negated or historical mention into a positive order.
        return new(entities,medications,MicroCardBuilder.Build(request.Text,entities,medications),
            request.IncludeFhir?FhirR4Mapper.ToClinicalInteroperabilityBundle(result):null,result.ExecutionDurationMs,
            result.ModelMetadata.Model,request.IncludeText?request.Text:null);
    }
}
