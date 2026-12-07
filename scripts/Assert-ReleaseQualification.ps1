param(
    [Parameter(Mandatory)][string]$TrxPath,
    [string]$QualificationManifestPath,
    [ValidateSet('LocalQualification','ProductionPromotion')][string]$Scope='ProductionPromotion',
    [string]$ExternalGateEvidencePath,
    [switch]$WritebackEnabled
)
$ErrorActionPreference='Stop'
if ($env:APOLLO_TEST_DATABASE_DISPOSABLE -ne '1' -or !$env:TEST_POSTGRES_CONNECTION -or
    $env:APOLLO_WORKSPACE_BROWSER -ne '1' -or !$env:APOLLO_PUBLISH_ROOT) {
    throw 'Qualification requires the approved disposable database, browser opt-in and isolated publish artifact.'
}
[xml]$trx=Get-Content -LiteralPath $TrxPath -Raw -Encoding UTF8
$ns=[System.Xml.XmlNamespaceManager]::new($trx.NameTable)
$ns.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
$results=@($trx.SelectNodes('//t:UnitTestResult',$ns))
if (!$results.Count) { throw 'No test results were produced.' }
$optional='FoundryLiveSmokeTests|Phase2LiveFoundryTests|LiveAuditProbeTests|Stage8OptionalLiveTests|Stage9RealServiceBusSmokeTests|Stage15E2EEnvironmentTests|Evaluation\.ClinicalSafetyTests|Evaluation\.HeldOutBenchmarkRunner|Evaluation\.AuditRemediationTests\.DiagnoseSavedFoundryCasesOffline'
$windows=[Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
foreach ($result in $results) {
    $platformSkip=!$windows -and $result.testName -match 'Stage8ConfigurationTests\.(DotnetRun_AndNativeExecutable|ActualWindowsLaunchers)'
    if ($result.outcome -ne 'Passed' -and !($result.outcome -eq 'NotExecuted' -and ($result.testName -match $optional -or $platformSkip))) {
        throw "Qualification failed: $($result.outcome): $($result.testName)"
    }
}
$inventory=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release-required-tests.json') -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($required in $inventory.requiredResults) {
    $found=@($results | Where-Object { $_.testId -eq $required.testId -and $_.testName -eq $required.testName })
    $platformSkip=!$windows -and $required.testName -match 'Stage8ConfigurationTests\.(DotnetRun_AndNativeExecutable|ActualWindowsLaunchers)'
    if ($found.Count -ne 1 -or ($found[0].outcome -ne 'Passed' -and !($platformSkip -and $found[0].outcome -eq 'NotExecuted'))) {
        throw "Mandatory result absent, duplicate, skipped or failed: $($required.testName) [$($required.testId)]"
    }
}
$boundary='Phase2DatabaseBoundaryTests.RuntimeRole_CannotDirectlyMutateAnUnassignedHospitalNote'
if (!@($results | Where-Object { $_.testName.EndsWith($boundary) -and $_.outcome -eq 'Passed' }).Count) {
    throw 'APOLLO-P0-002 was not independently verified.'
}
if (!$QualificationManifestPath -or !(Test-Path -LiteralPath $QualificationManifestPath -PathType Leaf)) {
    throw 'A tested candidate fingerprint and database-security evidence manifest is required.'
}
$manifest=Get-Content -LiteralPath $QualificationManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.trxSha256 -ne (Get-FileHash -LiteralPath $TrxPath -Algorithm SHA256).Hash.ToLowerInvariant()) { throw 'TRX fingerprint mismatch.' }
$candidateRoot=[IO.Path]::GetFullPath($manifest.candidateRoot).TrimEnd('\','/')
$files=@(Get-ChildItem -LiteralPath $candidateRoot -Recurse -File)
$expected=@($manifest.files.PSObject.Properties)
if ($files.Count -ne $expected.Count -or $files.Count -lt 40) { throw 'Incomplete or changed candidate inventory.' }
foreach ($file in $expected) {
    $absolute=[IO.Path]::GetFullPath((Join-Path $candidateRoot $file.Name))
    if (!$absolute.StartsWith($candidateRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or
        !(Test-Path -LiteralPath $absolute -PathType Leaf) -or
        (Get-FileHash -LiteralPath $absolute -Algorithm SHA256).Hash.ToLowerInvariant() -ne $file.Value) { throw "Candidate file mismatch: $($file.Name)" }
}
foreach ($name in @('Apollo.Backend.dll','Apollo.Backend.deps.json','Apollo.Backend.runtimeconfig.json','appsettings.json',
    'wwwroot/index.html','wwwroot/apollo-logo.png','wwwroot/favicon.ico')) {
    if (!(Test-Path -LiteralPath (Join-Path $candidateRoot $name) -PathType Leaf)) { throw "Required candidate dependency or asset is absent: $name" }
}
$dependencies=Get-Content -LiteralPath (Join-Path $candidateRoot 'Apollo.Backend.deps.json') -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($target in $dependencies.targets.PSObject.Properties) {
    foreach ($library in $target.Value.PSObject.Properties) {
        foreach ($asset in $library.Value.runtime.PSObject.Properties) {
            $name=[IO.Path]::GetFileName($asset.Name)
            if (!(Test-Path -LiteralPath (Join-Path $candidateRoot $name) -PathType Leaf)) { throw "Declared runtime dependency is absent: $name" }
        }
    }
}
$index=Get-Content -LiteralPath (Join-Path $candidateRoot 'wwwroot/index.html') -Raw -Encoding UTF8
foreach ($asset in [regex]::Matches($index,'(?:src|href)="([^"]+\.(?:js|css))"')) {
    if (!(Test-Path -LiteralPath (Join-Path $candidateRoot ('wwwroot/'+$asset.Groups[1].Value)) -PathType Leaf)) { throw 'Referenced frontend bundle is absent.' }
}
if ((Get-FileHash -LiteralPath $manifest.testedBackendAssembly -Algorithm SHA256).Hash.ToLowerInvariant() -ne $manifest.files.'Apollo.Backend.dll') {
    throw 'Candidate does not match the application assembly used by regression tests.'
}
$scriptHash=(Get-FileHash -LiteralPath $manifest.securityMigrationScript -Algorithm SHA256).Hash.ToLowerInvariant()
$receipt=Get-Content -LiteralPath $manifest.securityVerificationReceipt -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.securityVersion -ne 'V0014' -or $receipt.result -ne 'PASS' -or $receipt.receiptCount -ne 1 -or
    $receipt.migrationSha256 -ne $scriptHash) { throw 'Required V0014 security migration was not independently verified.' }
Write-Output "PASS: local qualification of $($results.Count) results and $($files.Count) candidate files. This does not approve Production."
if ($Scope -eq 'ProductionPromotion') {
    if (!$ExternalGateEvidencePath -or !(Test-Path -LiteralPath $ExternalGateEvidencePath -PathType Leaf)) { throw 'Production promotion BLOCKED: approved external gate evidence is absent.' }
    $gates=Get-Content -LiteralPath $ExternalGateEvidencePath -Raw -Encoding UTF8 | ConvertFrom-Json
    $requiredGates=@('institutionalAuthentication','clinicalSubjectDatabaseBinding','institutionalDatabaseDeploymentPrivileges',
        'productionKeyCustody','productionFoundryIdentity','brokerDurability','clinicalWorkflowApproval','hostedDeploymentQualification')
    $settings=Get-Content -LiteralPath (Join-Path $candidateRoot 'appsettings.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($WritebackEnabled -or $settings.ClinicalWorkspace.WriteBack.Enabled -or $env:ClinicalWorkspace__WriteBack__Enabled -eq 'true') { $requiredGates+='writebackApproval' }
    $blocked=@()
    foreach ($name in $requiredGates) {
        $gate=$gates.$name
        if (!$gate -or $gate.status -ne 'PASS' -or !$gate.approvalReference -or !$gate.evidencePath -or
            !(Test-Path -LiteralPath $gate.evidencePath -PathType Leaf) -or
            (Get-FileHash -LiteralPath $gate.evidencePath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $gate.evidenceSha256) {
            $blocked+=$name
        }
    }
    if ($blocked.Count) { throw "Production promotion BLOCKED: approved, fingerprinted institutional evidence missing for $($blocked -join ', ')." }
    Write-Output 'External evidence manifest checks passed; institutional authenticity and deployment authorization require the release authority.'
}
