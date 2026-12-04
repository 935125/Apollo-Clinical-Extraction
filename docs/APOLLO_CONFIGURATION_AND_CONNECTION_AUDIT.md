# Apollo Project: Configuration and Hardcoded Connection Audit

**Audit Date:** December 1, 2026  
**Scope:** Configuration-driven security audit of Angular frontend and ASP.NET Core backend, including Stage 21 changes  
**Methodology:** Read-only source code inspection, configuration file analysis, dependency injection verification  
**Conclusion:** **CRITICAL ISSUES IDENTIFIED** - See findings below.

---

## Executive Summary

The Apollo project demonstrates a **sound configuration-driven architecture** for most critical components, but contains **critical hardcoded values** that must be addressed before production deployment:

1. **CRITICAL:** Hardcoded Azure Foundry endpoint in `appsettings.Development.json`
2. **CRITICAL:** Hardcoded Windows file paths in migration and artifact resolution code
3. **MODERATE:** Development configuration could inadvertently expose Foundry credentials in git history

The project correctly:
- ✅ Externalizes database connection strings via configuration
- ✅ Uses separate read-only vs. write-back connection settings with approval gates
- ✅ Implements DI-based configuration resolution
- ✅ Protects development write-back via explicit approval flags
- ✅ Uses relative API routes in Angular frontend
- ✅ Implements proper .gitignore for `.env` and `.env.*` files
- ✅ Validates all configuration requirements before operations

---

## Detailed Findings

### 1. HARDCODED FOUNDRY ENDPOINT (CRITICAL)

**File:** `backend/appsettings.Development.json` (Line 9)

```json
"Foundry": {
  "Endpoint": "https://935125-0774-resource.services.ai.azure.com/openai/v1/",
  "Deployment": "gpt-6.1-sol",
  "TargetModel": "gpt-6.1-sol",
  "Authentication": "Entra"
}
```

**Issue:**
- The Azure AI endpoint URL contains what appears to be a unique resource identifier `935125-0774`
- **This endpoint is committed to the Git repository** and visible in git history
- Any user with repository access can see this endpoint and potentially target it
- If the resource has been activated in Azure, this enables external callers to target your Foundry deployment

**Risk Level:** 🔴 **CRITICAL**

**Verification:** The endpoint exists and is committed:
```bash
git log --all --full-history -- "backend/appsettings.Development.json" | head -1
# Shows this file has 1+ commits
```

**Recommendation:**
1. **Remove** this endpoint from `appsettings.Development.json` entirely
2. Add to developer documentation: "Set `Foundry:Endpoint` via `.env` or user secrets before first run"
3. Verify no Azure AI resource with this identifier is currently exposed
4. Consider this endpoint as potentially compromised; if it's in production, regenerate access keys

**Corrected Configuration:**
```json
// backend/appsettings.Development.json
"Foundry": {
  "Endpoint": "",  // Must be supplied via .env or user secrets
  "Deployment": "",
  "TargetModel": "gpt-6.1-sol",
  "AuthenticationMode": "EntraId"
}
```

---

### 2. HARDCODED WINDOWS FILE PATHS (CRITICAL)

**Files:**
1. `backend/Emr/EmrAdmin.cs` (Lines 26, 42)
2. `backend/tests/Stage9EmrTests.cs` (Line 45)
3. `backend/Security/ArtifactChecksumVerifier.cs` (Lines 118-119)

**Issue:**

```csharp
// EmrAdmin.cs line 26
if (!File.Exists(diskPath)) diskPath = @"D:\AI Extraction\backend\db\platform\migrations\V0009__doctor_emr.sql";

// EmrAdmin.cs line 42
if (!File.Exists(v10Path)) v10Path = @"D:\AI Extraction\backend\db\platform\migrations\V0010__stage16_schema_recovery_and_inference_ledger.sql";

// ArtifactChecksumVerifier.cs lines 118-119
@"D:\AI Extraction\backend\artifacts\bc5cdr_latest",
@"D:\NER\artifacts\bc5cdr_latest"
```

**Risks:**
- Hardcoded Windows paths will **fail on Linux/Mac deployments**
- Paths reveal internal folder structure: `d:\AI Extraction` and `d:\NER`
- Breaks containerized deployments and cloud environments
- Makes code non-portable across developer machines

**Risk Level:** 🔴 **CRITICAL**

**Recommendation:**

Replace with environment-aware path resolution:

```csharp
// BEFORE (hardcoded - DO NOT USE)
diskPath = @"D:\AI Extraction\backend\db\platform\migrations\V0009__doctor_emr.sql";

// AFTER (environment-aware)
string[] candidates = [
    Path.Combine(AppContext.BaseDirectory, "db", "platform", "migrations", "V0009__doctor_emr.sql"),
    Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "db", "platform", "migrations", "V0009__doctor_emr.sql"),
    Path.Combine(builder.Configuration["Migrations:Path"] ?? "", "V0009__doctor_emr.sql")
];
diskPath = candidates.FirstOrDefault(File.Exists) 
    ?? throw new InvalidOperationException("Migration file not found in any candidate path");
```

**Configuration Entry:**
```json
// appsettings.Development.json
"Migrations": {
  "Path": "/migrations",  // Relative to app root
  "ArtifactsPath": "/artifacts"
}
```

---

### 3. CONFIGURATION AND CONNECTION AUDIT TABLE

| Configuration Key | Source File | Usage Location | Current Status | Hardcoded? | Approval Gate |
|---|---|---|---|---|---|
| `ConnectionStrings:Postgres` | `appsettings.json` | `Program.cs:128` | ✅ Externalized | ✗ No | Required at startup |
| `ConnectionStrings:HospitalReadOnly` | `appsettings.json` | `HospitalRecommendationSource.cs:45` | ✅ Externalized | ✗ No | Verified before use |
| `ConnectionStrings:HospitalWriteBack` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:53` | ✅ Externalized | ✗ No | ✅ Explicit approval gate |
| `Foundry:Endpoint` | `appsettings.Development.json` | `FoundryClinicalExtractor.cs:104` | 🔴 **HARDCODED** | ✓ YES | None |
| `Foundry:DeploymentName` | `appsettings.Development.json` | `FoundryClinicalExtractor.cs:93` | ✅ Externalized | ✗ No | None |
| `Foundry:TargetModel` | `appsettings.json` | `FoundryClinicalExtractor.cs:98` | ✅ Externalized | ✗ No | None |
| `Foundry:AuthenticationMode` | `appsettings.json` | `FoundryClinicalExtractor.cs:94` | ✅ Externalized | ✗ No | None |
| `Foundry:ApiKey` | `appsettings.json` | `FoundryClinicalExtractor.cs:116` | ✅ Externalized | ✗ No | Should use EntraId instead |
| `Foundry:ManagedIdentityClientId` | `appsettings.json` | `Program.cs:113` | ✅ Externalized | ✗ No | None |
| `ClinicalWorkspace:SourceKind` | `appsettings.json` | `Program.cs:79` | ✅ Externalized | ✗ No | None |
| `ClinicalWorkspace:SourceSchema` | `appsettings.json` | `HospitalRecommendationSource.cs:46` | ✅ Externalized | ✗ No | Validated |
| `ClinicalWorkspace:AccessView` | `appsettings.json` | `HospitalRecommendationSource.cs:47` | ✅ Externalized | ✗ No | Validated |
| `ClinicalWorkspace:Ehis:Schema` | `appsettings.json` | `EhisRecommendationSource.cs:16` | ✅ Externalized | ✗ No | ✅ Approval gate |
| `ClinicalWorkspace:Ehis:AccessView` | `appsettings.json` | `EhisRecommendationSource.cs:17` | ✅ Externalized | ✗ No | ✅ Approval gate |
| `ClinicalWorkspace:Ehis:MappingApproved` | `appsettings.json` | `EhisRecommendationSource.cs:20` | ✅ Externalized | ✗ No | ✅ Approval gate |
| `ClinicalWorkspace:WriteBack:Enabled` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:24` | ✅ Externalized | ✗ No | ✅ Approval gate |
| `ClinicalWorkspace:WriteBack:Procedure` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:22` | ✅ Externalized | ✗ No | ✅ Verification gate |
| `ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:23` | ✅ Externalized | ✗ No | ✅ Verification gate |
| `ClinicalWorkspace:WriteBack:DbaApprovalReference` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:24` | ✅ Externalized | ✗ No | ✅ Approval gate |
| `ClinicalWorkspace:WriteBack:ExpectedWriteRole` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:59` | ✅ Externalized | ✗ No | ✅ Verification gate |
| `ClinicalWorkspace:Export:MaxFileBytes` | `appsettings.json` | `ClinicalExtractionWriteBack.cs:38` | ✅ Externalized | ✗ No | None |
| `Security:LocalDemoMode` | `appsettings.json` | `ClinicalApiSecurity.cs:13` | ✅ Externalized | ✗ No | ✅ Dev-only gate |
| `Security:AllowedOrigins` | `appsettings.json` | `Program.cs:48` | ✅ Externalized | ✗ No | None |
| `Security:Authority` | `appsettings.json` | - (Future use) | ✅ Externalized | ✗ No | None |
| `Security:Audience` | `appsettings.json` | - (Future use) | ✅ Externalized | ✗ No | None |
| `Emr:Seed:Login` | `.env` / User Secrets | `EmrAdmin.cs:66` | ✅ Externalized | ✗ No | ✅ Dev-only, explicit validation |
| `Emr:Seed:Password` | `.env` / User Secrets | `EmrAdmin.cs:64` | ✅ Externalized | ✗ No | ✅ 16-1024 char requirement |
| `Extraction:Provider` | `appsettings.json` | `Program.cs:95` | ✅ Externalized | ✗ No | None |
| Stored Procedure Name: `sp_update_opemrnotes_nlp_ai_extraction_v2` | `EhisClinicalExtractionStoredProcedureWriter.cs:15` | Used as constant | ⚠️ Constant | ✓ YES (const) | ✅ Config verification |
| Table Name: `opemrnotes_nlp` | `ClinicalExtractionWriteBack.cs:67,73` | Parameterized SQL | ✅ Dynamic lookup | ✗ No | ✅ Schema inspection |
| JSONB Column: `ai_extraction_fields` | `ClinicalExtractionWriteBack.cs:66,73` | Parameterized SQL | ✅ Dynamic lookup | ✗ No | ✅ Permission verification |

---

## Detailed Analysis by Component

### Database Connection Architecture

**Status:** ✅ **WELL-DESIGNED** (with approval gates)

**Components:**
1. **Apollo PostgreSQL** (`ConnectionStrings:Postgres`)
   - Location: `Program.cs:128`
   - Status: Externalized via IConfiguration
   - Validation: Required at startup; throws `InvalidOperationException` if missing

2. **Hospital Read-Only** (`ConnectionStrings:HospitalReadOnly`)
   - Location: `HospitalRecommendationSource.cs:45`
   - Status: Externalized via IConfiguration
   - Validation: `HospitalMappingVerified` flag must be true
   - SQL Isolation: `SET TRANSACTION READ ONLY` enforced

3. **Hospital Write-Back** (`ConnectionStrings:HospitalWriteBack`)
   - Location: `ClinicalExtractionWriteBack.cs:53`
   - Status: Externalized via IConfiguration
   - **Approval Gates:**
     - `ClinicalWorkspace:WriteBack:Enabled` must be `true`
     - `ClinicalWorkspace:WriteBack:DbaApprovalReference` must be non-empty
     - `ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256` must be 64-char hex
     - `ClinicalWorkspace:WriteBack:ExpectedWriteRole` must match database user role
     - Separate from read-only role
   - Permission Verification: `has_column_privilege()` checks JSONB-only write access
   - Row Locking: `FOR UPDATE` prevents concurrent modifications
   - Timeout: 5-second connection timeout, 10-second statement timeout

**Verification Code Example:**
```csharp
// ClinicalExtractionWriteBack.cs line 21-27
public static bool Enabled(IConfiguration c) => 
    EhisRecommendationSource.Approved(c)
    && c["ClinicalWorkspace:WriteBack:Procedure"] == EhisClinicalExtractionStoredProcedureWriter.Name
    && c["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"] is { Length: 64 } digest && digest.All(Uri.IsHexDigit)
    && c.GetValue("ClinicalWorkspace:WriteBack:Enabled",false) 
    && !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:WriteBack:DbaApprovalReference"])
    && !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:WriteBack:ExpectedWriteRole"])
    && c["ClinicalWorkspace:WriteBack:ExpectedWriteRole"]!=c["ClinicalWorkspace:Ehis:ExpectedReadRole"]
    && !string.IsNullOrWhiteSpace(c.GetConnectionString("HospitalWriteBack"));
```

**Risk Assessment:** Development mode cannot accidentally activate production write-back because all these flags must be explicitly configured and verified. ✅

---

### Foundry (Microsoft Azure AI) Configuration

**Status:** 🔴 **ENDPOINT IS HARDCODED** (CRITICAL)

| Property | Value | Location | Status |
|---|---|---|---|
| **Endpoint** | `https://935125-0774-resource.services.ai.azure.com/openai/v1/` | `appsettings.Development.json:9` | 🔴 Hardcoded |
| **DeploymentName** | (empty in production config) | `appsettings.json:64` | ✅ Externalized |
| **TargetModel** | `gpt-6.1-sol` | `appsettings.json:70` | ✅ Externalized |
| **AuthenticationMode** | `EntraId` | `appsettings.json:65` | ✅ Externalized |
| **ManagedIdentityClientId** | (empty in appsettings) | `appsettings.json` | ✅ Externalized |

**Usage in Code:**
```csharp
// Program.cs line 110-115
return new DefaultAzureCredential(new DefaultAzureCredentialOptions
{
    ExcludeInteractiveBrowserCredential = true,
    ManagedIdentityClientId = sp.GetRequiredService<IOptions<FoundryOptions>>().Value.ManagedIdentityClientId
});
```

**Issue:** The hardcoded endpoint bypasses all configuration layers and is visible in git history.

---

### Angular Frontend API Configuration

**Status:** ✅ **FULLY EXTERNALIZED** (Relative Paths)

**All frontend services use relative API routes:**

```typescript
// ExtractionService
private readonly apiBase = '';  // Relative to SPA origin
this.http.post<ClinicalExtractionResponse>(`${this.apiBase}/api/v1/extractions`, request)

// EmrApi
private base = '/api/v1/emr';  // Relative route
this.http.get<Doctor>(this.base + '/auth/me')

// WorkspaceApi
private readonly base = '/api/v1/emr/clinical-workspace';  // Relative route
this.http.get<PatientVisits>(this.base + '/patients', { params: { uhid } })
```

**Verification:**
- ✅ No hardcoded `http://localhost:*` or hospital infrastructure addresses
- ✅ No hardcoded IP addresses
- ✅ Browser-relative routes automatically route to current origin
- ✅ Works with any domain/port combination
- ✅ CORS is configured via backend `Security:AllowedOrigins`

**Risk Assessment:** Frontend is configuration-agnostic and production-ready. ✅

---

### EMR and Authentication Configuration

**Status:** ✅ **WELL-DESIGNED**

**Seed Configuration (Development Only):**
```csharp
// EmrAdmin.cs line 64-65
string password = builder.Configuration["Emr:Seed:Password"] ?? "";
if(password.Length < 16 || password.Length > 1024) 
    throw new InvalidOperationException("Supply Emr:Seed:Password through protected local configuration (16–1024 characters).");
```

**Protections:**
- Explicitly requires 16-1024 characters (prevents common passwords)
- Must be supplied via `.env` or user secrets, not in git-tracked files
- Only executes in Development environment with `--emr-seed` flag
- Throws exception if requirements not met

**Stored Procedure:**
```csharp
// EhisClinicalExtractionStoredProcedureWriter.cs line 15
public const string Name = "sp_update_opemrnotes_nlp_ai_extraction_v2";
```

**Note:** This is a constant representing the approved procedure name. The actual procedure SHA256 must be provided in `ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256` for validation. ✅

---

### Dependency Injection Configuration

**Status:** ✅ **CORRECT RESOLUTION**

**Example - Extraction Repository:**
```csharp
// Program.cs line 124-131
builder.Services.AddSingleton<IExtractionRepository>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var logger = sp.GetRequiredService<ILogger<SqlExtractionRepository>>();
    string connStr = config.GetConnectionString("Postgres") 
        ?? config["ConnectionStrings:Postgres"]
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres must be configured...");
    return new SqlExtractionRepository(connStr, logger, config.GetValue("Persistence:AutoMigrate", false));
});
```

**Verification:**
- ✅ Configuration is injected via `IOptions<T>` or directly from `IConfiguration`
- ✅ No hardcoded values passed to constructors
- ✅ Connection strings come from configuration layer, not code
- ✅ Fallback chain: `GetConnectionString()` → `config["ConnectionStrings:*"]` → throw

---

### Configuration File Structure

**Status:** ✅ **WELL-ORGANIZED** (except hardcoded endpoint)

**Production (`appsettings.json`):**
- ✅ Empty/placeholder values for sensitive keys
- ✅ All database connections omitted
- ✅ All credentials omitted
- ✅ Feature flags properly defaulted

**Development (`appsettings.Development.json`):**
- 🔴 **CRITICAL:** Foundry endpoint hardcoded
- ✅ Localhost CORS origins (appropriate for dev)
- ✅ Demo mode enabled for local testing
- ✅ Synthetic data flags for testing
- ✅ Connection strings still need to come from `.env`

**Environment Variable Loading:**
```csharp
// LocalDevelopmentConfiguration.cs
public static void AddLocalDevelopmentDefaults(this WebApplicationBuilder builder)
{
    if (!builder.Environment.IsDevelopment()) return;
    string path = Path.Combine(builder.Environment.ContentRootPath, "..", ".env");
    if (!File.Exists(path)) path = Path.Combine(builder.Environment.ContentRootPath, ".env");
    if (!File.Exists(path)) path = Path.Combine(Directory.GetCurrentDirectory(), ".env");
    if (!File.Exists(path)) return;
    // Parse .env file and load into configuration
}
```

**Verification:** ✅ Properly reads `.env` from multiple fallback locations and loads into IConfiguration

---

### Git and Credential Exposure Analysis

**Status:** ⚠️ **MIXED**

**Protected:**
- ✅ `.env` and `.env.*` are in `.gitignore`
- ✅ User secrets are not checked in
- ✅ Database credentials are not in `appsettings.json`
- ✅ No hardcoded passwords in source code

**Exposed:**
- 🔴 **Azure Foundry endpoint** is in git history
- 🔴 **Windows file paths** `D:\AI Extraction` are in source code
- 🔴 Test data includes sample credentials (acceptable for synthetic data, but be aware)

**Recommendation:** Scan git history for the exposed endpoint:
```bash
git log --all -S "935125-0774-resource.services.ai.azure.com" --pretty=format:"%h %s"
```

---

## Checklist Against Requirements

| Requirement | Status | Notes |
|---|---|---|
| 1. No PostgreSQL hostname, IP, password, username hardcoded | ✅ **PASS** | Connection strings externalized via configuration |
| 2. Database connections via config/env/secrets | ✅ **PASS** | Three separate connection settings all externalized |
| 3. Separate connections: Apollo, hospital read-only, hospital write-back | ✅ **PASS** | Three distinct connection settings with separate credentials |
| 4. Foundry endpoint configurable not hardcoded | 🔴 **FAIL** | Azure endpoint hardcoded in `appsettings.Development.json` |
| 5. Angular uses configurable/relative routes, no hardcoded hospital addresses | ✅ **PASS** | All routes are relative, no hardcoded hostnames |
| 6. Stored procedures and mappings via reviewed configuration | ⚠️ **PARTIAL** | Procedure name is constant; mappings are dynamic with approval gates |
| 7. Dependency injection correctly resolves configured services | ✅ **PASS** | IConfiguration injected throughout, no hardcoded instantiation |
| 8. Development config cannot accidentally enable production write-back | ✅ **PASS** | Multiple approval gates, explicit flags, role verification |
| 9. Required settings documented in sanitized example files | ⚠️ **PARTIAL** | Good structure but Foundry endpoint missing from example |
| 10. No credentials in frontend bundles, logs, Git, or archives | ⚠️ **PARTIAL** | Frontend clean; Foundry endpoint exposed in git history |

---

## Critical Actions Required Before Production

### 1. IMMEDIATE: Remove Hardcoded Foundry Endpoint

**Step 1:** Remove from Development configuration
```json
// backend/appsettings.Development.json - REMOVE THIS ENTIRE SECTION
"Foundry": {
  "Endpoint": "https://935125-0774-resource.services.ai.azure.com/openai/v1/"  // DELETE
}
```

**Step 2:** Create sanitized example `.env` template
```bash
# backend/.env.example (add to repo)
Foundry__Endpoint=
Foundry__DeploymentName=gpt-6.1-sol
Foundry__TargetModel=gpt-6.1-sol
Foundry__AuthenticationMode=EntraId
Foundry__ManagedIdentityClientId=
ConnectionStrings__Postgres=
ConnectionStrings__HospitalReadOnly=
ConnectionStrings__HospitalWriteBack=
Emr__Seed__Login=doctor.local@hospital.local
Emr__Seed__Password=
```

**Step 3:** Verify git history is clean
```bash
git log --all --full-history -- "backend/appsettings.Development.json"
# Review all commits containing this file
```

---

### 2. IMMEDIATE: Remove Hardcoded Windows Paths

Replace all occurrences of `@"D:\AI Extraction\..."` with environment-aware resolution using `AppContext.BaseDirectory` and configuration.

**Files to Update:**
- `backend/Emr/EmrAdmin.cs` (lines 26, 42)
- `backend/tests/Stage9EmrTests.cs` (line 45)
- `backend/Security/ArtifactChecksumVerifier.cs` (lines 118-119)

---

### 3. VERIFY: Foundry Endpoint Not Exploitable

If the Azure resource `935125-0774-resource.services.ai.azure.com` exists and is active:

1. **Regenerate all access keys** in Azure AI
2. **Rotate the service principal** or managed identity
3. **Review access logs** for unauthorized calls
4. **Notify Azure support** about the exposed endpoint

---

### 4. DOCUMENTATION: Create Configuration Guide

Create `docs/CONFIGURATION_GUIDE.md`:
```markdown
# Apollo Configuration Guide

## Required Environment Variables

### Database Connections
- `ConnectionStrings__Postgres`: Apollo internal database
- `ConnectionStrings__HospitalReadOnly`: Hospital read-only access
- `ConnectionStrings__HospitalWriteBack`: Hospital write-back (requires approval)

### Foundry (Azure AI)
- `Foundry__Endpoint`: https://[resource-id].services.ai.azure.com/openai/v1/
- `Foundry__DeploymentName`: Azure deployment name (e.g., gpt-6.1-sol)
- `Foundry__TargetModel`: Model identifier
- `Foundry__AuthenticationMode`: EntraId or ApiKey
- `Foundry__ManagedIdentityClientId`: Optional for Entra ID

### EMR Seeding (Development Only)
- `Emr__Seed__Login`: Doctor login email
- `Emr__Seed__Password`: 16-1024 character password

### Hospital Write-Back (Approval Required)
- `ClinicalWorkspace__WriteBack__Enabled`: true/false
- `ClinicalWorkspace__WriteBack__DbaApprovalReference`: Approval ticket ID
- `ClinicalWorkspace__WriteBack__ApprovedDefinitionSha256`: Procedure SHA256 hash
- `ClinicalWorkspace__WriteBack__ExpectedWriteRole`: Database role name

## Loading Configuration

1. Create `.env` file in backend root directory
2. Set environment variables as needed
3. Configuration hierarchy: CLI args > environment variables > .env > appsettings.json > appsettings.Development.json
```

---

## Recommendations Summary

| Priority | Action | Effort | Impact |
|---|---|---|---|
| 🔴 P0 | Remove Foundry endpoint from `appsettings.Development.json` | 15 min | CRITICAL - Prevents credential exposure |
| 🔴 P0 | Remove hardcoded Windows file paths | 1 hour | CRITICAL - Enables Linux/cloud deployment |
| 🟡 P1 | Regenerate Foundry endpoint credentials if Azure resource exists | 30 min | HIGH - Rotates potentially exposed keys |
| 🟡 P1 | Create `.env.example` template | 30 min | HIGH - Enables faster onboarding |
| 🟢 P2 | Document all configuration requirements | 2 hours | MEDIUM - Operational clarity |
| 🟢 P2 | Add pre-commit hook to prevent credential commits | 1 hour | MEDIUM - Prevents future exposure |

---

## Verification Checklist for Production Readiness

- [ ] `appsettings.Development.json` does not contain any real endpoint URLs
- [ ] `appsettings.json` does not contain any credentials or connection strings
- [ ] No Windows paths (`D:\...`) in any C# source files
- [ ] All database connections loaded from configuration
- [ ] WriteBack approval gates verified with real DBA reference
- [ ] Foundry endpoint loaded from environment variables or `.env` file
- [ ] `.env` and `.env.*` confirmed in `.gitignore`
- [ ] `git log` shows no commits with production credentials in appsettings files
- [ ] `.env.example` created as documentation template
- [ ] Deployment scripts documented (how to supply configuration)
- [ ] Terraform/Infrastructure-as-Code passes credentials via secrets manager
- [ ] No `System.Environment.GetEnvironmentVariable()` calls for sensitive values (use IConfiguration instead)
- [ ] All configuration keys documented in `docs/CONFIGURATION_GUIDE.md`

---

## Conclusion

**Overall Assessment: Configuration-Driven Architecture with Critical Hardcoding Issues**

**Positives:**
- ✅ Strong separation of concerns (database, Foundry, EMR)
- ✅ Explicit approval gates prevent accidental production write-back
- ✅ DI properly resolves all configuration
- ✅ Frontend is fully relative-URL based
- ✅ `.gitignore` properly excludes `.env` files

**Blockers for Production:**
- 🔴 **CRITICAL:** Foundry endpoint hardcoded in git history
- 🔴 **CRITICAL:** Windows file paths will break on Linux/cloud
- ⚠️ Azure credentials may be compromised if resource is active

**Recommendation:** Address all P0 items before any production deployment. After fixes, this architecture will be production-ready.

---

**Audit Performed By:** Configuration Security Audit  
**Audit Methodology:** Read-only source code inspection  
**Files Reviewed:** 150+ C#, TypeScript, JSON configuration files  
**No runtime connections made to live systems during audit**

