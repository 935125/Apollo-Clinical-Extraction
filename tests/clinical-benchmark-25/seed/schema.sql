-- ONLY for the dedicated loopback benchmark cluster (port 55425).
-- The C# runner verifies host, port, database and user before executing this file.
-- No hospital credentials, destructive cleanup or shared data are used.
CREATE SCHEMA IF NOT EXISTS wards;
CREATE TABLE IF NOT EXISTS wards.opnotes (
  opnumber text NOT NULL,
  opnotesid text PRIMARY KEY,
  createdby text NOT NULL,
  createddate timestamptz NOT NULL,
  updatedby text NOT NULL,
  updateddate timestamptz NOT NULL,
  locationid text NOT NULL,
  recommendations text NOT NULL,
  test_run_id text NOT NULL CHECK(test_run_id = 'apollo-adversarial-25-v1'),
  source_sha256 text NOT NULL CHECK(length(source_sha256)=64)
);
CREATE TABLE IF NOT EXISTS wards.benchmark_extraction_map (
  test_run_id text NOT NULL,
  phase text NOT NULL CHECK(phase IN ('baseline','after','final')),
  case_id text NOT NULL REFERENCES wards.opnotes(opnotesid),
  note_id uuid NOT NULL REFERENCES emr_notes(id),
  note_version integer NOT NULL,
  event_id uuid NOT NULL REFERENCES emr_outbox_events(event_id),
  PRIMARY KEY(test_run_id,phase,case_id),
  FOREIGN KEY(note_id,note_version) REFERENCES emr_note_versions(note_id,version)
);
