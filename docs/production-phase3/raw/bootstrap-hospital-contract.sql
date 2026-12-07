CREATE SCHEMA "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis";
CREATE ROLE "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_user" LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
CREATE ROLE "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_owner" NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
CREATE ROLE "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_guard" NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
CREATE ROLE "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_writer" NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;

CREATE TABLE "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis".opemrnotes_nlp(id int4 PRIMARY KEY,opnumber varchar NOT NULL,message jsonb,createddate timestamp NOT NULL,updateddate timestamp,ai_extraction_fields jsonb);
CREATE TABLE "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis".assignments(subject_id uuid,uhid text,opnumber text,opnote_id text,visit_date timestamptz);
CREATE VIEW "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis".apollo_clinical_access AS SELECT * FROM "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis".assignments;
INSERT INTO "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis".opemrnotes_nlp VALUES(1,'SYN-FRESH-1','{"notes":"Synthetic fixture only."}','2026-12-01','2026-12-01',NULL),(2,'SYN-FRESH-2','{"notes":"Synthetic neighbor only."}','2026-12-01','2026-12-01',NULL);
INSERT INTO "foundry_test_f471e823c1c349e9ac3aa2fc98c7f3d4_ehis".assignments VALUES('74000000-0000-4000-8000-000000000001','SYN-FRESH-UHID','SYN-FRESH-1','1','2026-12-01Z');
