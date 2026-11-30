// Authored synthetic narratives only. Reference annotation is a separate offline pass.
// Never imports extraction results or invokes an external model.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createHash } from 'node:crypto';
export const root = path.dirname(fileURLToPath(import.meta.url));
export const cases = [];
const add = (title, background, handover, medications, investigations, challenges) =>
  cases.push({title,background,handover,medications,investigations,challenges});

add('Complex outpatient diabetes and hypertension',
`An entirely fictional adult attends the metabolic clinic after several weeks of variable home readings. The morning values were recorded before breakfast whereas the evening values were often taken immediately after eating. There is no vomiting, confusion, chest discomfort or new focal weakness. Examination shows a comfortable person with preserved hydration, intact foot skin and reduced vibration perception at the toes. The spouse brings a recently purchased packet and an older handwritten list. These sources disagree because the person sometimes skips the midday meal when working away from home. A previous episode of sweating followed taking tablets without food; no emergency admission occurred. The clinician separates intended treatment from reported adherence rather than accepting either list as an accurate prescription. The present encounter is outpatient follow-up and does not document an acute metabolic emergency.`,
`The patient initially says every morning tablet is taken, but later describes missing the first agent three days each week because of abdominal discomfort. This conflict remains unresolved. The revised instructions below are today's decisions; older exposure and temporary interruption remain separate facts. The nurse asks for packet photographs at the next visit and a diary linking meal times, symptoms and home readings. The family can explain the distinction between a standing daily instruction and a contingency plan. No medication quantity is derived from body weight. Reassessment should occur sooner for poor oral intake, symptomatic low readings or progressive dizziness. The treating team must verify the dispensing list before renewing long-term supplies.`,
[
'Continue Metformin 500 mg tablets, 1 tablet PO twice daily with meals for 30 days; reported adherence is inconsistent and must remain distinct from this instruction.',
'Increase Amlodipine to 10 mg PO once daily for 30 days because home pressure remains elevated; the previous 5 mg daily instruction is superseded.',
'Continue Telmisartan 40 mg PO once daily for 30 days; do not borrow the adjacent drug dose when transcribing the combined treatment list.',
'Hold Empagliflozin 10 mg PO once daily during the current poor-intake illness; restart only after clinician review confirms normal eating and hydration.',
'Previously took Glimepiride 2 mg PO each morning last year; it was discontinued after recurrent symptomatic low readings and is not a new prescription.',
'If fasting readings remain above the agreed threshold after review, consider Insulin glargine subcutaneously at bedtime; the starting dose is deliberately not documented.',
'Continue Atorvastatin 20 mg PO at bedtime for 30 days; the packet brand differs from the handwritten list but the generic identity is clear.',
'No Ibuprofen is prescribed for the intermittent back discomfort because of renal risk; the family is advised against unsupervised over-the-counter purchase.'
],[
'HbA1c performed yesterday was 8.7%; this is a completed result and should not become an additional medication instruction or a future appointment.',
'Order Fasting Blood Sugar tomorrow using a fasting blood specimen; there is no result yet and the order is independent of the earlier home readings.',
'Order Serum Creatinine tomorrow using serum before reassessing the temporary interruption; the historical value in the old list must not replace the pending measurement.',
'Order Serum Potassium tomorrow using serum; no result is documented and a laboratory threshold in the counseling section is not a completed test.',
'Order Urine Albumin Creatinine Ratio next week using a spot urine specimen; collection has been advised but has not yet occurred.',
'Lipid Profile performed six months ago showed elevated triglycerides; the narrative supplies no numerical result and no repeat panel is ordered today.',
'Consider ECG only if recurrent palpitations develop; the conditional investigation is not recorded as performed during this asymptomatic clinic visit.'
],['adherence-conflict','held-versus-current','conditional-dose-unspecified','brand-list','historical-result']);

add('Acute myeloid leukemia induction therapy',
`A fictional hematology inpatient has newly diagnosed acute myeloid leukemia with a documented FLT3 alteration. Induction began after consent and discussion of infectious, cardiac and bleeding risks. The person is fatigued but alert, with oral soreness and scattered bruising. There is no active major bleeding, new oxygen requirement or shock. Nursing documentation distinguishes the treatment-day count from calendar dates; an imported header is one day behind the signed administration chart. The charted regimen is authoritative for what has actually been administered, while the forward plan remains conditional on organ function and specialist review. The central line is functioning and there is no local erythema. A low cell count during the expected nadir should not be interpreted as a fresh diagnosis or an instruction to repeat induction automatically.`,
`The pharmacy review emphasizes interaction assessment before the targeted agent and prophylactic medicines overlap. No unsupported absolute dose should be calculated from the body-surface-area value in the nursing worksheet. Each infusion component retains its own duration, and a seven-day continuous infusion is different from three daily pushes. The patient asks whether all medicines stop together at discharge; this is specifically not the documented plan. Fever, new dyspnea, mucosal bleeding or inability to swallow requires urgent review by the treating service. The date discrepancy is preserved in the record pending reconciliation rather than silently resolved by the extractor. The following laboratory and marrow entries contain both completed findings and future monitoring.`,
[
'Start Cytarabine 100 mg/m2 continuous IV infusion on Days 1-7 as the induction component; no patient-specific absolute milligram dose is supplied in this note.',
'Start Daunorubicin 60 mg/m2 IV push once daily on Days 1-3; this administration duration belongs to this agent rather than the adjacent continuous infusion.',
'Plan Midostaurin 50 mg PO twice daily on Days 8-21 only after interaction review; hold if the specialist documents significant QT prolongation.',
'Continue Posaconazole 300 mg PO once daily for antifungal prophylaxis after the already completed loading schedule; loading doses are not repeated in this recommendation.',
'Continue Acyclovir 400 mg PO twice daily for antiviral prophylaxis while immunosuppressed; this is a supportive medicine rather than a cytotoxic regimen component.',
'Continue Allopurinol 300 mg PO once daily for 7 days during initial tumor-lysis surveillance; later duration depends on the treating team assessment.',
'If fever develops, give Cefepime 2 g IV every 8 hours after immediate clinical assessment; this contingency is not evidence that treatment has already started.',
'Previously received Ondansetron 8 mg IV once before the first infusion yesterday; the administration is historical and should not become an indefinite standing infusion.'
],[
'Bone Marrow Aspiration performed before induction demonstrated excess blasts; this completed diagnostic procedure must not be confused with the planned response assessment.',
'Order Bone Marrow Biopsy on Day 21 for response assessment; the appointment has not occurred and the result is intentionally not available.',
'Order CBC daily during the expected nadir using whole blood; repeated monitoring does not mean the historical admission count is the current result.',
'Order Serum Potassium every morning using serum during lysis surveillance; no new numeric concentration is documented in the recommendation paragraph.',
'Order Serum Creatinine daily using serum until metabolic stability is documented; this instruction does not authorize any calculated renal dose substitution.',
'ECG performed yesterday showed QTc 442 ms; it is a documented completed tracing and not proof that a future tracing has already occurred.',
'Order Blood Culture if temperature reaches the locally defined febrile-neutropenia threshold; the specimen should be blood and there is no culture result yet.'
],['BSA','induction-days','interaction-hold','calendar-conflict','prophylaxis','conditional-antibiotic']);

add('Colorectal cancer chemotherapy with multiple infusion components',
`A fictional adult with metastatic colorectal cancer attends for treatment planning after postoperative recovery. Appetite is improving and there is mild fingertip tingling without functional impairment. The surgical wound is closed, but the oncologist wants a final wound review before adding the vascular-targeted agent. The disease discussion distinguishes the regimen name from individual medications and makes no assumption that a protocol acronym itself is a drug. The infusion worksheet contains both a bolus and a prolonged administration of the same antimetabolite. These are separate components of one cycle, not alternative strengths of the platinum agent. A copied appointment header says the visit is next Monday, while the signed scheduling entry says next Tuesday; the date conflict remains open. Performance status is adequate for the discussion, but this note does not independently certify treatment fitness.`,
`The patient receives a pump-care explanation covering the planned disconnect, line leakage and whom to contact if the device alarms. The oncology nurse documents cold-triggered symptoms separately from hypersensitivity and does not create an allergy label from neuropathy alone. The planned fourteen-day cycle interval applies to the regimen rather than automatically to every supportive tablet. A dose in milligrams per square meter is preserved exactly, and no absolute quantity is derived from the worksheet. New abdominal pain, fever, bleeding or pump malfunction warrants direct review. The molecular report is already available, while the interval imaging remains future work. A deferred biologic is not promoted into an administered treatment.`,
[
'Start Oxaliplatin 85 mg/m2 IV over 2 hours on Day 1 every 14 days; cold sensitivity counseling does not change the documented regimen dose.',
'Start Leucovorin 400 mg/m2 IV over 2 hours on Day 1 every 14 days; this amount must remain separate from the platinum component.',
'Start 5-FU 400 mg/m2 IV bolus on Day 1 followed by 5-FU 2400 mg/m2 continuous IV infusion over 46 hours every 14 days.',
'Hold Bevacizumab 5 mg/kg IV every 14 days until the surgeon confirms wound healing; its weight-based dose must not be copied into another agent.',
'Give Ondansetron 8 mg IV once before the infusion; subsequent rescue instructions are separate and this premedication is not a forty-six-hour continuous infusion.',
'If delayed nausea occurs, take Metoclopramide 10 mg PO up to three times daily for 3 days; do not treat this contingency as scheduled daily therapy.',
'Previously took Capecitabine 1000 mg/m2 PO twice daily during an earlier treatment course; that historical course is not being restarted in this encounter.',
'No Cetuximab is prescribed because the documented molecular finding does not support that option; its discussion is not an active regimen order.'
],[
'CEA performed last week was 18 ng/mL; this historical marker result belongs to the tumor marker rather than to a nearby renal investigation.',
'Order CT Chest Abdomen Pelvis after four cycles for response assessment; imaging has not been performed and no future response finding is documented.',
'KRAS Mutation Analysis performed on archived tumor detected a pathogenic variant; this completed molecular finding is distinct from pending interval imaging.',
'Order CBC before each cycle using whole blood; the recommendation supplies no new count and should not be marked as a completed investigation.',
'Order Serum Creatinine before the first cycle using serum; this is a prospective safety check and not an instruction to calculate undocumented absolute doses.',
'Order Liver Function Test before each cycle using serum; collection is planned and no individual analyte result is attached to this panel order.',
'Consider Urine Protein only if the deferred vascular-targeted agent is subsequently approved; this conditional safety test has no documented current result.'
],['mFOLFOX6','two-components-one-drug','mg/kg-versus-mg/m2','biologic-held','molecular','conflicting-dates']);

add('Intensive care sepsis with culture-directed changes',
`A fictional intensive-care patient was admitted with fever, hypotension and confusion after an obstructed urinary infection. Initial resuscitation preceded the final microbiology report. The present note is written during improvement: the person is awake, perfusion has recovered and urine output is returning. The original emergency treatment list is copied in one section, while a later signed decision narrows antimicrobial cover. Those entries are chronological observations, not two simultaneous current plans. A central line remains in place for short-term support; there is no new focal pulmonary finding. The initial lactate was elevated and the later value improved. Neither value alone determines the duration of treatment. The bedside discussion separates temporary support, completed emergency administrations and today's continuing therapy.`,
`The nurse is asked to reconcile pump settings with the current signed prescription at handover because the previous shift's sheet still lists the higher rate. No dose should transfer from the vasopressor to an antimicrobial. The family understands that organism identification does not by itself prove every sampled site is infected. Sampling time and final reporting time differ. A new fever, reduced output or recurrent hypotension requires renewed assessment rather than automatic reactivation of the original broad regimen. The dose review remains the responsibility of the critical-care and infection teams. Discharge tablets have not been prescribed, and a historical inpatient administration must not become a take-home medicine.`,
[
'Previously received Piperacillin-tazobactam 4.5 g IV every 6 hours during initial empiric treatment; this regimen was stopped after the susceptibility report was reviewed.',
'Stop Vancomycin 1 g IV every 12 hours today because the documented isolate does not require additional gram-positive cover; the old chart is superseded.',
'Start Ceftriaxone 2 g IV once daily for 7 days after source control and culture review; duration remains subject to the signed specialist reassessment.',
'Continue Norepinephrine 0.04 mcg/kg/min IV continuous infusion while titrating to the documented perfusion goal; no fixed absolute infusion quantity is calculated here.',
'Hold Metformin 500 mg PO twice daily during critical illness and renal instability; it is not being administered through the current intravenous line.',
'Give Paracetamol 1 g IV every 8 hours PRN for fever-related discomfort; PRN use does not establish that every available dose was administered.',
'Continue Pantoprazole 40 mg IV once daily while the documented stress-ulcer indication persists; review the indication when the patient leaves critical care.',
'No Meropenem is started because the current susceptibility-guided narrower agent is appropriate; a possible escalation discussion is not an active prescription.'
],[
'Blood Culture performed at admission grew susceptible Escherichia coli; the final result belongs to the blood specimen and not to the adjacent respiratory sample.',
'Urine Culture performed at admission grew the same susceptible organism; the source association is documented but does not replace blood-culture evidence.',
'Serum Lactate performed on arrival was 4.6 mmol/L; the elevated admission measurement is historical and must retain its own time point.',
'Serum Lactate performed this morning was 1.8 mmol/L; this repeated investigation has a separate result and should not overwrite the admission occurrence.',
'Order Serum Creatinine tomorrow using serum to reassess organ recovery; the note does not supply a result for this future measurement.',
'Order CBC tomorrow using whole blood; the planned count is not evidence that the admission count has been repeated already.',
'Consider Chest X-ray if oxygen requirement increases; no chest image is ordered unconditionally and no completed radiology result is supplied for this contingency.'
],['deescalation','same-test-two-results','rate-unit','inpatient-versus-discharge','negative-escalation']);

add('Cardiology and anticoagulation after bleeding',
`A fictional adult with atrial fibrillation and a remote coronary intervention is reviewed after self-limited gastrointestinal bleeding. There is no ongoing chest pain, syncope or hemodynamic compromise today. The discharge sheet from another fictional facility contains a triple-antithrombotic list, but the current cardiology recommendation intentionally differs. A partner confirms that yesterday's evening anticoagulant dose was omitted, although the pill organizer cannot establish earlier adherence. The person has mild exertional limitation and ankle swelling without a new resting oxygen requirement. Bleeding risk and thromboembolic risk were discussed together; this conversation does not prove consent to restart every historical agent. The date on an old prescription is illegible, so its apparent recency cannot establish current use.`,
`The care team distinguishes a temporary hold from permanent discontinuation and from a proposed future restart. Exact renal function, current bleeding status and the signed clinician plan must be checked before a dose is authorized. The patient is asked to bring all packets and the procedure report, but no new intervention is scheduled solely because a leaflet mentions one. Orthostatic symptoms should prompt earlier assessment. The follow-up diary will record pulse, blood pressure, symptoms and actual administration times. The unresolved adherence history remains explicitly uncertain. A hypothetical anticoagulant alternative must not be displayed as an additional simultaneous treatment or as proof of therapeutic equivalence.`,
[
'Hold Apixaban 5 mg PO twice daily while bleeding is reassessed; any restart requires the treating cardiologist to confirm that the temporary contraindication has resolved.',
'Stop Aspirin 75 mg PO once daily today after specialist review of the remote intervention history; the older combined list should not override this decision.',
'Continue Clopidogrel 75 mg PO once daily for 14 days pending the planned multidisciplinary review; the indication and duration should remain attached to this agent.',
'Increase Bisoprolol to 2.5 mg PO once daily for 30 days; do not copy the larger diuretic quantity from the adjacent treatment line.',
'Continue Furosemide 20 mg PO each morning for 7 days with symptom review; this short course does not define the duration of anticoagulation.',
'Continue Atorvastatin 40 mg PO at bedtime for 30 days as secondary prevention; no additional lipid-lowering drug is authorized by this sentence.',
'Previously took Warfarin 3 mg PO each evening several years ago; the historical exposure is not an instruction to combine two anticoagulants now.',
'If the current anticoagulant cannot be resumed, consider Enoxaparin subcutaneously after hematology review; no dose or treatment duration has been authorized.'
],[
'ECG performed today showed atrial fibrillation with a controlled ventricular response; this completed observation does not supply a drug administration timestamp.',
'Echocardiogram performed last month showed mildly reduced systolic function; no numerical ejection fraction is documented and none should be fabricated.',
'Order CBC tomorrow using whole blood to assess interval hemoglobin; the future test should not be labeled completed merely because bleeding was discussed.',
'Order Serum Creatinine tomorrow using serum before medication reassessment; no calculated renal clearance is supplied in this recommendation note.',
'INR performed during the remote treatment period was 2.4; this is historical and must not be associated with the currently held direct anticoagulant.',
'Consider Upper GI Endoscopy if bleeding recurs after urgent specialist assessment; this is a conditional procedure rather than an examination already performed.',
'Order Serum Potassium in 7 days using serum during diuretic follow-up; the result and any replacement instruction are deliberately absent.'
],['temporary-hold','historical-INR','multiple-antithrombotics','conditional-restart','missing-dose']);

add('Chronic kidney disease with dialysis-related review',
`A fictional adult with advanced chronic kidney disease attends after a dialysis-session review. Appetite is variable and the person reports itching and fatigue without breathlessness at rest. The interdialytic weight gain is discussed as a fluid-management issue, not a source from which to calculate medication quantities. A previously purchased pain medicine is identified on an old packet. The patient says it was stopped, while the caregiver recalls possible use during a recent joint flare; that exposure remains uncertain. The current recommendation separates medicines taken with meals from those timed after a dialysis session. There is no instruction to add an extra dose after every laboratory collection. The clinician reviews symptomatic dizziness and asks the dialysis unit to verify the last session's observations.`,
`Two renal measurements in the history represent different dates, not conflicting units for the same sample. The earlier report was copied into the referral, and the later result was obtained after an intervening admission. Neither should become an invented weight-adjusted dose. The person is taught to contact the renal service for progressive weakness, palpitations, missed dialysis or persistent vomiting. A medication hold remains contingent on clinical review rather than a numeric threshold alone. The next visit should include the unit's administration record and the reconciled nonprescription list. The home packet cannot establish what the dialysis team actually administered, and supportive injectable therapy should not be converted into a daily oral prescription.`,
[
'Continue Sevelamer 800 mg PO three times daily with meals for 30 days; meal-related administration should remain attached to this phosphate binder.',
'Continue Sodium bicarbonate 500 mg PO twice daily for 30 days pending acid-base review; the tablet amount is not a concentration measured in serum.',
'Continue Amlodipine 5 mg PO once daily for 30 days; timing should be reviewed if symptomatic post-dialysis hypotension recurs rather than silently omitting it.',
'Give Epoetin alfa 4000 units subcutaneously after dialysis twice weekly as the renal-unit instruction; do not convert this quantity into milligrams or a daily schedule.',
'Hold Telmisartan 40 mg PO once daily pending repeat electrolyte review because the recent concentration was elevated; restart requires an explicit renal-service decision.',
'Previously took Diclofenac 50 mg PO twice daily during a remote joint flare; current use cannot be confirmed and no renewal is authorized.',
'If neuropathic discomfort persists, consider Gabapentin PO after dialysis following renal-dose review; no patient-specific dose is documented and none should be inferred.',
'Continue Calcitriol 0.25 mcg PO once daily for 30 days; micrograms must not be transcribed as milligrams from a neighboring instruction.'
],[
'Serum Creatinine performed six weeks ago was 5.2 mg/dL; this historical measurement remains distinct from the more recent result and its own collection date.',
'Serum Creatinine performed yesterday was 6.1 mg/dL; the later measurement must not overwrite the older occurrence in mention-level evaluation.',
'Serum Potassium performed yesterday was 5.8 mmol/L; the result belongs to potassium and is not the dose of a phosphate-binding medicine.',
'Order Serum Potassium tomorrow using serum before reconsidering the held medication; no future concentration is supplied in the current note.',
'Order Serum Calcium next week using serum for mineral-bone review; the completed renal results do not make this prospective investigation completed.',
'Order CBC next week using whole blood to review anemia management; no target count is presented as an actual measured result.',
'Consider ECG if palpitations or new weakness occur; the conditional safety investigation is not recorded as performed during this stable visit.'
],['renal-adjustment-unspecified','dialysis-frequency','units-versus-mg','repeated-creatinine','uncertain-OTC']);

add('Pediatric medication management with explicit weight-based prescriptions',
`A fictional school-age child weighing 24 kg is reviewed for a febrile respiratory illness with intermittent wheeze and reduced appetite. The child remains interactive, drinks small amounts and has no cyanosis, persistent chest indrawing or altered responsiveness. The caregiver brings two measuring devices with different graduations and an old prescription from an earlier illness. The clinician distinguishes a documented per-kilogram instruction from the total quantity that a dispenser might later calculate. The current note deliberately supplies no absolute milligram conversion for weight-based orders. The previous episode resolved and its rescue medicine is not automatically renewed. Examination shows mild expiratory wheeze and good peripheral perfusion. The family history of an adverse drug reaction is recorded separately from the child's own allergy status.`,
`The caregiver demonstrates measurement technique but cannot identify the concentration of one bottle at home. That ambiguity is retained, and no volume is invented to complete the instruction. The child should return urgently for increasing work of breathing, inability to drink, unusual sleepiness or markedly reduced urine output. School attendance and fluid intake are discussed alongside treatment. A future investigation is a recommendation rather than proof of a specimen already collected. The old handwritten schedule contains an adult tablet amount that must not leak onto a pediatric prescription. The clinician requests a photograph of the bottle before any incomplete instruction is dispensed and records the parent's uncertainty rather than silently resolving it.`,
[
'Start Amoxicillin 25 mg/kg per dose PO twice daily for 5 days after examination; the explicitly documented weight-based dose must not become an inferred absolute dose.',
'Give Paracetamol 15 mg/kg per dose PO every 6 hours PRN for discomfort; the note does not authorize simultaneous use of another fever preparation.',
'Continue Salbutamol 2 puffs by inhalation every 6 hours PRN for wheeze using the spacer; this inhaled amount is not a milligram oral dose.',
'Start Prednisolone 1 mg/kg PO once daily for 3 days for the current exacerbation; do not calculate a total dose from the weight in the history.',
'Previously received Azithromycin PO once daily during a resolved illness three months ago; the historical dose is unavailable and the course is not renewed.',
'Consider Cetirizine PO at bedtime if troublesome allergic symptoms persist; the dose and liquid concentration are deliberately unspecified pending packet verification.',
'No Ibuprofen is prescribed during reduced intake because dehydration is a concern; its mention is preventive advice rather than an active take-home medicine.',
'Hold Montelukast 5 mg PO at bedtime until the caregiver and treating clinician reconcile whether it is still intended; an old packet alone cannot establish current therapy.'
],[
'CBC performed yesterday showed mild leukocytosis; no numeric count is documented and the narrative finding must not become a fabricated measured value.',
'Order CRP tomorrow using serum if fever remains persistent after reassessment; this is a conditional order and no completed result is supplied.',
'Consider Chest X-ray if breathing worsens or focal signs develop; the current mild wheeze does not establish that radiology was performed.',
'Order Serum Sodium tomorrow using serum if oral intake remains poor; the recommendation is conditional and has no documented future result.',
'Order Serum Creatinine tomorrow using serum if dehydration becomes clinically significant; a possible workup is not evidence of established kidney disease.',
'Throat Culture performed during the previous illness showed no growth; this historical negative result is unrelated to the currently planned reassessment.',
'No CT Chest is ordered for the present stable illness; a negated imaging mention must not be classified as completed or scheduled.'
],['pediatric-mg/kg','no-absolute-calculation','missing-liquid-concentration','conditional-tests','other-experiencer']);

add('Obstetrics and antenatal care',
`A fictional pregnant adult at twenty-six weeks attends routine antenatal review after a brief episode of light-headedness. There is no current bleeding, severe headache, visual disturbance, abdominal pain or reduced fetal movement. Food intake has been irregular during travel, and the person asks which older medicines remain suitable. An outside scan report is present but its appointment reminder refers to a future visit; these are different documents. The clinician discusses maternal symptoms and fetal surveillance without turning each screening option into a completed investigation. The pregnancy record lists a previous hypertensive pregnancy and a discontinued long-term agent. The current plan was reviewed by the obstetric team. A previous prophylactic course should not be interpreted as proof of current infection or as an instruction to repeat treatment.`,
`The person understands which tablets are being continued and which require a fresh decision. A late entry records that the historical blood-pressure medicine was stopped before conception; that timing must remain historical even though its name appears beside current medicines. Urgent assessment is advised for bleeding, persistent severe headache, new breathlessness or reduced movements. The next attendance includes the original screening documents, since copied dates do not reliably establish whether sampling occurred. Nutritional counseling is specific to the present nausea and meal pattern. No fetal weight is used to calculate a maternal drug dose. Pending screening results remain unknown, and neither an appointment nor consent discussion is evidence that a procedure has occurred.`,
[
'Continue Folic acid 5 mg PO once daily for 30 days according to the signed obstetric plan; the historical course on the old list is not an additional dose.',
'Continue Ferrous sulfate 200 mg PO once daily for 30 days with tolerance review; the salt amount is not an undocumented elemental-iron calculation.',
'Continue Calcium carbonate 500 mg PO twice daily for 30 days separated from the iron preparation; the timing relationship belongs to these two documented treatments.',
'Continue Labetalol 100 mg PO twice daily for 14 days pending pressure review; no instruction authorizes the earlier contraindicated agent to be restarted.',
'Previously took Enalapril 5 mg PO once daily before pregnancy; it was stopped before conception and is not an active antenatal prescription.',
'If nausea prevents adequate intake, take Doxylamine 10 mg PO at bedtime after obstetric review; this conditional option is not documented as already administered.',
'Previously received Nitrofurantoin 100 mg PO twice daily for 5 days during a treated infection early in pregnancy; no repeat course is prescribed today.',
'No Misoprostol is prescribed at this routine visit; the medication name appears only in discussion of a prior obstetric event and is not a current intervention.'
],[
'Obstetric Ultrasound performed at twenty weeks showed an appropriate structural survey; the completed finding does not apply to the future growth appointment.',
'Order Obstetric Ultrasound at thirty-two weeks for growth assessment; no future estimated fetal weight or imaging finding is documented in this plan.',
'Order Oral Glucose Tolerance Test next week using the scheduled venous samples; this screening appointment is future and has no completed glucose results.',
'CBC performed last week showed hemoglobin 10.2 g/dL; the result belongs to the blood count narrative and should not become a medication dose.',
'Order Urine Culture next week using a clean-catch urine specimen to document follow-up; the previous treated episode does not supply the pending culture result.',
'TSH performed early in pregnancy was 2.1 mIU/L; this historical result is not evidence that another thyroid investigation has been ordered today.',
'Consider Liver Function Test if concerning hypertensive symptoms develop; the conditional maternal workup has not been performed during this stable attendance.'
],['pregnancy-history','performed-versus-future-ultrasound','salt-versus-elemental','screening','negated-procedure-drug']);

add('Neurology and seizure treatment reconciliation',
`A fictional adult attends after a witnessed convulsive event associated with several nights of sleep deprivation. The emergency record documents a single rescue administration, while the present clinic record concerns maintenance therapy. There is no ongoing impaired consciousness, new focal deficit or persistent headache. The patient recalls missing evening tablets but cannot identify which strength was in the travel strip. A previous medication was stopped because of adverse effects, and another option remains only a future discussion. The clinician does not assume that a normal interictal examination excludes epilepsy. Driving restrictions, water safety and supervision during bathing are discussed. The caregiver's description of the event is kept separate from an unverified childhood diagnosis on an imported problem list.`,
`The patient is asked to use one reconciled administration chart and bring the original strips rather than adding tablets from both old and new packets. A rescue medicine is not a standing daily sedative. If further prolonged or clustered seizures occur, emergency review is needed according to the agreed safety plan; the clinic note is not evidence that another rescue dose was actually given. The missing liquid concentration in an old pediatric record must not fill the adult instruction. The current maintenance plan and its gradual adjustment are recorded below. Investigations distinguish completed imaging from planned monitoring, and an appointment for electrical recording does not mean that a new result is available.`,
[
'Increase Levetiracetam to 750 mg PO twice daily for 30 days after reconciliation; the earlier 500 mg twice-daily schedule is superseded by this signed instruction.',
'Continue Lamotrigine 100 mg PO twice daily for 30 days while reviewing tolerability; this maintenance therapy is separate from the emergency administration.',
'Previously received Lorazepam 2 mg IV once in the emergency department yesterday; the single rescue dose is not a new chronic daily prescription.',
'Previously took Carbamazepine 200 mg PO twice daily last year and discontinued it after an adverse reaction; it should not appear as concurrent maintenance therapy.',
'If a prolonged seizure occurs, use Midazolam by the buccal route under the established rescue protocol; the dose is not reproduced in this note.',
'Consider Lacosamide PO after specialist review if events continue despite confirmed adherence; no starting dose or immediate treatment order is documented.',
'Continue Folic acid 5 mg PO once daily for 30 days according to the existing neurology plan; the supplement is not a seizure-rescue medication.',
'No Phenytoin is prescribed today because the proposed emergency alternative was not used; hypothetical discussion must not be promoted into documented administration.'
],[
'MRI Brain performed last month showed no focal structural lesion; this completed negative finding belongs to imaging and does not exclude all seizure disorders.',
'Order EEG next week for outpatient assessment; the appointment has not occurred and there is no new electrical recording result in the current note.',
'Order Serum Sodium tomorrow using serum because the prior treatment history warrants review; no result is supplied for this prospective sample.',
'Order Liver Function Test tomorrow using serum as a safety review; panel components should not be fabricated as separately resulted investigations.',
'Order Serum Creatinine tomorrow using serum before further maintenance adjustment; the note supplies no calculated clearance and no unsupported dose conversion.',
'Carbamazepine Level performed last year was below the stated therapeutic range; the old result does not refer to the present maintenance agents.',
'Consider CT Brain if a new focal deficit or significant head injury develops; conditional emergency imaging is not a completed clinic investigation.'
],['rescue-versus-maintenance','dose-change','prior-failure','conditional-buccal-dose-unspecified','therapeutic-monitoring']);

add('Pulmonology and tuberculosis evaluation',
`A fictional adult presents with a persistent cough, intermittent low-grade fever and weight loss after several weeks of symptoms. There is no massive hemoptysis, respiratory distress or confusion. Exposure history raises concern for a transmissible respiratory illness, but the clinician has not confirmed its cause. The person has variable wheeze and brings an older inhaler alongside a recently completed community antibiotic packet. Isolation advice and specimen collection are explained without converting suspected disease into a confirmed diagnosis. A radiology finding is nonspecific and cannot establish microbiology. The current visit separates symptom relief, prior antibacterial exposure and a conditional disease-specific regimen. Household contacts are discussed as contacts rather than as additional patients receiving prescriptions in this record.`,
`The patient agrees to provide properly labeled sputum and understands that a negative single test does not necessarily settle the full differential diagnosis. A second collection is a future plan, not a repeated result already available. Device technique is checked because the prior inhaler was used inconsistently. The clinician explicitly defers the disease-specific combination until the infection service has reviewed the complete findings. No body-weight-derived tablet count is supplied here. Worsening breathlessness, substantial hemoptysis or inability to maintain intake warrants urgent review. The follow-up plan preserves uncertainty and does not substitute a historical empirical course for a current microbiology-guided prescription.`,
[
'Continue Budesonide 200 mcg by inhalation twice daily for 14 days pending respiratory review; the inhaled quantity is not an oral steroid dose.',
'Give Salbutamol 2 puffs by inhalation every 6 hours PRN for wheeze; rescue use remains distinct from the standing inhaled controller schedule.',
'Previously took Azithromycin 500 mg PO once daily for 3 days from a community prescription last week; the completed course is not renewed today.',
'If the infection service confirms the indication, consider Isoniazid PO as part of a supervised combination; no standalone prescription or dose is authorized.',
'If the infection service confirms the indication, consider Rifampicin PO as part of a supervised combination; do not infer a weight-based dose from the history.',
'If the infection service confirms the indication, consider Pyrazinamide PO as part of a supervised combination; the missing dose remains intentionally unspecified.',
'If the infection service confirms the indication, consider Ethambutol PO as part of a supervised combination; the future option is not evidence of administration.',
'No Levofloxacin is prescribed before specimen review because diagnostic masking is a concern; an avoided empirical option must not become current treatment.'
],[
'Chest X-ray performed yesterday showed patchy upper-zone opacity without pleural effusion; this completed finding is nonspecific and must retain its own imaging evidence.',
'Sputum AFB Smear performed yesterday was negative; the negative result belongs to this microscopy test and not to the molecular investigation.',
'Order CBNAAT tomorrow using sputum for molecular testing; no organism detection or resistance result is available for this planned sample.',
'Order Sputum Culture tomorrow using sputum; the pending culture must not inherit the negative microscopy result from the preceding investigation.',
'Order CBC tomorrow using whole blood for the baseline review; there is no count in the recommendation and no result should be invented.',
'Order Liver Function Test before any supervised disease-specific regimen using serum; the safety panel is planned and does not establish hepatic disease.',
'No CT Pulmonary Angiography is ordered because the current evaluation does not suggest that pathway; this is explicitly negated rather than a completed study.'
],['suspected-not-confirmed','conditional-combination','negative-smear-pending-molecular','inhaled-units','specimen']);

add('Liver disease and gastroenterology follow-up',
`A fictional adult with chronic liver disease is reviewed after a prior admission for fluid retention and transient confusion. Today the person is oriented, eating small regular meals and walking with family support. There is no active hematemesis, melena, fever or tense abdominal pain. An imported discharge page lists a sedating medication that the family stopped after excessive drowsiness. The current note does not instruct automatic renewal of every inpatient medicine. Fluid balance, bowel pattern and orthostatic symptoms are discussed together. A prior endoscopic procedure is documented as completed, while a possible future intervention depends on recurrent symptoms. The family asks whether a normal conversation today proves that the earlier neurocognitive problem never occurred; the clinician preserves both time points.`,
`The treating service requests a symptom and stool diary rather than an unsupervised increase in all medicines. The person understands that a contingency plan for recurrent bleeding requires emergency assessment, not self-treatment from an old packet. Quantitative fluid advice is recorded by the clinical team elsewhere and should not be fabricated from tablet strengths. The history contains two dates for the prior procedure, so the date remains uncertain until the report is checked. No procedure is assumed completed because consent was discussed. Follow-up should include original reports, current packets and the caregiver's observations. New confusion, fever, bleeding or rapidly increasing abdominal distension requires urgent contact with the service.`,
[
'Continue Lactulose 15 mL PO three times daily for 14 days with bowel-pattern review; the volume is not a strength in milligrams and should remain attached to this medicine.',
'Continue Rifaximin 550 mg PO twice daily for 30 days according to the signed liver-service plan; it is not a newly prescribed intravenous antibiotic.',
'Continue Spironolactone 50 mg PO once daily for 7 days pending electrolyte review; this dose must not be borrowed by the adjacent loop diuretic.',
'Continue Furosemide 20 mg PO once daily for 7 days with weight and symptom monitoring; the short review interval is not an indefinite treatment duration.',
'Hold Carvedilol 3.125 mg PO twice daily during symptomatic low pressure; restart requires a documented review rather than automatic resumption at discharge.',
'Previously received Ceftriaxone 1 g IV once daily for 5 days during the prior bleeding admission; the course is historical and is not continued at home.',
'Previously took Diazepam 5 mg PO at bedtime and stopped it after excessive sedation; the old packet must not create a current sleeping prescription.',
'No Ibuprofen is prescribed for abdominal discomfort because of renal and bleeding risks; this explicit avoidance is not evidence of ongoing analgesic therapy.'
],[
'Upper GI Endoscopy performed during the prior admission showed varices that were treated; the exact procedure date is uncertain between two copied documents.',
'Order Liver Function Test next week using serum; no future bilirubin or enzyme values are documented in the recommendation paragraph.',
'Order Serum Sodium in 3 days using serum during diuretic reassessment; the planned result must not inherit a value from another analyte.',
'Order Serum Potassium in 3 days using serum; this separate electrolyte order has no current numeric result supplied in the note.',
'Ultrasound Abdomen performed last month showed moderate ascites and a nodular liver contour; these completed narrative findings belong to the historical examination.',
'Consider Diagnostic Paracentesis if fever or new abdominal pain develops; the procedure is conditional and no ascitic-fluid result is documented.',
'No repeat Upper GI Endoscopy is ordered today while stable; this negated occurrence remains distinct from the historical completed procedure of the same name.'
],['procedure-history','volume-dose','held-beta-blocker','duplicate-negated-procedure','date-ambiguity']);

add('Postoperative surgical discharge',
`A fictional adult is preparing for discharge after uncomplicated surgery for an intra-abdominal inflammatory condition. The person is afebrile, walking independently, tolerating a light diet and passing urine normally. The wound has a dry dressing without spreading erythema. The operative record and inpatient chart are available, but only the signed discharge section defines take-home treatment. An anesthesia medicine appears in the copied operation summary and is deliberately retained as a historical administration. The family asks whether every intravenous medicine requires an oral replacement; the surgical team explains that this is not the documented plan. Mild movement-related discomfort persists without progressive abdominal distension, vomiting or new shortness of breath. The discharge date and the operation date are different clinical time points.`,
`The nurse reviews the finite duration of each take-home instruction and asks the patient to avoid combining duplicate pain preparations from the household supply. Wound care, mobilization and return precautions are discussed in detail. A home dose is not inferred from an intraoperative bolus, and a prophylactic inpatient injection is not silently converted into a long-term prescription. The person should seek review for worsening pain, fever, persistent vomiting, new drainage or spreading redness. The follow-up clinic will inspect the wound and reconcile any outside medicines. A future specimen should only be collected if the documented indication develops; the current clean wound does not itself establish an infection or a positive culture.`,
[
'Previously received Propofol 120 mg IV once during anesthesia at surgery; the completed administration is not a discharge medicine or a standing infusion.',
'Previously received Fentanyl 100 mcg IV once intraoperatively; the microgram bolus must not contaminate the dose of an oral take-home analgesic.',
'Stop Cefuroxime 1.5 g IV every 8 hours at discharge after the completed inpatient course; no automatic oral substitute is authorized by this entry.',
'Start Paracetamol 650 mg PO every 8 hours PRN for pain for 5 days; this is a discharge instruction distinct from the intraoperative medications.',
'Start Pantoprazole 40 mg PO once daily for 5 days while the documented short-term indication persists; do not infer an indefinite renewal.',
'If constipation occurs, take Lactulose 15 mL PO at bedtime for 3 days; this conditional volume instruction is not scheduled routine therapy.',
'Previously received Enoxaparin 40 mg subcutaneously once daily during admission; no post-discharge continuation is prescribed in the current note.',
'No Amoxicillin-clavulanate is prescribed at discharge because the current course is complete and there is no new indication for an additional antimicrobial.'
],[
'CBC performed yesterday showed a stable postoperative trend; no specific count is documented and a numerical result must not be fabricated.',
'Serum Creatinine performed yesterday was 0.9 mg/dL; this result belongs to the renal measurement and not to the wound examination.',
'Histopathology performed on the surgical specimen showed inflammatory change without malignancy; this completed narrative result is separate from future wound surveillance.',
'Consider Wound Culture if purulent discharge develops; the specimen would be wound material and no culture has been performed on the currently dry incision.',
'Consider Ultrasound Abdomen if pain worsens after clinical reassessment; this contingent imaging plan is not a completed postoperative examination.',
'No CT Abdomen is ordered for the current improving course; a negated radiology mention must not be displayed as a scheduled investigation.',
'Order CBC in 7 days using whole blood if fever or persistent fatigue develops; the conditional repeat should not inherit the prior trend as its own result.'
],['intraoperative-versus-discharge','stopped-antibiotic','PRN','microgram-bolus','conditional-wound-specimen']);

add('Multiple drug allergies and contraindication history',
`A fictional adult attends an allergy and general-medicine review after several treatment lists were merged into one referral. The record includes a clearly documented immediate reaction, a separate delayed rash, an intolerance and a family member's adverse experience. These are not interchangeable categories. There is no current wheeze, facial swelling, hypotension or acute rash. The present problem is a painful localized skin infection that needs a considered alternative, not automatic avoidance of every drug with a similar name. The patient remembers one culprit packet but not the brand of another. The clinician records that uncertainty and asks for the original discharge summary. A remote uneventful exposure is retained as history rather than used to erase the documented subsequent reaction.`,
`The encounter focuses on accurate reconciliation and a clear emergency plan. A medicine appearing under allergy history must not be promoted into the active treatment list, and a symptom caused by a relative's medicine does not establish the patient's own allergy. No challenge procedure is undertaken at this visit. The patient can describe the difference between a planned supervised assessment and unsupervised home re-exposure. The new alternative remains dependent on the treating team's examination and susceptibility information. Further review is advised for spreading redness, fever or systemic symptoms. The note preserves incomplete culprit identification rather than inventing a precise ingredient, dose or route from the patient's description of a tablet color.`,
[
'Penicillin is listed as an allergy after documented anaphylaxis during a prior admission; there is no active prescription or planned home re-exposure in this encounter.',
'Cotrimoxazole is listed as an allergy after a documented delayed widespread rash; the historical adverse event should remain separate from current antibacterial treatment.',
'Previously took Erythromycin 250 mg PO four times daily and stopped because of severe nausea; this intolerance is historical rather than a new treatment order.',
'Start Doxycycline 100 mg PO twice daily for 5 days after examination of the localized infection; the alternative does not resolve the uncertain historical culprit.',
'Give Cetirizine 10 mg PO once daily PRN for residual itch for 3 days; the finite symptomatic instruction is not an antibacterial treatment course.',
'If anaphylaxis develops, give Adrenaline intramuscularly under the emergency protocol; this note deliberately does not reproduce a patient-specific dose or device strength.',
'No Ibuprofen is prescribed because a separate bleeding contraindication is documented; contraindication does not establish an immunological allergy or ongoing use.',
'Previously received Cefazolin 2 g IV once during an earlier operation without a recorded reaction; this remote tolerated exposure is not a new prophylactic order.'
],[
'CBC performed yesterday showed no eosinophilia; the qualitative result is a completed observation and should not be fabricated as an absolute eosinophil count.',
'Order Serum Creatinine tomorrow using serum before any further systemic treatment adjustment; no future renal result is available in this recommendation.',
'Order Liver Function Test tomorrow using serum because of the documented prior drug reaction history; the panel is prospective rather than already completed.',
'Consider Serum Tryptase if a future immediate reaction occurs under emergency care; this conditional collection is not evidence of a current anaphylactic event.',
'Wound Culture performed yesterday grew a susceptible staphylococcal isolate; the result belongs to the wound specimen rather than a blood sample.',
'No Skin Prick Test is performed today because the history requires specialist planning; a discussed procedure should not be classified as completed.',
'Consider Drug Provocation Test only in a supervised specialist setting after risk assessment; the conditional procedure is not permission for home challenge.'
],['allergy-not-treatment','intolerance-versus-allergy','emergency-dose-missing','contraindication','tolerated-history']);

add('Complex corticosteroid tapering',
`A fictional adult recovering from an inflammatory pulmonary exacerbation attends a taper review. Breathlessness has improved, sleep remains disturbed and appetite is increased. There is no new fever, resting hypoxemia or hemoptysis. The discharge instruction contained a fixed high daily amount, while the present clinic instruction replaces it with a staged reduction. The person used a calendar to count tablets but entered the start date two days late. The clinician records the unresolved calendar discrepancy and specifies the sequence rather than pretending to know which day has already been reached. Muscle weakness and mood change are discussed as symptoms requiring review. The taper is not a series of simultaneous prescriptions, and a later lower dose must not overwrite the earlier step as though only one amount was documented.`,
`The patient is asked to bring the marked calendar and all tablet strengths to the next review. A pause in dose reduction is contingent on specialist assessment of recurrent symptoms; it is not permission to restart the highest dose indefinitely. No cumulative exposure or alternative-day schedule is calculated beyond what is explicitly stated. The team separates historical rescue treatment, the current taper and supportive medicines. A future imaging decision depends on the clinical course. New breathlessness, fever, fainting or severe weakness should prompt earlier assessment. The final step does not automatically imply a complete stop if the clinical condition changes, and uncertainty about the starting date remains visible rather than silently normalized.`,
[
'Start Prednisolone PO taper: 30 mg once daily for 7 days, then 20 mg once daily for 7 days, then 10 mg once daily for 7 days.',
'If respiratory symptoms recur during the taper, hold further Prednisolone dose reduction and contact the specialist; no higher restart dose is authorized by this contingency.',
'Previously received Methylprednisolone 500 mg IV once daily for 3 days during admission; the pulse course is completed and must not become an oral taper step.',
'Continue Pantoprazole 40 mg PO once daily for 21 days during the documented taper period; the supportive duration is not an additional steroid instruction.',
'Continue Calcium carbonate 500 mg PO twice daily for 30 days while reviewing bone protection; do not confuse supplement mass with steroid dose.',
'Continue Cholecalciferol 1000 units PO once daily for 30 days; the stated unit must not be transcribed as milligrams from a neighboring medicine.',
'Previously took Dexamethasone 4 mg PO twice daily from an older prescription and stopped it before the current taper; no concurrent steroid is intended.',
'No Azathioprine is started today because additional immunosuppression remains a future discussion; the mention is not a current steroid-sparing prescription.'
],[
'Chest X-ray performed last week showed improving bilateral opacities; the completed radiology finding is distinct from any future symptom-triggered examination.',
'Order Fasting Blood Sugar in 7 days using fasting blood while reviewing steroid-related metabolic effects; the recommendation has no result yet.',
'Order Serum Potassium in 7 days using serum; a planned electrolyte concentration should not inherit a tablet quantity from the taper paragraph.',
'Order CBC in 14 days using whole blood for the follow-up review; no cell count is documented for this future sample.',
'Consider CT Chest if clinical improvement reverses after specialist assessment; this contingency does not establish that a scan has been scheduled or completed.',
'Bone Mineral Density performed last year showed osteopenia; this historical finding is not a newly performed investigation at the present visit.',
'No repeat Bronchoscopy is ordered today while improving; a negated invasive investigation must not be displayed as an active procedure request.'
],['three-step-taper','conditional-pause','units','calendar-conflict','pulse-versus-maintenance']);

add('Hematology and anemia investigation',
`A fictional adult is assessed for fatigue and reduced exercise tolerance after heavy menstrual bleeding. The person is comfortable at rest with no active major bleeding, chest pain or syncope. Two referral documents describe the date of a previous transfusion differently; both agree that it occurred during a prior admission, not at this clinic visit. Dietary history and gastrointestinal symptoms are reviewed because the presumed cause should not prevent investigation of another source. A supplement packet was purchased independently, and the patient is unsure whether it contains the same ingredient as a prior prescription. The clinician distinguishes a salt quantity, a vitamin dose and a blood-product administration. No new transfusion is ordered solely because one old report contains a low count.`,
`The team discusses tolerability, adherence and the timing of reassessment rather than assuming a prescription guarantees absorption. The patient should bring the original transfusion record and the supplement packaging. A marrow procedure is reserved for an unresolved or atypical course, not presented as already performed. Persistent breathlessness at rest, syncope, chest pain or recurrent heavy bleeding requires urgent review. The previous administration date remains ambiguous pending the original record. The note does not calculate elemental iron from the salt mass, nor does it derive a blood-product quantity from a historical result. An incomplete brand description remains uncertain and should not be mapped to a specific ingredient without evidence.`,
[
'Start Ferrous sulfate 200 mg PO once daily for 30 days with tolerance review; this is the documented salt amount and no elemental-iron conversion is supplied.',
'Continue Folic acid 5 mg PO once daily for 30 days while the anemia workup proceeds; the supplement is not a substitute for source investigation.',
'Start Cyanocobalamin 1000 mcg intramuscularly once weekly for 4 weeks after the documented deficiency review; micrograms must remain distinct from milligrams.',
'Previously received Packed red blood cells 1 unit IV during the prior admission; the conflicting historical date does not make this a current transfusion order.',
'Previously received Iron sucrose 200 mg IV once during admission; the past intravenous dose is not an instruction to combine repeated infusions with the new oral course.',
'If heavy bleeding recurs, consider Tranexamic acid PO after gynecology assessment; no dose or duration is authorized by the present hematology note.',
'No Epoetin alfa is prescribed because a renal indication has not been established; a differential discussion is not evidence of active injection therapy.',
'Hold Aspirin 75 mg PO once daily pending review of the bleeding history and original indication; restart requires an explicit prescribing decision.'
],[
'CBC performed yesterday showed hemoglobin 8.9 g/dL; this result belongs to the current blood count rather than to the historical transfusion episode.',
'Serum Ferritin performed yesterday was 7 ng/mL; the quantitative result is separate from the marrow procedure under consideration.',
'Order Iron Studies in 4 weeks using serum to assess treatment response; the panel has not been repeated and no future result is available.',
'Order Reticulocyte Count in 7 days using whole blood; the planned count should not inherit the hemoglobin value from the prior investigation.',
'Vitamin B12 performed last week was 110 pg/mL; this completed concentration is not the microgram quantity in the replacement prescription.',
'Consider Bone Marrow Aspiration if response is inadequate after the agreed reassessment; the conditional procedure has not been performed during this visit.',
'Order Stool Occult Blood next week using stool after discussion of the sampling method; collection is planned and no positive or negative result is documented.'
],['transfusion-history','conflicting-timeline','salt-no-calculation','conditional-marrow','replacement-units']);

add('Severe infection and antimicrobial stewardship',
`A fictional inpatient is reviewed after bacteremia associated with a complicated soft-tissue infection. Fever and inflammatory symptoms have improved after drainage, and there is no current shock or new organ failure. An outside referral names a broad agent, while the hospital susceptibility report supports a narrower choice. Several similarly named medicines appear in the combined timeline because the initial regimen changed twice before final identification. The note records those changes explicitly rather than assuming all listed agents continue together. The wound is improving but still requires dressing review. A microbiology report has both preliminary and final timestamps; the final interpretation supersedes the preliminary susceptibility comment without changing when the specimen was collected. There is no evidence of a new pulmonary source.`,
`The infection team reviews source control, route and intended stop date. The patient understands why a narrower agent can be the active treatment after a severe presentation. A possible escalation remains conditional on a new clinical problem or a revised result, rather than a standing second prescription. The nursing handover must use the current signed chart and preserve the distinctions between near-matching drug names. The response to drainage does not itself prove that every positive culture represents the same anatomical infection. New systemic symptoms, spreading erythema or recurrent purulent drainage require reassessment. The plan avoids a fabricated oral step-down dose, and an old packet does not establish that it was ever administered during this admission.`,
[
'Previously received Cefotaxime 2 g IV every 8 hours during initial treatment; it was stopped when the preliminary report required a different approach.',
'Stop Cefepime 2 g IV every 8 hours after final susceptibility review today; its similar spelling does not make it equivalent to the active cephalosporin.',
'Start Cefazolin 2 g IV every 8 hours for 14 days after drainage and infection-service review; this is the current culture-directed regimen.',
'Previously received Meropenem 1 g IV every 8 hours for 2 days during instability; the completed escalation is not continued in the narrowed plan.',
'If a new resistant isolate is confirmed, consider Ceftazidime-avibactam IV after specialist review; dose and duration remain unspecified rather than inferred.',
'Continue Paracetamol 650 mg PO every 8 hours PRN for discomfort for 3 days; symptom relief is separate from the antimicrobial schedule.',
'Hold Methotrexate 15 mg PO once weekly during the acute infection until the rheumatology team documents a restart decision; do not convert weekly dosing to daily.',
'No Linezolid is prescribed because current gram-positive coverage is adequate; discussing an alternative does not establish a second active regimen.'
],[
'Blood Culture performed before treatment grew methicillin-susceptible Staphylococcus aureus; the final identity and susceptibility belong to this blood sample.',
'Wound Culture performed at drainage grew the same susceptible organism; this separate specimen supports source assessment but is not a repeat blood result.',
'Blood Culture performed after drainage showed no growth; the follow-up negative occurrence remains distinct from the original positive culture.',
'Order CBC tomorrow using whole blood for toxicity and response review; the planned count has no result in this recommendation.',
'Order Serum Creatinine tomorrow using serum before further renal-dose review; no undocumented clearance or replacement dose should be calculated.',
'Echocardiogram performed yesterday showed no vegetation; the completed negative result does not erase the documented bloodstream infection.',
'Consider MRI Spine if new focal back pain develops; this symptom-triggered investigation is not an already performed study or a confirmed new diagnosis.'
],['similar-cephalosporins','escalation-deescalation','repeat-culture-positive-negative','weekly-hold','conditional-resistance']);

add('Oncology with multiple treatment lines',
`A fictional adult with metastatic lung adenocarcinoma attends after interval progression on a previous systemic treatment. Performance status has declined modestly but the person remains independent in basic activities. There is no new focal neurological deficit or severe resting breathlessness. The record includes an earlier platinum combination, a discontinued maintenance agent and a current targeted treatment selected after molecular testing. A future alternative is discussed for contingency planning but is not prescribed during this visit. The patient asks whether the presence of several regimen names means all are intended together. The oncologist explains the treatment-line chronology and distinguishes evidence of prior exposure from the present signed plan. A copied radiology date conflicts with the summary heading, so the original report is requested.`,
`The discussion includes symptom burden, treatment goals and the need for reassessment if tolerance worsens. The current oral therapy is not combined automatically with the older cytotoxic medicines. A possible future switch depends on progression confirmation and multidisciplinary review. The patient is asked to bring the original packets and the full pathology addendum. No body-surface-area quantity is converted to a total dose in this narrative. Fever, marked diarrhea, new dyspnea or severe rash warrants prompt assessment. Historical toxicity belongs to the drug and treatment line described, rather than transferring to every later agent. The remaining uncertainty about report timing should be visible, and a molecular result should not become a medication dose or a radiological response finding.`,
[
'Previously received Carboplatin AUC 5 IV every 21 days for 4 cycles during first-line treatment; no milligram conversion is supplied in this historical summary.',
'Previously received Pemetrexed 500 mg/m2 IV every 21 days for 4 cycles with the earlier combination; that exposure is not concurrent current treatment.',
'Stop Pembrolizumab 200 mg IV every 21 days after the documented progression review; the discontinued schedule should not remain an active infusion order.',
'Continue Osimertinib 80 mg PO once daily for 30 days according to the present molecularly directed plan; this is the active treatment line.',
'If progression on the current treatment is confirmed, consider Docetaxel IV after multidisciplinary review; the future option has no authorized dose in this note.',
'Continue Folic acid 5 mg PO once daily for 14 days during reconciliation of the recent prior regimen support; it does not establish ongoing cytotoxic treatment.',
'Give Loperamide 2 mg PO PRN for diarrhea under the oncology supportive-care plan; no additional duration or maximum amount is supplied here.',
'No Erlotinib is prescribed because it was discussed as a historical alternative; the similar targeted-therapy class does not make it a second active medicine.'
],[
'EGFR Mutation Analysis performed on tumor detected an exon 19 deletion; the completed molecular finding supports the treatment discussion but is not a radiology result.',
'CT Chest performed at the recent reassessment showed interval progression; the exact report date remains uncertain between the copied header and summary.',
'Order MRI Brain next week for staging reassessment; imaging has not yet occurred and there is no new intracranial finding documented.',
'Order CBC in 14 days using whole blood while assessing treatment tolerance; the planned count has no measured result in this encounter.',
'Order Liver Function Test in 14 days using serum; no future transaminase values should be invented from the historical treatment narrative.',
'CEA performed last month was 32 ng/mL; the tumor-marker concentration belongs to that historical occurrence and not to a future imaging appointment.',
'Consider Tissue Biopsy if progression remains uncertain after review; the conditional procedure has not been performed and no new resistance result exists.'
],['multiple-lines','AUC-no-conversion','targeted-current','future-alternative','molecular-versus-imaging']);

add('Endocrinology and thyroid disease with inconsistent use',
`A fictional adult attends endocrine review for fatigue, palpitations and an inconsistent thyroid-replacement history. The person alternates between two old packet strengths, sometimes doubles a missed dose without advice and cannot reconstruct the previous fortnight accurately. There is no chest pain, syncope or acute confusion. Examination is stable without marked tremor or a new neck mass. The clinician does not infer a single reliable current daily amount from the contradictory packet history. A prior antithyroid course belongs to a different phase of illness and is not being resumed today. The signed plan below standardizes future administration, while the actual recent exposure remains uncertain. Historical imaging is available, but a future repeat decision depends on a clinical indication rather than the mere presence of an old report.`,
`The patient receives an administration chart that separates the replacement tablet from supplements and meals. A brand is reconciled with its documented generic identity, but the old and new packets must not become two simultaneous prescriptions. The dose change is prospective; it does not rewrite the prior laboratory result as though the new amount had already been taken for weeks. The person is asked to bring all packets and avoid self-adjustment until reviewed. Worsening palpitations, fainting or chest symptoms warrants prompt assessment. The uncertainty about adherence remains part of the record. No exact cumulative exposure, missed-dose replacement scheme or numerical laboratory target is invented by the extraction system.`,
[
'Decrease Levothyroxine to 75 mcg PO once daily for 42 days as the new standardized instruction; the prior alternating amounts are not simultaneous current orders.',
'Previously took Thyronorm 100 mcg PO on some mornings according to the packet history; actual frequency is uncertain and this brand is documented as levothyroxine.',
'Previously took Carbimazole 5 mg PO once daily during an earlier hyperthyroid phase; it was discontinued and is not restarted at this review.',
'Continue Propranolol 10 mg PO twice daily for 7 days pending symptom review; the short course is separate from the longer replacement reassessment interval.',
'Continue Calcium carbonate 500 mg PO once daily for 30 days, separated from the replacement tablet by 4 hours; the spacing instruction must retain its relationship.',
'Continue Ferrous sulfate 200 mg PO once daily for 30 days, also separated from the replacement tablet by 4 hours; no elemental amount is calculated.',
'If palpitations persist, consider Bisoprolol PO only after review of the existing beta-blocker; no second beta-blocker dose is authorized by this discussion.',
'No Liothyronine is prescribed because combination treatment is not indicated in the present plan; the discussed name must not become an active prescription.'
],[
'TSH performed last week was 0.08 mIU/L; the completed result reflects the uncertain previous exposure rather than the newly standardized dose.',
'Free T4 performed last week was 1.9 ng/dL; this distinct analyte must not inherit the numeric value or units of the adjacent thyroid result.',
'Order TSH in 6 weeks using serum after a consistent administration period; the repeat occurrence has no result yet and remains future.',
'Order Free T4 in 6 weeks using serum; the prospective order must remain separate from the already completed measurement of the same analyte.',
'Thyroid Ultrasound performed two years ago showed a small stable nodule; the historical image does not establish a new imaging appointment.',
'ECG performed today showed sinus rhythm; this completed finding belongs to the current symptom assessment and is not a medication administration.',
'Consider Thyroid Ultrasound if a new neck finding develops; this conditional repeat is neither scheduled unconditionally nor already performed.'
],['brand-generic','uncertain-adherence','micrograms','spacing-relation','repeat-thyroid-results']);

add('Psychiatry and polypharmacy reconciliation',
`A fictional adult attends a planned psychiatric follow-up with a supporter after several weeks of low mood, poor sleep and anxiety. There is no current intoxication, delirium or overt manic syndrome. Risk assessment and support planning are documented by the treating clinician; a medication list is not a substitute for that assessment. An older discharge sheet includes medicines that were unsuccessful or poorly tolerated. The current encounter records a gradual change rather than an immediate simultaneous increase in every psychotropic. The person sometimes used a relative's leftover tablet but cannot identify its ingredient; that exposure remains unknown rather than mapped to a familiar brand. The clinician asks about daytime sedation, falls and adherence without assuming that a filled prescription proves actual use.`,
`The supporter will help maintain a single chart and bring packets to the next appointment. A limited rescue option remains conditional and is not evidence of regular daily administration. Abrupt self-discontinuation is discouraged, while any planned taper must retain its own sequence. Historical unsuccessful treatments should remain visible without appearing as current prescriptions. The patient knows the agreed route for urgent assessment if mental state deteriorates or immediate safety concerns arise. The plan also addresses sleep routine and substance use. No starting dose is inferred for a future augmentation option. A proposed laboratory investigation has not occurred merely because its purpose was discussed, and completed monitoring results must stay attached to their actual tests.`,
[
'Increase Sertraline to 100 mg PO once daily for 30 days after review of tolerability; the earlier 50 mg instruction is superseded prospectively.',
'Continue Quetiapine 25 mg PO at bedtime for 14 days pending review of sedation; this is not an instruction to transfer the antidepressant dose.',
'Decrease Clonazepam to 0.25 mg PO at bedtime for 7 days, then 0.125 mg at bedtime for 7 days; preserve both taper steps separately.',
'Previously took Fluoxetine 20 mg PO once daily last year and stopped after inadequate response; the historical trial is not a concurrent antidepressant order.',
'Previously took Olanzapine 5 mg PO at bedtime and stopped after weight gain; the old list must not silently create duplicate current antipsychotics.',
'If marked short-term anxiety persists, consider Hydroxyzine PO after review of sedation risk; no dose is documented and it is not an unconditional prescription.',
'Continue Metformin 500 mg PO twice daily for 30 days under the existing metabolic plan; its presence does not establish a new psychiatric diagnosis.',
'No Lithium is started today because augmentation remains a future specialist discussion; mentioning the option does not authorize a dose or prove treatment exposure.'
],[
'ECG performed last month showed QTc 430 ms; this historical monitoring result belongs to the tracing and not to a drug quantity.',
'Order CBC next week using whole blood as part of medication monitoring; no measured count is documented for the planned sample.',
'Order Liver Function Test next week using serum; the panel is prospective and should not be displayed as already completed.',
'Order Fasting Blood Sugar next week using fasting blood during metabolic follow-up; the plan supplies no current glucose concentration.',
'Lipid Profile performed three months ago showed elevated triglycerides; the qualitative completed finding should not become a fabricated numeric laboratory result.',
'TSH performed last month was within the laboratory reference range; no precise value is provided and none should be inferred from that phrase.',
'No Lithium Level is ordered because treatment has not started; this explicitly negated investigation must not be treated as routine completed monitoring.'
],['psychotropic-history','benzodiazepine-taper','future-augmentation','unidentified-pill','metabolic-monitoring']);

add('Rheumatology and immunosuppression safety screening',
`A fictional adult with inflammatory polyarthritis is reviewed for persistent morning stiffness and functional difficulty despite an established disease-modifying regimen. There is no current fever, productive cough or active skin infection. The patient brings a weekly organizer that contains a tablet in every daily compartment, creating concern about misunderstanding the weekly medicine. The clinician immediately separates the intended prescription from possible administration error and asks the pharmacy to verify the dispensing history. A biological option is discussed because symptoms remain active, but treatment cannot begin before safety review. Prior treatment failure and a temporary interruption are recorded independently. Joint swelling is present without a newly documented extra-articular complication. The encounter does not establish that screening consent equals a completed negative infection evaluation.`,
`The patient demonstrates the revised weekly schedule and understands that a similarly colored supplement is taken on a different day. The team documents both the intended plan and unresolved actual exposure, rather than assuming perfect adherence. New fever, mouth ulcers, unexpected bruising or breathlessness requires urgent review. No future biological dose is inferred from a product leaflet. The steroid bridge has a finite short-term instruction; it should not become a permanent dose solely because an older letter listed it. Previous infectious screening results remain historical and do not automatically satisfy a new pre-treatment review. The planned follow-up includes original dispensing records and the completed safety investigations before any new immunosuppressive agent is authorized.`,
[
'Hold Methotrexate 15 mg PO once weekly until the possible administration error is reviewed; weekly intent must not be converted into an authorized daily schedule.',
'Continue Folic acid 5 mg PO once weekly on the day after the disease-modifying tablet according to the reconciled plan; preserve this relative timing relationship.',
'Continue Hydroxychloroquine 200 mg PO once daily for 30 days pending review; no patient-specific weight-based maximum is calculated from this note.',
'Start Prednisolone 5 mg PO once daily for 7 days as a short bridge; the stated duration does not authorize indefinite daily treatment.',
'Previously took Sulfasalazine 500 mg PO twice daily and stopped after intolerance; the historical trial is not resumed during this encounter.',
'If infection screening and specialist approval are satisfactory, consider Adalimumab subcutaneously; no starting dose or administration date is authorized by this discussion.',
'Give Paracetamol 650 mg PO every 8 hours PRN for pain for 5 days; the rescue schedule is not the dosing frequency of the weekly therapy.',
'No Etanercept is prescribed today because biological selection remains unresolved; the alternative must not be displayed as an additional active injection.'
],[
'Order CBC today using whole blood because of possible medication misadministration; there is no current count in this recommendation paragraph.',
'Order Liver Function Test today using serum for toxicity review; the prospective panel must not inherit a prior normal result.',
'Order Serum Creatinine today using serum before further disease-modifying treatment; no undocumented dose adjustment is calculated by the extractor.',
'Order Hepatitis B Surface Antigen before any biological therapy using serum; the planned screening investigation has no result yet.',
'Order Quantiferon TB Gold before any biological therapy using blood; this screening request does not establish a confirmed infection or a completed negative result.',
'Chest X-ray performed last year was unremarkable; the historical image does not prove that current pre-treatment screening has been completed.',
'Consider MRI Hand if the inflammatory examination remains equivocal after follow-up; this conditional imaging discussion is not a performed study.'
],['weekly-versus-daily','possible-administration-error','proposed-biologic','relative-supplement-day','safety-screening']);

add('Emergency department trauma and discharge advice',
`A fictional adult is assessed after a low-speed road accident with a superficial forearm wound and localized ankle pain. The person remained conscious and recalls the event. There is no persistent vomiting, progressive headache, focal weakness or breathing difficulty. Initial treatment was given in the emergency area, and the present note records both that completed care and the planned discharge advice. A copied trauma template lists procedures that were considered but not performed. The patient is able to mobilize with support after reassessment. The wound was irrigated and no gross contamination remains. The clinician distinguishes an injected emergency medicine from a take-home tablet, and a vaccine administration from an antibiotic course. No long-term treatment is implied by a single emergency bolus.`,
`The patient is given written wound-care and return instructions, including review for increasing pain, spreading redness, new numbness or persistent vomiting. A relative will stay overnight, and safe mobilization is discussed. A medication given before the wound procedure should not appear as a recurring discharge prescription. The clinic follow-up is conditional on persistent symptoms unless a definite appointment is explicitly documented. A negative image belongs to the anatomical region actually examined and should not be transferred to an unperformed scan. The note does not infer an injection volume from a local anesthetic concentration. The person can distinguish regular advice, PRN symptom relief and a contingency that requires a new clinical assessment.`,
[
'Previously received Fentanyl 50 mcg IV once in the emergency department for the painful wound procedure; the bolus is historical and not a discharge infusion.',
'Previously received Lidocaine 1% by local infiltration once before suturing; no total injection volume is documented and none should be calculated.',
'Previously received Tetanus toxoid 0.5 mL intramuscularly once after vaccination review; this completed administration is not a repeated daily antibiotic prescription.',
'Start Paracetamol 650 mg PO every 8 hours PRN for pain for 3 days as discharge advice; the oral amount is separate from the injected analgesic.',
'If pain persists despite first-line relief, consider Ibuprofen PO after reassessment of contraindications; no dose is authorized by the present contingency.',
'No Ceftriaxone is prescribed because the cleaned superficial wound has no current indication for systemic prophylaxis; the discussed option is not administration.',
'Previously took Aspirin 75 mg PO once daily for an old self-reported indication; actual current use is uncertain and requires reconciliation before renewal.',
'Hold Clopidogrel 75 mg PO once daily pending same-day review of its actual indication after the bleeding-risk discussion; this is not a permanent discontinuation.'
],[
'X-ray Ankle performed today showed no fracture; this completed negative finding belongs to the injured ankle and not to a head scan.',
'Chest X-ray performed today showed no acute traumatic abnormality; the narrative result should remain associated with the chest examination.',
'No CT Brain is ordered because current reassessment does not meet the documented imaging pathway; the negated study must not be labeled completed.',
'Consider CT Brain if recurrent vomiting, worsening headache or neurological change develops; this separate conditional occurrence is not an unconditional appointment.',
'Consider Wound Culture if purulent drainage appears; the specimen would be wound material and no microbiology result exists at discharge.',
'CBC performed today showed stable hemoglobin; no numerical concentration is documented and one must not be fabricated from the analgesic quantities.',
'Order X-ray Ankle in 7 days if focal pain persists after review; this conditional repeat must remain distinct from the already completed negative examination.'
],['emergency-versus-discharge','vaccine-volume','local-concentration-no-volume','negated-and-conditional-same-scan','trauma']);

add('Long poorly formatted discharge narrative with reversed chronology',
`This entirely fictional discharge account was assembled from ward prose, a medication sheet and two delayed entries. The person was admitted with a respiratory infection on a background of diabetes and chronic cardiac disease. The narrative first describes the discharge morning, then returns to the emergency presentation and finally records a correction from the preceding evening. The patient is now comfortable on room air and tolerating meals; on arrival there had been fever and poor intake. A family member's medication list was copied before the hospital list was reconciled. The treating clinician explicitly asks readers to retain the sequence rather than assume the last appearance of a medicine always represents the final decision. The wound mentioned in an old template belongs to a previous admission and has no current drainage or new treatment.`,
`At discharge the person understands the finite rescue instructions, the standing medicines and the treatment that remains interrupted. A late-entered statement about admission therapy is historical even though it appears after the discharge decisions. Two duplicate laboratory names refer to different collection times, and a completed result must not populate the future order. The family will bring the home packets and the corrected chart to follow-up. New breathlessness, fever, chest pain or inability to eat warrants earlier assessment. No unlisted oral conversion is inferred from an intravenous course. The poor formatting is deliberate: semicolons, short headings and changes of capitalization reproduce merged documentation, while each clinically meaningful instruction remains supported by an explicit source passage.`,
[
'discharge rx: Continue Metformin 500 mg PO twice daily for 30 days after recovery of intake; this is the final outpatient instruction after the admission interruption.',
'earlier admission entry: Previously received Ceftriaxone 2 g IV once daily for 5 days; that completed inpatient course does not require an inferred oral replacement.',
'late correction: Stop Azithromycin 500 mg PO once daily after the completed 3-day course; the old admission list must not reactivate treatment.',
'current chart: Continue Bisoprolol 2.5 mg PO once daily for 30 days; its maintenance dose is independent of the neighboring short-course antimicrobial.',
'discharge symptom advice: Give Paracetamol 650 mg PO every 8 hours PRN for discomfort for 3 days; the contingency is not proof of administration.',
'admission history repeated later: Previously took Glimepiride 2 mg PO each morning before admission; no discharge renewal is intended after the reported low readings.',
'final signed hold: Hold Empagliflozin 10 mg PO once daily until outpatient review after full recovery; the earlier home list does not cancel this interruption.',
'older emergency line: Previously received Furosemide 40 mg IV once on arrival; that isolated administration does not define the current maintenance schedule.',
'final discharge chart: Continue Furosemide 20 mg PO once daily for 7 days pending review; retain this occurrence separately from the earlier intravenous bolus.'
],[
'admission labs: Serum Creatinine performed on arrival was 1.8 mg/dL; the copied value is historical despite appearing late in the assembled narrative.',
'discharge labs: Serum Creatinine performed this morning was 1.1 mg/dL; this later occurrence has its own result and must not overwrite the admission measurement.',
'follow-up plan: Order Serum Creatinine in 7 days using serum; no result is documented for the planned future collection.',
'ward imaging: Chest X-ray performed during admission showed improving lower-zone opacity; the completed narrative finding is not a future imaging order.',
'late admission microbiology: Blood Culture performed before treatment showed no growth; that negative result belongs to the sampled blood and not the radiology examination.',
'follow-up plan: Order CBC in 7 days using whole blood; no future count is supplied in the discharge recommendation.',
'return advice: Consider Chest X-ray if cough or breathlessness worsens after reassessment; this conditional repeat is distinct from the completed ward examination.'
],['poor-formatting','reverse-chronology','duplicate-drug-routes','repeat-test-three-times','final-hold']);

add('Abbreviation-heavy Indian hospital recommendations',
`An entirely fictional OP review concerns an adult with longstanding metabolic disease, stable coronary disease and treated thyroid dysfunction. The referral uses mixed English abbreviations and brand names, and the person brings strips with generic ingredients printed in small type. BP and meal timing were recorded inconsistently, but there is no current chest pain, focal weakness or symptomatic low glucose. The clinician documents generic equivalents where known rather than guessing an ingredient from a brand alone. OD means once daily in this context and is not a right-eye route. BD and HS remain frequency expressions rather than drug names. A copied inpatient heading is retained for historical exposure only; it does not convert today's oral recommendations into intravenous treatment. The final page is signed after packet reconciliation.`,
`Counseling uses the same timing language as the reconciled chart so the patient can identify morning, evening and bedtime instructions. The family is asked to bring any combination tablets before substituting them because a similar brand suffix can contain a different ingredient. A PRN instruction remains conditional on symptoms, while a held medicine should not be resumed simply because it appears on an old strip. The follow-up paper lists future tests alongside old results; those statuses must remain separate. New chest discomfort, fainting or poor intake requires earlier review. No tablet count or ingredient is inferred for an unidentified combination brand, and the note does not claim that shorthand resolves all ambiguity.`,
[
'Rx Continue Glycomet (Metformin) 500 mg, 1 tab PO BD x 30 days with meals; the documented generic equivalent is explicit rather than guessed from the brand.',
'Rx Continue Ecosprin (Aspirin) 75 mg, 1 tab PO OD x 30 days after food; OD here is a daily frequency and not an ophthalmic route.',
'Rx Continue Telma (Telmisartan) 40 mg, 1 tab PO OD x 30 days; retain the generic association without importing another strip strength.',
'Rx Continue Thyronorm (Levothyroxine) 50 mcg, 1 tab PO OD x 30 days before breakfast; micrograms must not become milligrams during shorthand expansion.',
'Rx Continue Atorva (Atorvastatin) 20 mg, 1 tab PO HS x 30 days; the bedtime frequency belongs to this packet and is not a new drug.',
'Rx Give Dolo (Paracetamol) 650 mg, 1 tab PO SOS for pain x 3 days; SOS is as-needed use and does not establish a scheduled dose.',
'Rx Hold Jardiance (Empagliflozin) 10 mg PO OD pending review after poor intake; the old home list does not cancel the current hold.',
'Past IP: Previously received Ceftriaxone 1 g IV OD x 3 days during an old admission; this abbreviated historical entry is not an OP prescription.'
],[
'Old rpt: HbA1c performed last month was 7.9%; the historical percentage is not the tablet dose in the adjacent OP recommendation.',
'Adv Order FBS tomorrow using fasting blood; the abbreviation is explicitly documented as Fasting Blood Sugar and no result is available yet.',
'Adv Order PPBS tomorrow using post-meal blood; the abbreviation is explicitly documented as Postprandial Blood Sugar and is a future investigation.',
'Adv Order RFT next week using serum; the abbreviation means Renal Function Test and individual panel components have no separate documented results.',
'Adv Order TSH in 6 weeks using serum; the planned thyroid measurement should not inherit the historical metabolic percentage.',
'Old rpt: ECG performed last visit showed sinus rhythm; this completed tracing is separate from the future laboratory collection plan.',
'No CXR is ordered today while asymptomatic; CXR means Chest X-ray and the negated shorthand should not become a completed image.'
],['Indian-brands','explicit-generic','OD-BD-HS-SOS','panels','abbreviation-negation']);

add('Contradictory clinical instructions requiring abstention',
`A fictional adult is referred because three unsigned lists disagree about antihypertensive and anticoagulant treatment. One list was typed at a prior visit, another was transcribed by a relative and the third appears in a draft discharge summary. None is clearly identified as the current signed prescription. The person cannot distinguish tablet strengths by appearance and reports following whichever packet was closest at hand. There is no acute chest pain, bleeding, focal weakness or symptomatic hypotension during this review. The clinician explicitly documents uncertainty rather than selecting the most convenient dose. A separate short-term symptomatic plan is clear and can be extracted normally. Two investigation dates also conflict: the appointment card suggests a future examination, while a copied report heading suggests it already occurred. The original report is not available.`,
`The pharmacy and referring team are asked to provide a reconciled signed list before long-term renewals. This encounter must preserve both conflicting amounts and the unresolved current status. The absence of a definitive answer is a source-supported abstention, not an invitation to invent a normalized daily dose. The patient receives clear advice to seek urgent care for chest pain, neurological symptoms, significant bleeding or fainting. The family will bring packets and original investigation documents. The clinician does not cancel all prior care; instead, uncertain instructions remain quarantined for verification while the explicitly documented supportive instruction remains usable. A future test must not inherit an unverified completed result from a different dated document.`,
[
'Unclear whether Amlodipine is currently taken as 5 mg or 10 mg PO once daily because the unsigned lists conflict; do not select either amount as confirmed.',
'Unclear whether Telmisartan is currently taken as 40 mg or 80 mg PO once daily; packet color does not resolve the contradictory written strengths.',
'Unclear whether Warfarin is still taken as 2 mg or 3 mg PO each evening; no reliable current dose or restart instruction is authorized.',
'Unclear whether Apixaban replaced the older anticoagulant; one unsigned note mentions 5 mg PO twice daily, but current use cannot be confirmed.',
'Hold Ibuprofen pending review of the bleeding and renal risks; no dose is documented and the interruption does not establish a prior regular schedule.',
'Give Paracetamol 500 mg PO every 8 hours PRN for discomfort for 3 days as the clear short-term instruction; no other analgesic dose should contaminate it.',
'Previously took Hydrochlorothiazide 12.5 mg PO once daily last year and stopped after dizziness; that history is separate from the unresolved current lists.',
'No Enoxaparin is prescribed while anticoagulant reconciliation is pending; the bridge discussed by the referrer is not a confirmed new order.'
],[
'Unclear whether Echocardiogram was completed yesterday or is booked next week; the conflicting documents do not support a confirmed result or a single definite status.',
'Unclear whether INR was collected this week; an undated value of 2.1 appears on a loose sheet and cannot be assigned to a reliable collection date.',
'Order CBC tomorrow using whole blood as a definite new recommendation; no completed count is supplied in this encounter.',
'Order Serum Creatinine tomorrow using serum; this unambiguous future order should remain extractable despite the surrounding contradictory medication history.',
'Order Serum Potassium tomorrow using serum; no result is available and the dose numbers in the medication section are unrelated.',
'No CT Brain is ordered in the absence of a new neurological indication; the negated investigation is not proof of a completed scan.',
'Consider ECG if new palpitations develop; this conditional plan must not be promoted into an unconditional completed investigation.'
],['contradictory-dose','uncertain-status','quarantine-required','conflicting-test-date','preserve-clear-facts']);

add('Maximum-difficulty mixed oncology and infection case',
`A fictional adult with metastatic colorectal cancer, chronic kidney impairment, diabetes and a remote thrombotic event is reviewed after a febrile admission between chemotherapy cycles. The source merges an oncology worksheet, an infection-service note and a patient-reported home list. Body weight is 62 kg and recorded body surface area is 1.68 m2, but neither value authorizes an undocumented absolute dose calculation. The previous cycle included a prolonged pump component. The next cycle is deferred pending recovery, while an antibiotic has already been narrowed after cultures. A copied header gives a discharge date before the documented last fever; this discrepancy remains unresolved. The patient has mild distal tingling and reduced appetite without active bleeding or shock. An allergy history is explicit and must not become a new antimicrobial order.`,
`The oncologist asks the team to preserve current, held, discontinued and hypothetical therapies separately. Similar drug names occur in the antimicrobial timeline, and the pump component appears far from the initial regimen heading. The nurse will verify the infusion worksheet before any treatment resumes. The family is taught to seek urgent review for fever, bleeding, pump malfunction, worsening breathlessness or inability to drink. Qualitative molecular findings and repeated laboratory values have distinct evidence. An old home packet does not cancel a current interruption. A future oncology alternative is a discussion rather than an administered regimen. The document intentionally leaves the conflicting date, missing restart date and unsupported absolute dose unresolved, while retaining the source-supported relative doses and component schedules.`,
[
'Penicillin is listed as an allergy after a prior immediate reaction; this is not active treatment and no re-exposure is ordered in the mixed recommendation.',
'Hold Oxaliplatin 85 mg/m2 IV over 2 hours on Day 1 every 14 days until infection recovery; do not calculate an absolute dose from recorded BSA.',
'Hold Leucovorin 400 mg/m2 IV over 2 hours on Day 1 every 14 days pending cycle clearance; its amount must not transfer to the adjacent cytotoxic agent.',
'Hold 5-FU 400 mg/m2 IV bolus on Day 1 followed by 5-FU 2400 mg/m2 continuous IV infusion over 46 hours every 14 days until oncology clearance.',
'Hold Bevacizumab 5 mg/kg IV every 14 days pending wound and bleeding-risk review; the weight-based instruction is not the antimetabolite infusion amount.',
'Previously received Cefotaxime 2 g IV every 8 hours for initial empiric treatment; that earlier agent was stopped after the final susceptibility review.',
'Start Ceftriaxone 2 g IV once daily for 7 days as the narrowed active treatment; its similar name does not make the historical cephalosporin current.',
'Hold Metformin 500 mg PO twice daily during poor intake and renal instability; the patient-reported home packet does not establish present administration.',
'If fever recurs after urgent assessment, consider Cefepime IV under infection-service review; no new dose or duration is authorized by this contingency.',
'Previously took Capecitabine 1000 mg/m2 PO twice daily during an earlier treatment line; the historical course is not the current pump-based regimen.',
'If progression is confirmed after recovery, consider Irinotecan IV as a future alternative; no patient-specific dose or immediate switch is documented.',
'Continue Apixaban 2.5 mg PO twice daily for 14 days after the documented specialist review; this clearly stated instruction remains separate from held oncologic treatment.'
],[
'Serum Creatinine performed on admission was 2.0 mg/dL; this historical value retains its own occurrence rather than overwriting the later recovery sample.',
'Serum Creatinine performed this morning was 1.4 mg/dL; the improved value belongs to this repeated renal test and not to a tumor marker.',
'Order Serum Creatinine tomorrow using serum before reassessing interrupted medicines; no future result or calculated clearance is documented.',
'CBC performed this morning showed neutropenia; the qualitative finding is not an invented absolute count and does not itself authorize a new chemotherapy cycle.',
'Order CBC in 3 days using whole blood before cycle review; the planned count must not inherit the qualitative finding from the completed sample.',
'Blood Culture performed before antibiotics grew susceptible Escherichia coli; this result belongs to the blood specimen and the initial collection time.',
'CEA performed last month was 26 ng/mL; the marker value must not be associated with renal testing or a chemotherapy dose.',
'KRAS Mutation Analysis performed on archived tumor detected a pathogenic variant; the completed molecular finding is distinct from a future response scan.',
'Order CT Chest Abdomen Pelvis after infection recovery for disease reassessment; no future response finding or definite appointment date is documented.',
'Consider Bone Marrow Aspiration if cytopenias persist after recovery; the conditional invasive investigation is not completed and has no documented result.'
],['mixed-oncology-sepsis','long-distance-components','mg/kg-mg/m2','multiple-lines','allergy','repeated-results','date-conflict','conditional-escalation']);

export function generate() {
  if(cases.length!==25) throw new Error(`Expected 25 cases, got ${cases.length}`);
  fs.mkdirSync(path.join(root,'cases'),{recursive:true});
  const manifest={benchmarkId:'apollo-adversarial-25-v1',createdDate:'2026-11-30',synthetic:true,
    independentlyClinicianAdjudicated:false,wordCountMethod:'Unicode letter/number tokens; hyphenated compounds count separately',
    splitProtocol:'Cases 01-18 development; cases 19-25 sealed final, executed only after repair freeze.',cases:[]};
  for(let i=0;i<cases.length;i++){
    const c=cases[i],id=`AP25-${String(i+1).padStart(2,'0')}`;
    // Case 22 intentionally retains a single poorly formatted narrative, using short
    // inline section markers instead of paragraph layout.
    let text=`SYNTHETIC CLINICAL RECOMMENDATION\nCase ${id}; fictional patient SYNTH-${id}; fictional encounter ENC-${id}.\n${c.title}\n\nCLINICAL CONTEXT:\n${c.background}\n\nMEDICATION RECONCILIATION AND RECOMMENDATIONS:\n${c.medications.join('\n')}\n\nINVESTIGATIONS AND RESULTS:\n${c.investigations.join('\n')}\n\nHANDOVER AND FOLLOW-UP:\n${c.handover}\n`;
    if(i===21)text=text.replace(/\n+/g,' ; ');
    const words=text.match(/[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*/gu).length;
    const whitespaceWords=text.trim().split(/\s+/).length;
    if(whitespaceWords<500)throw new Error(`${id}: only ${whitespaceWords} whitespace-delimited words`);
    fs.writeFileSync(path.join(root,'cases',`${id}.txt`),text,'utf8');
    manifest.cases.push({caseId:id,title:c.title,wordCount:whitespaceWords,unicodeWordCount:words,
      sha256:createHash('sha256').update(text,'utf8').digest('hex'),file:`cases/${id}.txt`,
      patientId:`SYNTH-${id}`,encounterId:`ENC-${id}`,split:i<18?'development':'sealed_final',challenges:c.challenges});
  }
  manifest.totalWords=manifest.cases.reduce((s,c)=>s+c.wordCount,0);
  fs.writeFileSync(path.join(root,'manifest.json'),JSON.stringify(manifest,null,2)+'\n');
  console.log(JSON.stringify({cases:25,totalWords:manifest.totalWords,minWords:Math.min(...manifest.cases.map(c=>c.wordCount))}));
}
if(process.argv[1]&&path.resolve(process.argv[1])===fileURLToPath(import.meta.url))generate();
