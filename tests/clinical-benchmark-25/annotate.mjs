// Independent rule-assisted annotation pass over final authored text.
// Uses no Apollo recognizer, extraction output, response fixture or model call.
// Provisional source labels; qualified clinical adjudication has NOT occurred.
import fs from 'node:fs';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
const root=path.dirname(fileURLToPath(import.meta.url));
const manifest=JSON.parse(fs.readFileSync(path.join(root,'manifest.json'),'utf8'));
if(fs.existsSync(path.join(root,'annotations','freeze.json')))throw Error('Annotations are frozen. Do not overwrite references after evaluation.');
const meds=[
['Metformin','Glycomet'],['Amlodipine'],['Telmisartan','Telma'],['Empagliflozin','Jardiance'],['Glimepiride'],['Insulin glargine'],['Atorvastatin','Atorva'],['Ibuprofen'],
['Cytarabine'],['Daunorubicin'],['Midostaurin'],['Posaconazole'],['Acyclovir'],['Allopurinol'],['Cefepime'],['Ondansetron'],['Oxaliplatin'],['Leucovorin'],['Fluorouracil','5-FU','5-fluorouracil'],['Bevacizumab'],['Metoclopramide'],['Capecitabine'],['Cetuximab'],
['Piperacillin-tazobactam'],['Vancomycin'],['Ceftriaxone'],['Norepinephrine','Noradrenaline'],['Paracetamol','Dolo','Acetaminophen'],['Pantoprazole'],['Meropenem'],['Apixaban'],['Aspirin','Ecosprin'],['Clopidogrel'],['Bisoprolol'],['Furosemide'],['Warfarin'],['Enoxaparin'],
['Sevelamer'],['Sodium bicarbonate'],['Epoetin alfa','Erythropoietin'],['Diclofenac'],['Gabapentin'],['Calcitriol'],['Amoxicillin'],['Salbutamol','Albuterol'],['Prednisolone'],['Azithromycin'],['Cetirizine'],['Montelukast'],['Folic acid'],['Ferrous sulfate','Ferrous sulphate'],['Calcium carbonate'],['Labetalol'],['Enalapril'],['Doxylamine'],['Nitrofurantoin'],['Misoprostol'],
['Levetiracetam'],['Lamotrigine'],['Lorazepam'],['Carbamazepine'],['Midazolam'],['Lacosamide'],['Phenytoin'],['Budesonide'],['Isoniazid'],['Rifampicin'],['Pyrazinamide'],['Ethambutol'],['Levofloxacin'],['Lactulose'],['Rifaximin'],['Spironolactone'],['Carvedilol'],['Diazepam'],['Propofol'],['Fentanyl'],['Cefuroxime'],['Amoxicillin-clavulanate'],
['Penicillin'],['Cotrimoxazole','Trimethoprim-sulfamethoxazole'],['Erythromycin'],['Doxycycline'],['Adrenaline','Epinephrine'],['Cefazolin'],['Methylprednisolone'],['Cholecalciferol'],['Dexamethasone'],['Azathioprine'],['Cyanocobalamin'],['Packed red blood cells'],['Iron sucrose'],['Tranexamic acid'],['Cefotaxime'],['Ceftazidime-avibactam'],['Methotrexate'],['Linezolid'],
['Carboplatin'],['Pemetrexed'],['Pembrolizumab'],['Osimertinib'],['Docetaxel'],['Loperamide'],['Erlotinib'],['Levothyroxine','Thyronorm'],['Carbimazole'],['Propranolol'],['Liothyronine'],['Sertraline'],['Quetiapine'],['Clonazepam'],['Fluoxetine'],['Olanzapine'],['Hydroxyzine'],['Lithium'],['Hydroxychloroquine'],['Sulfasalazine'],['Adalimumab'],['Etanercept'],['Lidocaine'],['Tetanus toxoid'],['Hydrochlorothiazide'],['Irinotecan']];
const invs=[['HbA1c'],['Fasting Blood Sugar','FBS'],['Postprandial Blood Sugar','PPBS'],['Serum Creatinine'],['Serum Potassium'],['Urine Albumin Creatinine Ratio'],['Lipid Profile'],['ECG','Electrocardiogram'],['Bone Marrow Aspiration'],['Bone Marrow Biopsy'],['CBC','Complete Blood Count'],['Blood Culture'],['CEA'],['CT Chest Abdomen Pelvis'],['KRAS Mutation Analysis'],['Liver Function Test'],['Urine Protein'],['Urine Culture'],['Serum Lactate'],['Echocardiogram','Echocardiography'],['INR'],['Upper GI Endoscopy'],['Serum Calcium'],['CRP'],['Chest X-ray','CXR'],['Serum Sodium'],['Throat Culture'],['CT Chest'],['Obstetric Ultrasound'],['Oral Glucose Tolerance Test'],['TSH'],['MRI Brain'],['EEG'],['Carbamazepine Level'],['CT Brain'],['Sputum AFB Smear'],['CBNAAT'],['Sputum Culture'],['CT Pulmonary Angiography'],['Ultrasound Abdomen'],['Diagnostic Paracentesis'],['Histopathology'],['Wound Culture'],['CT Abdomen'],['Serum Tryptase'],['Skin Prick Test'],['Drug Provocation Test'],['Bone Mineral Density'],['Bronchoscopy'],['Serum Ferritin'],['Iron Studies'],['Reticulocyte Count'],['Vitamin B12'],['Stool Occult Blood'],['MRI Spine'],['EGFR Mutation Analysis'],['Tissue Biopsy'],['Free T4'],['Thyroid Ultrasound'],['Lithium Level'],['Hepatitis B Surface Antigen'],['Quantiferon TB Gold'],['MRI Hand'],['X-ray Ankle'],['Renal Function Test','RFT']];
const escape=s=>s.replace(/[.*+?^${}()|[\]\\]/g,'\\$&');
const sha=s=>createHash('sha256').update(s).digest('hex');
const evidence=(text,start,end)=>({quote:text.slice(start,end),start,end,offsetEncoding:'UTF-16'});
function mentions(fragment,catalog){
  const all=[];
  for(const group of catalog)for(const alias of group){
    const r=new RegExp(`(?<![A-Za-z0-9-])${escape(alias)}(?![A-Za-z0-9-])`,'gi');
    for(const m of fragment.matchAll(r))all.push({group,alias,start:m.index,end:m.index+m[0].length});
  }
  // Longest phrase wins over its component names; brand + explicit generic is one entity.
  all.sort((a,b)=>(b.end-b.start)-(a.end-a.start));
  const accepted=[];
  for(const m of all)if(!accepted.some(a=>a.start<m.end&&a.end>m.start))accepted.push(m);
  const groups=new Map();
  for(const m of accepted.sort((a,b)=>a.start-b.start))if(!groups.has(m.group[0]))groups.set(m.group[0],m);
  return [...groups.values()];
}
function classify(s,med){
  if(/Unclear whether/i.test(s))return {assertion:'uncertain',temporality:'unspecified',intent:'uncertain'};
  if(/is listed as an allergy/i.test(s))return {assertion:'allergy',temporality:'past',intent:'allergy'};
  if(/\bNo (?:repeat )?/i.test(s.slice(0,50)))return {assertion:'negated',temporality:'unspecified',intent:'negated'};
  if(/\bPreviously\b/i.test(s))return {assertion:'historical',temporality:'past',intent:'historical'};
  if(!med&&/\bperformed\b/i.test(s))return {assertion:'historical',temporality:'past',intent:'completed'};
  if(/\b(?:If|Consider|Plan)\b/i.test(s.slice(0,70))||!med&&/\bif\b/i.test(s))return {assertion:'conditional',temporality:'future',intent:'conditional'};
  if(/\bHold\b/i.test(s.slice(0,65)))return {assertion:'held',temporality:'current',intent:'held'};
  if(/\bStop\b/i.test(s.slice(0,65)))return {assertion:'discontinued',temporality:'past',intent:'discontinued'};
  if(/\bContinue\b/i.test(s.slice(0,65)))return {assertion:'current_medication',temporality:'current',intent:'continued'};
  return {assertion:'new_order',temporality:med?'current':'future',intent:med?'new':'ordered'};
}
const doseRe=/\b\d+(?:\.\d+)?\s*(?:mg\/m2|mg\/kg(?:\/min)?|mcg\/kg\/min|mcg|mg|g|mL|units?|puffs?|%)(?![A-Za-z0-9])/gi;
const freqRe=/\b(?:once weekly|twice weekly|once daily|twice daily|three times daily|four times daily|each morning|each evening|at bedtime|every \d+ (?:hours|days)|continuous IV infusion|OD|BD|HS|SOS|PRN)\b/gi;
const frequency=s=>({OD:'once daily',BD:'twice daily',HS:'at bedtime',SOS:'PRN'}[s]??s);
fs.mkdirSync(path.join(root,'annotations'),{recursive:true});
const frozen=[];
for(const c of manifest.cases){
  const text=fs.readFileSync(path.join(root,c.file),'utf8');
  if(sha(text)!==c.sha256)throw Error('Source hash mismatch');
  const medStart=text.indexOf('MEDICATION RECONCILIATION AND RECOMMENDATIONS:');
  const invStart=text.indexOf('INVESTIGATIONS AND RESULTS:');
  const handStart=text.indexOf('HANDOVER AND FOLLOW-UP:');
  const annotation={caseId:c.caseId,sourceNote:text,sourceSha256:c.sha256,wordCount:c.wordCount,
    annotationMethod:'Separate source-only rule-assisted annotation pass with authored canonical vocabulary; provisional, not clinically adjudicated.',
    independentOfExtractor:true,qualifiedClinicalReview:false,medications:[],investigations:[]};
  for(const [kind,start,end,catalog] of [['medications',medStart,invStart,meds],['investigations',invStart,handStart,invs]]){
    const region=text.slice(start,end);
    const segmentRe=/[^\n]+/g;
    const segments=c.caseId==='AP25-22'?region.split(' ; '):region.match(segmentRe);
    let search=start;
    for(const segment of segments){
      const offset=text.indexOf(segment,search);search=offset+segment.length;
      if(segment.endsWith(':')||!segment.trim())continue;
      for(const m of mentions(segment,catalog)){
        const isMed=kind==='medications',cls=classify(segment,isMed);
        const e={entityId:`${c.caseId}-${isMed?'M':'I'}${annotation[kind].length+1}`,name:m.group[0],aliases:m.group,
          mention:text.slice(offset+m.start,offset+m.end),mentionEvidence:evidence(text,offset+m.start,offset+m.end),
          evidence:evidence(text,offset,offset+segment.length),...cls,attributes:{},relationshipEvidence:[],
          ambiguousFields:[],unsupportedFields:[],expectedQuarantine:cls.assertion==='uncertain'};
        // Attribute extraction is deliberately independent of Apollo's implementation.
        const clause=segment.split(';')[0];
        const field=(name,value)=>{e.attributes[name]=value;const at=value?segment.indexOf(value):-1;if(at>=0)e.relationshipEvidence.push({field:name,value,evidence:evidence(text,offset+at,offset+at+value.length)});};
        if(isMed){
          const doses=[...clause.matchAll(doseRe)].map(x=>x[0]);
          const route=clause.match(/\b(?:IV push|IV|PO|subcutaneously|intramuscularly|by inhalation|by the buccal route|by local infiltration)\b/i)?.[0]??null;
          const freq=clause.match(freqRe)?.[0]??null;
          const duration=clause.match(/\b(?:for|x) (\d+ (?:days|weeks|cycles))\b/i)?.[1]??clause.match(/\bDays \d+-\d+\b/)?.[0]??null;
          const tablet=clause.match(/\b\d+\s*(?:tablet|tab)s?\b/i)?.[0]??null;
          const unclear=cls.assertion==='uncertain';
          field('dose',unclear?null:tablet??doses[0]??clause.match(/AUC \d+/)?.[0]??null);
          field('strength',!unclear&&tablet?doses[0]??null:null);
          field('doseUnit',unclear?null:tablet?'tablet':doses[0]?.replace(/^[\d.]+\s*/,'')??null);
          field('route',route);field('frequency',freq?frequency(freq):null);field('duration',duration);
          e.attributes.action=segment.match(/\b(Continue|Start|Increase|Decrease|Hold|Stop|Give)\b/i)?.[1].toLowerCase()??'none';
          const phaseDoses=[...clause.matchAll(doseRe)].filter(x=>/\b(?:then|followed by)\b/i.test(clause)||m.group[0]==='Fluorouracil');
          e.administrationComponents=phaseDoses.length>1?phaseDoses.map((x,j)=>({componentIndex:j,dose:x[0],evidence:evidence(text,offset+x.index,offset+x.index+x[0].length)})):[];
          if(unclear){e.ambiguousFields.push('dose','currentUse');e.unsupportedFields.push('resolvedSingleDose');}
          if(!e.attributes.dose)e.unsupportedFields.push('absoluteDose');
          if(/mg\/kg|mg\/m2|mcg\/kg\/min/.test(e.attributes.dose??''))e.unsupportedFields.push('patientSpecificCalculatedDose');
        }else{
          e.category=/CT |MRI |X-ray|Ultrasound|Echocardiogram/i.test(m.group[0])?'imaging':/Mutation|CBNAAT/i.test(m.group[0])?'molecular':/Endoscopy|Biopsy|Aspiration|Paracentesis|Bronchoscopy|Test$/i.test(m.group[0])?'procedure':'laboratory';
          field('status',cls.intent==='completed'?'final':cls.intent==='negated'||cls.intent==='uncertain'?'unknown':'preliminary');
          field('timing',clause.match(/\b(?:tomorrow|today|next week|last week|last month|yesterday|this morning|on arrival|in \d+ (?:days|weeks)|before each cycle|daily|every morning|on Day \d+|at thirty-two weeks)\b/i)?.[0]??null);
          field('specimen',clause.match(/\busing (serum|whole blood|blood|sputum|stool|a spot urine specimen|a clean-catch urine specimen|fasting blood|post-meal blood)/i)?.[1]??null);
          field('result',cls.intent==='completed'?(clause.match(/\b(?:was|were|showed|demonstrated|detected|grew)\s+(.+)/i)?.[1]??null):null);
          if(cls.intent==='uncertain')e.ambiguousFields.push('timing','status','result');
        }
        annotation[kind].push(e);
      }
    }
  }
  if(annotation.medications.length<7||annotation.investigations.length<6)throw Error(`Incomplete annotation vocabulary ${c.caseId}`);
  for(const e of [...annotation.medications,...annotation.investigations])for(const ev of [e.evidence,e.mentionEvidence,...e.relationshipEvidence.map(r=>r.evidence)]){
    if(text.slice(ev.start,ev.end)!==ev.quote)throw Error('Bad reference span');
  }
  const file=`annotations/${c.caseId}.json`,bytes=JSON.stringify(annotation,null,2)+'\n';
  fs.writeFileSync(path.join(root,file),bytes);frozen.push({caseId:c.caseId,file,sha256:sha(bytes),medications:annotation.medications.length,investigations:annotation.investigations.length});
}
const freeze={benchmarkId:manifest.benchmarkId,protocol:'Source and labels frozen before first benchmark execution; preserve hashes; no extractor output used.',
  manifestSha256:sha(fs.readFileSync(path.join(root,'manifest.json'))),annotations:frozen};
fs.writeFileSync(path.join(root,'annotations','freeze.json'),JSON.stringify(freeze,null,2)+'\n');
console.log(JSON.stringify({frozenCases:frozen.length,medications:frozen.reduce((s,c)=>s+c.medications,0),investigations:frozen.reduce((s,c)=>s+c.investigations,0)}));
