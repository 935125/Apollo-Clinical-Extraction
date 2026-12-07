$ErrorActionPreference = 'Continue'
$phaseRoot = (Get-Content -LiteralPath (Join-Path $env:TEMP 'apollo-phase3-root.txt') -Raw).Trim()
$settings = Get-Content -LiteralPath (Join-Path $phaseRoot 'postgres-environment.json') -Raw | ConvertFrom-Json
$pgBin = Join-Path (Get-Location) 'backend/tools/pgsql/bin'
& (Join-Path $pgBin 'initdb.exe') -D $settings.dataDirectory -U $settings.role -A trust --encoding=UTF8 --locale=C *> (Join-Path $phaseRoot 'postgres-init.log')
if ($LASTEXITCODE -ne 0) { throw 'Owned synthetic initdb failed' }
& (Join-Path $pgBin 'pg_ctl.exe') -D $settings.dataDirectory -l (Join-Path $phaseRoot 'postgres/server.log') -o "-h 127.0.0.1 -p $($settings.port)" -w start *> (Join-Path $phaseRoot 'postgres-start.log')
if ($LASTEXITCODE -ne 0) { throw 'Owned synthetic postgres start failed' }
& (Join-Path $pgBin 'psql.exe') -h 127.0.0.1 -p $settings.port -U $settings.role -d postgres -At -v ON_ERROR_STOP=1 -c 'SHOW data_directory' > (Join-Path $phaseRoot 'actual-data-directory.txt')
$actualData = (Get-Content -LiteralPath (Join-Path $phaseRoot 'actual-data-directory.txt') -Raw).Trim()
if ([IO.Path]::GetFullPath($actualData) -ne [IO.Path]::GetFullPath($settings.dataDirectory)) { throw 'Unexpected database server; refusing mutation' }
& (Join-Path $pgBin 'psql.exe') -h 127.0.0.1 -p $settings.port -U $settings.role -d postgres -v ON_ERROR_STOP=1 -c 'CREATE DATABASE cx_audit_test_phase3' *> (Join-Path $phaseRoot 'postgres-create-database.log')
if ($LASTEXITCODE -ne 0) { throw 'Create owned database failed' }
$sql = "COMMENT ON DATABASE cx_audit_test_phase3 IS 'apollo-disposable-synthetic-test-only'; CREATE ROLE cx_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE; REVOKE CREATE ON SCHEMA public FROM PUBLIC; CREATE EXTENSION vector;"
& (Join-Path $pgBin 'psql.exe') -h 127.0.0.1 -p $settings.port -U $settings.role -d cx_audit_test_phase3 -v ON_ERROR_STOP=1 -c $sql *> (Join-Path $phaseRoot 'postgres-setup.log')
if ($LASTEXITCODE -ne 0) { throw 'Owned database setup failed' }
Write-Output "Owned PostgreSQL ready on loopback port $($settings.port)"
