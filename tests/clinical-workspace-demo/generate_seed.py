"""Generate fictional OP recommendations for the local Apollo workspace; never import hospital notes."""
from hashlib import sha256
from pathlib import Path
import csv
import json

ROOT = Path(__file__).resolve().parent
DATASET = "apollo-synthetic-workspace-15-v1"
PREFIX = "SYNTHETIC DEVELOPMENT RECORD - NOT A REAL PATIENT.\n\n"

# Independently authored fictional examples in the supplied shorthand style.
# Deliberately preserve absent doses and conditional plans instead of filling them in.
PROFILES = [
    ("Lumbar radiculopathy", [
        "1. MRI LUMBO-SACRAL SPINE.\n2. CAP. GABAPIN 300 MG PER ORAL TWICE DAILY FOR 1 MONTH.\n3. TAB. PROTHIADEN 50 MG AT BEDTIME FOR 1 MONTH.\nPHYSIOTHERAPY - BACK EXTENSION AND STRETCHING EXERCISES.\nReview after one month with reports.",
        "MRI LS spine report reviewed.\nContinue physiotherapy and regular back exercises.\nContinue GABAPIN 300 mg twice daily for one month.\nLeft S1 root block to be considered if leg pain persists.\nDo not lift weights for three months.",
        "Persistent left leg pain on walking.\nPLAN LEFT S1 ROOT BLOCK AFTER PAIN CLINIC REVIEW.\nOrder CBP, ESR and serum creatinine before the procedure.\nContinue lumbar extension exercises.\nReview with reports.",
        "Follow-up after left S1 root block. Procedure completed at the previous visit.\nLeg pain improved.\nStop PROTHIADEN.\nContinue back extension and stretching exercises.\nRepeat MRI LS spine only if symptoms recur.\nReview after three months.",
    ]),
    ("Diabetes and hypertension", [
        "Continue TAB METFORMIN 500 mg per oral twice daily with meals.\nContinue TAB TELMA 40 mg once daily at 9 AM.\nFBS, PPBS, HBA1C, SERUM CREATININE, CUE.\nDIABETIC DIET WITH SMALL FREQUENT FEEDS.\nMonitor BP at home. Review with reports after one month.",
        "Reports reviewed. Glycaemic control requires follow-up.\nContinue METFORMIN 500 mg twice daily.\nContinue TELMA 40 mg once daily.\nFASTING LIPID PROFILE AND ECG.\nDaily walking and exercises; low salt diet.\nReview with SMBG records after one month.",
        "Continue diabetic and BP treatment as before. No new medicine prescribed today.\nREVIEW AFTER THREE MONTHS WITH FBS, PPBS, HBA1C AND CREATININE.\nUrine spot protein and urine spot creatinine if proteinuria persists.\nDiet and physical activity counselling given.",
        "Continue treatment.\nRepeat HbA1c after three months.\nReview with reports.",
    ]),
    ("Hypothyroidism", [
        "Continue TAB THYRONORM 50 mcg once daily before breakfast.\nTSH AND FREE T4.\nReview after six weeks with reports.\nRegular walking and weight management advised.",
        "Thyroid reports reviewed.\nContinue THYRONORM 50 mcg once daily before breakfast.\nCBC, vitamin B12 and serum calcium.\nContinue calcium tablets as previously advised; strength not specified in this note.\nReview with reports.",
        "Continue thyroid treatment.\nContinue THYRONORM 50 mcg once daily.\nRepeat TSH after three months.\nIf neck swelling increases, plan USG neck.\nReview after three months or earlier if symptoms worsen.",
        "TSH report reviewed at follow-up.\nContinue THYRONORM 50 mcg once daily before breakfast.\nUSG neck is planned for the next visit; not performed today.\nReview after three months with TSH.",
    ]),
    ("Inflammatory arthritis", [
        "Blood tests for CBP, ESR, CRP, rheumatoid factor IgM, Anti CCP, SGOT, SGPT and creatinine.\nX ray both hands AP view.\nBring old treatment papers.\nDecide on MTX after reports; no MTX order issued today.\nReview with reports.",
        "Blood reports reviewed. Persistent small-joint stiffness.\nContinue current treatment as per prior prescription.\nProtection from cold.\nConsider MTX at the next visit if flare persists, after review of liver function.\nRepeat CBP, ESR, SGOT and SGPT after four weeks.",
        "Prior FOLITRAX and FOLVITE use documented in old records.\nHold FOLITRAX pending repeat liver function tests.\nBlood tests for SGOT, SGPT, HBsAg and Anti HCV.\nDo not restart MTX until review.\nReview with reports after two weeks.",
        "Continue joint range-of-motion exercises.\nReview after one month.",
    ]),
    ("Chronic kidney disease and dialysis", [
        "CONTINUE HEMODIALYSIS THREE TIMES A WEEK.\nCONTINUE EPO AND CARNITOR AFTER HD AS PER RENAL PRESCRIPTION.\nDose and strength are not specified in this note.\nCBP, CUE, SERUM CREATININE, ELECTROLYTES, CALCIUM AND ALBUMIN.\nReview after one month.",
        "CONTINUE HD THREE TIMES A WEEK.\nFLUIDS 1500 CC PER DAY.\nAVOID NSAIDS.\nECG, 2D ECHO AND CXR NOW.\nContinue EPO after HD.\nReview with reports after ten days.",
        "Renal review.\nContinue dialysis schedule and medicines as per renal prescription.\nTRANSPLANT KIDNEY DOPPLER, PT/INR, APTT, CREATININE AND CRP TOMORROW.\nPlan renal biopsy only after reports and specialist clearance.\nReview with reports.",
        "Continue HD.\nPLAN KIDNEY TRANSPLANT AFTER CLEARANCE BY INFECTIOUS DISEASE TEAM.\nTransplant has not been performed.\nRP1 EVERY MONTH.\nContinue EPO and CARNITOR after HD.\nReview after one month.",
    ]),
    ("Epilepsy follow-up", [
        "1. TAB LEVIPIL 750 MG MORNING AND NIGHT TO CONTINUE.\n2. TAB LACOSAM 100 MG MORNING AND NIGHT TO CONTINUE.\nMRI BRAIN - EPILEPSY PROTOCOL (3 TESLA MRI).\nEEG.\nReview with reports after one month.",
        "No fresh seizure episodes since the previous visit.\nNo adverse effects reported.\nContinue LEVIPIL 750 mg twice daily.\nContinue LACOSAM 100 mg twice daily.\nMRI brain completed; report pending.\nReview after three months.",
        "MRI brain report reviewed: no acute intracranial abnormality documented.\nContinue anti-epileptic medicines as before.\nEEG to be repeated only if further episodes occur.\nRegular sleep schedule advised.\nReview after three months or SOS.",
        "Continue medicines.\nReview with reports.",
    ]),
    ("Knee osteoarthritis", [
        "X RAY BOTH KNEES AP AND LATERAL.\nCBP, ESR, URIC ACID, CREATININE AND RA FACTOR.\nPHYSIOTHERAPY - QUADRICEPS DRILL, KNEE ROM AND VMO EXERCISES.\nWeight reduction advised.\nReview with reports.",
        "X ray knee reports reviewed.\nContinue physiotherapy and knee range-of-motion exercises.\nTAB DOLO 650 mg one tablet if pain, as needed only.\nSoft footwear advised.\nReview after one month.",
        "Persistent limitation of walking despite physiotherapy.\nOrthopaedic consultation regarding TKR.\nPlan preoperative ECG, 2D ECHO and ortho profile if proceeding with surgery.\nTKR discussed; surgery not scheduled today.\nReview after orthopaedic opinion.",
        "Continue quadriceps and hip strengthening physiotherapy.\nTKR deferred at this visit.\nBone density DEXA lumbar spine, one region.\nConsider bisphosphonate treatment after DEXA and renal review; no drug dose prescribed today.\nReview with reports.",
    ]),
    ("Migraine", [
        "TAB CIPLAR LA 40 mg once daily for one month.\nTAB NAPROSYN 500 mg as and when necessary for headache.\nMRI BRAIN IF NO RELIEF.\nRegular sleep, meals and hydration advised.\nReview after one month.",
        "Headache frequency improved.\nContinue CIPLAR LA 40 mg once daily.\nNAPROSYN 500 mg only if headache recurs.\nMRI with MR angiogram brain planned if symptoms worsen; not ordered routinely today.\nReview after three months.",
        "MRI brain completed since last review. Report documented as normal.\nContinue CIPLAR LA as advised.\nMaintain headache diary and regular sleep.\nReview after three months or earlier if new symptoms occur.",
        "Continue preventive treatment.\nReview after three months.",
    ]),
    ("Cardiology and rhythm review", [
        "ECG, 2D ECHO, FASTING LIPID PROFILE, RFT AND FBS.\nContinue TAB CONCOR COR as per previous prescription; strength not specified.\nHome BP records to be maintained.\nReview with reports.",
        "ECG and ECHO reports reviewed.\nCarotid artery Doppler.\nCardiology rhythm review regarding need for further monitoring.\nContinue existing cardiac medicines.\nReview after two weeks with reports.",
        "EPS AND RFA DISCUSSED; PROCEDURE PLANNED AFTER CARDIOLOGY CLEARANCE.\nStop CONCOR COR three days prior to the scheduled procedure only.\nContinue other medicines as advised.\nPT/INR, APTT, CBP AND CREATININE BEFORE PROCEDURE.\nReview with reports.",
        "Follow-up after EPS and RFA. Procedure completed since the previous visit.\nECG today.\nCONCOR COR remains held pending cardiology review.\nNo new cardiac drug ordered in this note.\nReview after one month.",
    ]),
    ("Respiratory follow-up", [
        "CXR PA VIEW, CBP AND CRP.\nSTEAM INHALATION AND HYDRATION ADVISED.\nContinue inhalers as per previous chest physician prescription.\nReview with reports after one week.",
        "CXR report reviewed.\nContinue inhalers as previously advised.\nPLAN PULMONARY FUNCTION TEST AT THE NEXT VISIT.\nAvoid smoke exposure.\nReview after one month or SOS.",
        "PULMONARY FUNCTION TEST SCHEDULED FOR NEXT REVIEW; NOT COMPLETED TODAY.\nRepeat CBP and CRP only if fever recurs.\nContinue current inhalers.\nChest physician follow-up after one month.",
        "Follow-up with chest physician.\nReview with reports.",
    ]),
    ("Gynaecology and ovarian cyst review", [
        "USG WHOLE ABDOMEN AND TVS PELVIS.\nCA125 AND CBC.\nReview after one week with reports.\nNo new medication prescribed today.",
        "Pelvic scan reports reviewed.\nPLAN LAPAROSCOPY AND PROCEED, POSSIBLE LEFT OVARIAN CYSTECTOMY.\nProcedure discussed; not performed today.\nPreoperative ECG, 2D ECHO and anaesthesia review if surgery is scheduled.\nReview with reports.",
        "Laparoscopic ovarian cystectomy scheduled after preoperative clearance.\nCBP, RFT AND PT/INR BEFORE ADMISSION.\nPRESERVE HEALTHY OVARY WHERE FEASIBLE AS DISCUSSED.\nReview on the scheduled admission date.",
        "Postoperative follow-up after laparoscopic ovarian cystectomy.\nProcedure completed; histopathology report pending.\nReview with histopathology report after two weeks.\nUSG TVS pelvis after six months.\nNo new medicine ordered in this note.",
    ]),
    ("Antenatal follow-up", [
        "NT SCAN AND DOUBLE MARKER AFTER THREE WEEKS.\nContinue folic acid and calcium as per antenatal prescription; doses not specified here.\nLOW SALT, IRON RICH DIET.\nReview with scan report.",
        "Continue antenatal medicines as advised.\nOGTT, CUE AND TSH.\nGROWTH SCAN AFTER TWO WEEKS.\nDietitian review and regular antenatal follow-up.",
        "Growth scan completed; report reviewed at this visit.\nContinue folic acid and calcium as previously advised.\nRepeat growth scan after three weeks.\nReview after two weeks with CBC and CUE.",
        "Regular antenatal review.\nContinue prescribed treatment.",
    ]),
    ("Dyslipidaemia and lifestyle review", [
        "FASTING LIPID PROFILE, FBS, HBA1C AND TSH.\nLOW FAT, LOW CHOLESTEROL DIET.\nWalking, warm-up exercises and stretching advised.\nReview with reports after one month.",
        "Lipid profile reviewed.\nTAB ATORVA 20 mg at bedtime for thirty days.\nSGOT AND SGPT BEFORE NEXT REVIEW.\nContinue low fat diet and daily walking.\nReview after one month.",
        "Continue ATORVA 20 mg at bedtime.\nRepeat fasting lipid profile after three months.\nECG if exertional symptoms develop.\nWeight management and exercise counselling given.\nReview with reports.",
        "Fasting lipid profile report reviewed.\nContinue ATORVA 20 mg at bedtime.\nRepeat SGOT and SGPT after three months.\nNo additional lipid-lowering drug prescribed today.\nReview after three months.",
    ]),
    ("Dermatology and inflammatory skin disease", [
        "Protection from cold and regular skin care advised.\nCBP, ESR, SGOT, SGPT AND CREATININE.\nSun protection SPF 50 lotion.\nDecide on systemic treatment after reports.\nReview with reports.",
        "Blood reports reviewed.\nApremilast discussed as a treatment option; dose not prescribed in this note.\nContinue topical treatment as previously advised.\nRepeat CBP and liver function tests before systemic therapy.\nReview after one month.",
        "Prior MTX treatment recorded in history.\nHold MTX pending repeat SGOT and SGPT.\nContinue sun protection and current topical treatment.\nConsider alternative systemic therapy after reports.\nReview after two weeks.",
        "Continue skin care.\nReview with reports.",
    ]),
    ("Parkinsonism and mobility review", [
        "1. TAB SYNDOPA PLUS 125 mg four times daily.\n2. TAB PRAMIPEX 0.5 mg three times daily.\n3. CAP QUOGRESS 300 mg twice daily.\nAll medicines for three months.\nPhysiotherapy and regular mobility exercises.\nReview after three months.",
        "Continue SYNDOPA PLUS 125 mg four times daily.\nContinue PRAMIPEX 0.5 mg three times daily.\nContinue QUOGRESS 300 mg twice daily.\nMRI BRAIN AND NEUROLOGY REVIEW.\nRegular physiotherapy and gait exercises advised.",
        "MRI brain report reviewed.\nPET CT BRAIN planned to evaluate persistent symptoms.\nContinue existing medicines.\nNeurosurgical opinion regarding DBS only after neurological evaluation.\nReview with reports.",
        "PET CT brain completed. Report reviewed at this visit.\nContinue SYNDOPA PLUS and PRAMIPEX as previously prescribed.\nDBS remains a future consideration; no surgery scheduled.\nContinue gait training and balance exercises.\nReview after three months.",
    ]),
]


def generate():
    patients = []
    dates = ["2026-09-01T04:30:00Z", "2026-10-01T04:30:00Z", "2026-11-01T04:30:00Z", "2026-11-30T04:30:00Z"]
    for number, (profile, notes) in enumerate(PROFILES, 1):
        uhid = f"SYN-UHID-{number:03d}"
        encounters = []
        for visit, text in enumerate(notes[:4 if number % 2 else 3], 1):
            recommendations = PREFIX + text
            encounters.append({
                "opNumber": f"SYN-OP-{number:03d}-{visit:02d}",
                "opNoteId": f"SYN-NOTE-{number:03d}-{visit:02d}",
                "visitDate": dates[visit - 1],
                "recommendations": recommendations,
                "sourceHash": sha256(recommendations.encode()).hexdigest().upper(),
            })
        patients.append({"uhid": uhid, "synthetic": True, "profile": profile, "encounters": encounters})
    assert len(patients) == 15
    assert sum(len(p["encounters"]) for p in patients) == 53
    notes = [n for p in patients for n in p["encounters"]]
    assert len({n["recommendations"] for n in notes}) == 53
    for n in notes:
        assert "@" not in n["recommendations"] and "CONTACT INFORMATION" not in n["recommendations"]
    return {"datasetId": DATASET, "syntheticOnly": True, "patients": patients}


def sql_literal(value):
    return "'" + value.replace("'", "''") + "'"


def render_sql(dataset):
    # The generated JSON contains no raw attachment content or user-controlled SQL.
    payload = json.dumps(dataset["patients"], ensure_ascii=True)
    return r"""\set ON_ERROR_STOP on
BEGIN;
DO $guard$
BEGIN
  IF current_database() NOT IN ('cx_platform','cx_audit_test') OR inet_server_addr() NOT IN ('127.0.0.1'::inet,'::1'::inet) THEN
    RAISE EXCEPTION 'Synthetic seeding requires the explicitly named local development/test database';
  END IF;
  IF EXISTS(SELECT 1 FROM pg_namespace WHERE nspname='apollo_synthetic'
    AND obj_description(oid,'pg_namespace') IS DISTINCT FROM 'apollo-synthetic-workspace-15-v1') THEN
    RAISE EXCEPTION 'Refusing to alter an unrecognized existing schema';
  END IF;
  IF NOT EXISTS(SELECT 1 FROM public.emr_doctors WHERE login='doctor.krishnan@apollo.local' AND enabled) THEN
    RAISE EXCEPTION 'The existing enabled local demo clinician is required';
  END IF;
END $guard$;
CREATE SCHEMA IF NOT EXISTS apollo_synthetic;
COMMENT ON SCHEMA apollo_synthetic IS 'apollo-synthetic-workspace-15-v1';
CREATE TABLE IF NOT EXISTS apollo_synthetic.patients(
  uhid text PRIMARY KEY CHECK(uhid ~ '^SYN-UHID-[0-9]{3}$'),
  synthetic boolean NOT NULL CHECK(synthetic), profile text NOT NULL);
CREATE TABLE IF NOT EXISTS apollo_synthetic.encounters(
  opnumber text PRIMARY KEY, uhid text NOT NULL REFERENCES apollo_synthetic.patients(uhid),
  visit_date timestamptz NOT NULL, UNIQUE(opnumber,uhid));
CREATE TABLE IF NOT EXISTS apollo_synthetic.opnotes(
  opnotesid text PRIMARY KEY, opnumber text NOT NULL UNIQUE REFERENCES apollo_synthetic.encounters(opnumber),
  recommendations text NOT NULL, source_sha256 text NOT NULL);
CREATE TABLE IF NOT EXISTS apollo_synthetic.encounter_assignments(
  subject_id uuid NOT NULL REFERENCES public.emr_doctors(id),
  opnumber text NOT NULL REFERENCES apollo_synthetic.encounters(opnumber), PRIMARY KEY(subject_id,opnumber));
CREATE TEMP TABLE seed_patients(payload jsonb NOT NULL) ON COMMIT DROP;
INSERT INTO seed_patients VALUES (""" + sql_literal(payload) + r"""::jsonb);
INSERT INTO apollo_synthetic.patients(uhid,synthetic,profile)
SELECT p->>'uhid',true,p->>'profile' FROM seed_patients,jsonb_array_elements(payload) p
ON CONFLICT(uhid) DO NOTHING;
INSERT INTO apollo_synthetic.encounters(opnumber,uhid,visit_date)
SELECT n->>'opNumber',p->>'uhid',(n->>'visitDate')::timestamptz
FROM seed_patients,jsonb_array_elements(payload) p,jsonb_array_elements(p->'encounters') n
ON CONFLICT(opnumber) DO NOTHING;
INSERT INTO apollo_synthetic.opnotes(opnotesid,opnumber,recommendations,source_sha256)
SELECT n->>'opNoteId',n->>'opNumber',n->>'recommendations',n->>'sourceHash'
FROM seed_patients,jsonb_array_elements(payload) p,jsonb_array_elements(p->'encounters') n
ON CONFLICT(opnotesid) DO NOTHING;
INSERT INTO apollo_synthetic.encounter_assignments(subject_id,opnumber)
SELECT d.id,n->>'opNumber' FROM public.emr_doctors d,seed_patients,
jsonb_array_elements(payload) p,jsonb_array_elements(p->'encounters') n
WHERE d.login='doctor.krishnan@apollo.local' AND d.enabled
ON CONFLICT DO NOTHING;
CREATE OR REPLACE VIEW apollo_synthetic.apollo_clinical_access AS
SELECT a.subject_id,p.uhid,e.opnumber,n.opnotesid AS opnote_id,e.visit_date
FROM apollo_synthetic.patients p
JOIN apollo_synthetic.encounters e ON e.uhid=p.uhid
JOIN apollo_synthetic.opnotes n ON n.opnumber=e.opnumber
JOIN apollo_synthetic.encounter_assignments a ON a.opnumber=e.opnumber
WHERE p.synthetic;
DO $verify$
BEGIN
  IF (SELECT count(*) FROM apollo_synthetic.patients) <> 15
    OR (SELECT count(*) FROM apollo_synthetic.encounters) <> 53
    OR (SELECT count(*) FROM apollo_synthetic.opnotes) <> 53
    OR EXISTS(SELECT 1 FROM apollo_synthetic.patients p LEFT JOIN apollo_synthetic.encounters e USING(uhid)
      GROUP BY p.uhid HAVING count(e.opnumber) NOT IN (3,4))
    OR EXISTS(SELECT 1 FROM seed_patients,jsonb_array_elements(payload) p,jsonb_array_elements(p->'encounters') n
      LEFT JOIN apollo_synthetic.opnotes o ON o.opnotesid=n->>'opNoteId'
      WHERE o.opnotesid IS NULL OR o.recommendations<>n->>'recommendations' OR o.source_sha256<>n->>'sourceHash') THEN
    RAISE EXCEPTION 'Dataset validation failed; no existing notes will be overwritten';
  END IF;
END $verify$;
GRANT USAGE ON SCHEMA apollo_synthetic TO cx_admin,cx_runtime;
GRANT SELECT ON ALL TABLES IN SCHEMA apollo_synthetic TO cx_admin,cx_runtime;
COMMIT;
SELECT p.uhid,count(e.opnumber) AS op_encounters,p.profile
FROM apollo_synthetic.patients p JOIN apollo_synthetic.encounters e USING(uhid)
GROUP BY p.uhid,p.profile ORDER BY p.uhid;
"""


if __name__ == "__main__":
    dataset = generate()
    (ROOT / "seed.json").write_text(json.dumps(dataset, indent=2) + "\n", encoding="utf-8")
    (ROOT / "seed.sql").write_text(render_sql(dataset), encoding="utf-8")
    with (ROOT / "uhids.csv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["UHID", "OP encounters", "Clinical profile", "OP numbers"])
        for patient in dataset["patients"]:
            writer.writerow([patient["uhid"], len(patient["encounters"]), patient["profile"],
                             "; ".join(n["opNumber"] for n in patient["encounters"])])
    print("Generated 15 fictional UHIDs, 53 distinct encounters and 53 source recommendations.")
