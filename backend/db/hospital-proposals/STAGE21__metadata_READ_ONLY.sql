-- For an authorized DBA. Catalogs only. Supply signed findings separately.
BEGIN READ ONLY;
SELECT current_database(), a.attname, format_type(a.atttypid,a.atttypmod) AS column_type, a.attnotnull
FROM pg_attribute a WHERE a.attrelid=to_regclass('ehis.opemrnotes_nlp') AND a.attnum>0 AND NOT a.attisdropped;
SELECT indexdef FROM pg_indexes WHERE schemaname='ehis' AND tablename='opemrnotes_nlp';
SELECT tgname, pg_get_triggerdef(oid) FROM pg_trigger
WHERE tgrelid=to_regclass('ehis.opemrnotes_nlp') AND NOT tgisinternal;
SELECT p.oid::regprocedure, pg_get_function_arguments(p.oid), p.prokind, p.prosecdef, p.proacl,
       pg_get_functiondef(p.oid), encode(sha256(convert_to(pg_get_functiondef(p.oid),'UTF8')),'hex') AS definition_sha256
FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='ehis'
AND p.proname IN ('sp_get_opemrnotes_nlp','sp_update_opemrnotes_nlp_ai_extraction','sp_update_opemrnotes_nlp_ai_extraction_v2');
ROLLBACK;
