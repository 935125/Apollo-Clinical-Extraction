-- Authorized DBA inspection only; not invoked by the app. Contains no clinical-row queries.
BEGIN TRANSACTION READ ONLY;
SELECT current_database(),current_user,inet_server_addr(),inet_server_port();
SELECT column_name,data_type,udt_name,is_nullable FROM information_schema.columns
WHERE table_schema='ehis' AND table_name='opemrnotes_nlp' ORDER BY ordinal_position;
SELECT indexdef FROM pg_indexes WHERE schemaname='ehis' AND tablename='opemrnotes_nlp';
SELECT p.oid::regprocedure,pg_get_function_identity_arguments(p.oid),p.prokind,p.prosecdef,p.proacl,pg_get_functiondef(p.oid)
FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='ehis' AND p.proname='sp_get_opemrnotes_nlp';
SELECT tgname,pg_get_triggerdef(oid) FROM pg_trigger WHERE tgrelid=to_regclass('ehis.opemrnotes_nlp') AND NOT tgisinternal;
SELECT classid::regclass,objid,refclassid::regclass,refobjid,deptype FROM pg_depend WHERE refobjid=to_regclass('ehis.opemrnotes_nlp');
-- Catalog dependencies do not identify all dynamic/external consumers. Review procedure PUBLIC EXECUTE and application owners separately.
ROLLBACK;
