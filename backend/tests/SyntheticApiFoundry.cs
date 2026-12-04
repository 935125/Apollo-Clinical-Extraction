using System.Text.RegularExpressions;
using Apollo.Backend.Clinical;
using Apollo.Backend.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Apollo.Backend.Tests;

/// <summary>Offline plumbing fixture only. Its source vocabulary is synthetic test data, never clinical evaluation evidence.</summary>
internal sealed class SyntheticApiFoundry : IFoundryClinicalExtractor
{
    public Task<FoundryExtraction> ExtractAsync(string source,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string[] medicines=["metformin","amlodipine","amoxicillin","Atorva","aspirin","warfarin","lisinopril","CardioShieldXL","atorvastatin","Posaconazole","Acyclovir","Levofloxacin","Ondansetron"];
        string[] tests=["complete blood count","CBC","CRP","Chest X-ray","CUE","Fasting Lipid Profile","HbA1c","Erythrocyte Sedimentation Rate (ESR)","urine albumin-creatinine ratio"];
        var spans=new List<LocalEntitySpan>();
        foreach(var (category,names) in new[]{("MEDICATION",medicines),("INVESTIGATION",tests)})
            foreach(string name in names)
                foreach(Match m in Regex.Matches(source,@"(?<![\p{L}\p{N}])"+Regex.Escape(name)+@"(?![\p{L}\p{N}])",RegexOptions.IgnoreCase))
                    if(!spans.Any(s=>m.Index>=s.Start && m.Index+m.Length<=s.End))spans.Add(new(category,m.Index,m.Index+m.Length,m.Value,null,"test_fixture"));
        var sections=ClinicalSectionDetector.Detect(source);
        CandidateEvidence Evidence(LocalEntitySpan span)
        {
            int start=source.LastIndexOf('\n',Math.Max(0,span.Start-1));start=start<0?0:start+1;
            int end=source.IndexOf('\n',span.End);end=end<0?source.Length:end;
            string quote=source[start..end];int occurrence=1,index=0;
            while((index=source.IndexOf(quote,index,StringComparison.Ordinal))>=0 && index<start){occurrence++;index+=quote.Length;}
            return new(quote,occurrence);
        }
        var medications=new List<CandidateMedication>();var investigations=new List<CandidateInvestigation>();
        foreach(var span in spans.OrderBy(s=>s.Start))
        {
            var assertion=ClinicalAssertionClassifier.Classify(source,span,spans,sections);
            if(span.Category=="MEDICATION")
            {
                var attributes=new PosologyBinder().Bind(source,span.Start,span.End,spans.Select(s=>(s.Start,s.End)).ToList());
                medications.Add(new(span.Text,attributes.Strength,attributes.Dose,ClinicalScope.DoseUnit(attributes.Dose),attributes.Route,attributes.Frequency,attributes.Duration,attributes.Formulation,null,
                    assertion.Action,assertion.LegacyStatus,Evidence(span)));
            }
            else investigations.Add(new(span.Text,null,null,assertion.LegacyStatus,assertion.LegacyStatus=="historical"?"unknown":"preliminary",Evidence(span)));
        }
        return Task.FromResult(new FoundryExtraction(new(medications,investigations,[],[],[]),new ProviderAttemptDto("foundry","synthetic-fixture","synthetic-fixture","accepted",null,1,true)));
    }
    public static void Configure(IServiceCollection services)
    {
        services.RemoveAll<IFoundryClinicalExtractor>();services.AddSingleton<IFoundryClinicalExtractor,SyntheticApiFoundry>();
        services.PostConfigure<ExtractionOptions>(o=>o.Provider="MicrosoftFoundry");
        services.PostConfigure<FoundryOptions>(o=>{o.Endpoint="https://synthetic.openai.azure.com";o.DeploymentName="synthetic-fixture";o.TargetModel="gpt-6.1-sol";o.AuthenticationMode="ApiKey";o.ApiKey="test-fixture";o.MaxRetries=0;});
    }
}
