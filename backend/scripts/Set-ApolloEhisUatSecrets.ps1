<#
.SYNOPSIS
    Configures local Development User Secrets for UAT EHIS (ehishyd) read-only
    connection in fail-closed mode without printing secrets or modifying tracked files.

.DESCRIPTION
    - Verifies the existing <UserSecretsId> in backend/Apollo.Backend.csproj without
      initializing or overwriting it.
    - Prompts for UAT EHIS host, port (default 5432), database (default ehishyd),
      approved read-only role/username, password (SecureString), and optional DBA
      TLS root certificate verification check.
    - Enforces SSL Mode=VerifyFull (never sets Trust Server Certificate=true and
      never embeds Root Certificate= because PostgresConnectionPolicy requires
      standard OS trust-store verification).
    - Keeps all EHIS mapping, list-procedure, and write-back approval flags FALSE
      until DBA deployment and institutional approvals are independently verified.
    - Never prints the password, complete connection string, or existing User Secrets.
    - Never modifies appsettings.json or appsettings.Development.json.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$backendDir = Split-Path -Parent $scriptDir
$csprojPath = Join-Path $backendDir 'Apollo.Backend.csproj'

if (-not (Test-Path -LiteralPath $csprojPath)) {
    throw "Backend project file not found: $csprojPath"
}

$csprojContent = Get-Content -LiteralPath $csprojPath -Raw
$uidMatch = [regex]::Match($csprojContent, '<UserSecretsId>([^<]+)</UserSecretsId>')
if (-not $uidMatch.Success -or [string]::IsNullOrWhiteSpace($uidMatch.Groups[1].Value)) {
    throw 'Existing <UserSecretsId> was not found in backend/Apollo.Backend.csproj. Refusing to initialize a new ID.'
}
$userSecretsId = $uidMatch.Groups[1].Value.Trim()

Write-Host ''
Write-Host '=== Apollo Clinical Extraction — EHIS UAT User Secrets Setup (Fail-Closed) ===' -ForegroundColor Cyan
Write-Host "Project       : $csprojPath"
Write-Host "UserSecretsId : $userSecretsId (existing, preserved)"
Write-Host 'Note          : User Secrets are loaded ONLY when DOTNET_ENVIRONMENT / ASPNETCORE_ENVIRONMENT = Development.' -ForegroundColor Yellow
Write-Host ''

$ehisHost = (Read-Host 'Enter UAT EHIS PostgreSQL hostname (e.g., uat-ehis.hospital.local)').Trim()
if ([string]::IsNullOrWhiteSpace($ehisHost) -or $ehisHost -match '[;\r\n]') {
    throw 'A valid UAT EHIS hostname without semicolons or newlines is required.'
}

$portInput = (Read-Host 'Enter UAT EHIS PostgreSQL port [5432]').Trim()
$ehisPort = if ([string]::IsNullOrWhiteSpace($portInput)) { 5432 } else {
    $parsed = 0
    if (-not [int]::TryParse($portInput, [ref]$parsed) -or $parsed -lt 1 -or $parsed -gt 65535) {
        throw 'Port must be an integer between 1 and 65535.'
    }
    $parsed
}

$dbInput = (Read-Host 'Enter UAT EHIS database name [ehishyd]').Trim()
$ehisDatabase = if ([string]::IsNullOrWhiteSpace($dbInput)) { 'ehishyd' } else { $dbInput }
if ($ehisDatabase -match '[;\r\n]') {
    throw 'Invalid database name.'
}

$ehisUser = (Read-Host 'Enter DBA-approved read-only PostgreSQL username').Trim()
if ([string]::IsNullOrWhiteSpace($ehisUser) -or $ehisUser -match '[;\r\n]') {
    throw 'A valid approved read-only username is required.'
}

$securePassword = Read-Host 'Enter password for the read-only PostgreSQL account (input hidden)' -AsSecureString
$bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $plainPassword = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
}
finally {
    [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}
if ([string]::IsNullOrEmpty($plainPassword)) {
    throw 'Password cannot be empty.'
}

Write-Host ''
Write-Host 'TLS Verification Notice (PostgresConnectionPolicy):' -ForegroundColor Yellow
Write-Host '  - Remote PostgreSQL connections require SSL Mode=VerifyFull.'
Write-Host '  - Trust Server Certificate=true is explicitly rejected.'
Write-Host '  - Custom Root Certificate= paths in the connection string are rejected; install the DBA root CA into the Windows OS Trusted Root store.'
$caPath = (Read-Host 'Optional: path to DBA-provided TLS root CA certificate (.cer/.crt/.pem) to verify file presence [Enter to skip]').Trim()
if (-not [string]::IsNullOrWhiteSpace($caPath)) {
    if (-not (Test-Path -LiteralPath $caPath -PathType Leaf)) {
        throw "Specified root CA certificate file does not exist: $caPath"
    }
    Write-Host "Root CA file confirmed on disk: $caPath" -ForegroundColor Green
    Write-Host 'Install it into the OS trust store (Administrator PowerShell) if not already trusted:' -ForegroundColor Gray
    Write-Host "  Import-Certificate -FilePath `"$caPath`" -CertStoreLocation Cert:\LocalMachine\Root" -ForegroundColor Gray
}

function Escape-NpgsqlValue([string]$value) {
    if ($value -match "[;='""\s]") {
        return "'" + $value.Replace("'", "''") + "'"
    }
    return $value
}

# Build properly escaped Npgsql connection string with strict VerifyFull TLS and safe timeouts.
$connectionString = (
    "Host=$(Escape-NpgsqlValue $ehisHost);" +
    "Port=$ehisPort;" +
    "Database=$(Escape-NpgsqlValue $ehisDatabase);" +
    "Username=$(Escape-NpgsqlValue $ehisUser);" +
    "Password=$(Escape-NpgsqlValue $plainPassword);" +
    "SSL Mode=VerifyFull;" +
    "Include Error Detail=false;" +
    "Log Parameters=false;" +
    "Persist Security Info=false;" +
    "Timeout=5;" +
    "Command Timeout=10"
)
# Scrub plaintext password variable immediately after constructing connection string.
$plainPassword = $null

function Set-UserSecret([string]$key, [string]$value) {
    & dotnet user-secrets set $key $value --project $csprojPath | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to store User Secret for key: $key"
    }
}

try {
    Set-UserSecret 'ConnectionStrings:HospitalReadOnly' $connectionString
    $connectionString = $null

    # Verified repository configuration keys (fail-closed defaults preserved until DBA/institutional sign-off).
    Set-UserSecret 'ClinicalWorkspace:SourceKind' 'EhisProcedure'
    Set-UserSecret 'ClinicalWorkspace:DisableCertificateVerificationInDevelopment' 'false'
    Set-UserSecret 'ClinicalWorkspace:Ehis:Schema' 'ehis'
    Set-UserSecret 'ClinicalWorkspace:Ehis:AccessView' 'apollo_clinical_access'
    Set-UserSecret 'ClinicalWorkspace:Ehis:ExpectedReadRole' $ehisUser
    Set-UserSecret 'ClinicalWorkspace:Ehis:MappingApproved' 'false'
    Set-UserSecret 'ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved' 'false'
    Set-UserSecret 'ClinicalWorkspace:Ehis:ApprovalReference' ''
    Set-UserSecret 'ClinicalWorkspace:Ehis:ListProcedure' 'sp_list_opemrnotes_nlp'
    Set-UserSecret 'ClinicalWorkspace:Ehis:ListProcedureApproved' 'false'
    Set-UserSecret 'ClinicalWorkspace:Ehis:ListProcedureApprovalReference' ''
    Set-UserSecret 'ClinicalWorkspace:Ehis:ListProcedureSha256' ''
    Set-UserSecret 'ClinicalWorkspace:Ehis:CreatedDateTimezone' ''
    Set-UserSecret 'ClinicalWorkspace:WriteBack:Enabled' 'false'
}
finally {
    $connectionString = $null
    $plainPassword = $null
}

Write-Host ''
Write-Host 'UAT EHIS User Secrets saved in FAIL-CLOSED mode (no secrets printed, no tracked files modified).' -ForegroundColor Green
Write-Host '  - ConnectionStrings:HospitalReadOnly -> stored securely (SSL Mode=VerifyFull)'
Write-Host '  - ClinicalWorkspace:SourceKind       -> EhisProcedure'
Write-Host '  - ClinicalWorkspace:Ehis:*Approved   -> false (fail-closed pending DBA verification)'
Write-Host '  - ClinicalWorkspace:WriteBack:Enabled -> false (write-back disabled)'
Write-Host ''
Write-Host 'After DBA deployment, catalog SHA-256 verification, and written institutional approval,' -ForegroundColor Yellow
Write-Host 'enable read-only EHIS listing separately using the activation commands documented in:' -ForegroundColor Yellow
Write-Host '  docs/stage21-evidence/ehis-uat/EHIS_UAT_USER_SECRETS_SETUP.md'
