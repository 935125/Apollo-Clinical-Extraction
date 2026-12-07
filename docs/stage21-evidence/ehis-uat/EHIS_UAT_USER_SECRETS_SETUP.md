# Stage 21.2 — EHIS UAT User Secrets Setup Guide

## Configuration Precedence & Environment Scope

- `backend/Apollo.Backend.csproj` already defines `<UserSecretsId>Apollo-AIExtraction-Local</UserSecretsId>`. **Do not overwrite or re-initialize it.**
- ASP.NET Core loads User Secrets **only when `DOTNET_ENVIRONMENT=Development` / `ASPNETCORE_ENVIRONMENT=Development`** (`LocalDevelopmentConfiguration.cs` loads optional `.env` defaults *below* User Secrets and process environment variables).
- Outside `Development` (e.g., Staging / Production), supply configuration through the approved institutional secret store / managed environment variables — never via tracked JSON files.
- **TLS Verification (`PostgresConnectionPolicy.cs`):**
  - Remote PostgreSQL connections **must** use `SSL Mode=VerifyFull`.
  - `Trust Server Certificate=true` is explicitly rejected.
  - Custom `Root Certificate=` paths in Npgsql connection strings are explicitly rejected; install the hospital/DBA root CA certificate into the **Windows OS Trusted Root Certification Authorities store** (`Cert:\LocalMachine\Root` or `Cert:\CurrentUser\Root`).
- **Never store credentials** in `appsettings.json`, `appsettings.Development.json`, Angular files, logs, or Git-tracked documentation.

---

## Step 1 — Initial Fail-Closed UAT Setup (Before DBA Approval)

Run the interactive PowerShell setup script (prompts securely for password, never prints secrets, leaves tracked files untouched, and keeps all approval flags `false`):

```powershell
Set-Location 'D:\AI Extraction'
.\backend\scripts\Set-ApolloEhisUatSecrets.ps1
```

Or set the verified keys manually (replace placeholders; **never** commit real values):

```powershell
# 1. Install DBA root CA into Windows OS Trusted Root store (elevated PowerShell)
Import-Certificate -FilePath "<PATH_TO_DBA_ROOT_CA_CER>" -CertStoreLocation Cert:\LocalMachine\Root

# 2. Store read-only UAT EHIS connection string and fail-closed settings in User Secrets
dotnet user-secrets set "ConnectionStrings:HospitalReadOnly" "Host=<EHIS_UAT_HOST>;Port=5432;Database=ehishyd;Username=<APPROVED_READ_ONLY_ROLE>;Password=<READ_ONLY_PASSWORD>;SSL Mode=VerifyFull;Include Error Detail=false;Log Parameters=false;Persist Security Info=false;Timeout=5;Command Timeout=10" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:SourceKind" "EhisProcedure" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:DisableCertificateVerificationInDevelopment" "false" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:Schema" "ehis" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:AccessView" "apollo_clinical_access" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ExpectedReadRole" "<APPROVED_READ_ONLY_ROLE>" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:MappingApproved" "false" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved" "false" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedure" "sp_list_opemrnotes_nlp" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedureApproved" "false" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedureSha256" "" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:CreatedDateTimezone" "" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:WriteBack:Enabled" "false" --project backend\Apollo.Backend.csproj
```

Verify the Development launch environment explicitly before running locally:

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
$env:ASPNETCORE_ENVIRONMENT = "Development"
```

---

## Step 2 — Post-DBA & Institutional Approval Activation (Run Separately ONLY After Sign-Off)

Do **not** execute these commands until ALL prerequisites in `EHIS_UAT_ACTIVATION_CHECKLIST.md` are signed off, `EHIS_UAT_DBA_DEPLOYMENT.sql` has been deployed by the DBA, and `EHIS_UAT_VERIFICATION.sql` has returned the verified `definition_sha256` and `createddate` type/timezone:

```powershell
# Replace <DBA_APPROVAL_REF>, <LIST_APPROVAL_REF>, <VERIFIED_64_HEX_SHA256>, and (only if createddate is timestamp without time zone) UTC or Asia/Kolkata
dotnet user-secrets set "ClinicalWorkspace:Ehis:MappingApproved" "true" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved" "true" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ApprovalReference" "<DBA_APPROVAL_REF>" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedure" "sp_list_opemrnotes_nlp" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedureApproved" "true" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedureApprovalReference" "<LIST_APPROVAL_REF>" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:ListProcedureSha256" "<VERIFIED_64_HEX_SHA256>" --project backend\Apollo.Backend.csproj
dotnet user-secrets set "ClinicalWorkspace:Ehis:CreatedDateTimezone" "<UTC_OR_Asia/Kolkata_IF_NAIVE_TIMESTAMP>" --project backend\Apollo.Backend.csproj

# Keep hospital write-back explicitly disabled until a separate exact-note V2 contract is approved:
dotnet user-secrets set "ClinicalWorkspace:WriteBack:Enabled" "false" --project backend\Apollo.Backend.csproj
```
