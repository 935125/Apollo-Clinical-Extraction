param(
    [Parameter(Mandatory)][string]$TrxPath,
    [Parameter(Mandatory)][string]$PublishRoot,
    [Parameter(Mandatory)][string]$CandidateRoot,
    [Parameter(Mandatory)][string]$TestedBackendAssembly,
    [Parameter(Mandatory)][string]$SecurityVerificationReceipt,
    [Parameter(Mandatory)][string]$OutputPath
)
$ErrorActionPreference='Stop'
[xml]$trx=Get-Content -LiteralPath $TrxPath -Raw -Encoding UTF8
$ns=[System.Xml.XmlNamespaceManager]::new($trx.NameTable)
$ns.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
$results=@($trx.SelectNodes('//t:UnitTestResult',$ns))
if (!$results.Count -or @($results | Where-Object { $_.outcome -eq 'Failed' }).Count) { throw 'A failed or empty qualification cannot produce a candidate.' }
$inventory=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release-required-tests.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$windows=[Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
foreach ($required in $inventory.requiredResults) {
    $found=@($results | Where-Object { $_.testId -eq $required.testId -and $_.testName -eq $required.testName })
    $platformSkip=!$windows -and $required.testName -match 'Stage8ConfigurationTests\.(DotnetRun_AndNativeExecutable|ActualWindowsLaunchers)'
    if ($found.Count -ne 1 -or ($found[0].outcome -ne 'Passed' -and !($platformSkip -and $found[0].outcome -eq 'NotExecuted'))) { throw 'Mandatory qualification is incomplete; no candidate created.' }
}
$receipt=Get-Content -LiteralPath $SecurityVerificationReceipt -Raw -Encoding UTF8 | ConvertFrom-Json
if ($receipt.result -ne 'PASS' -or $receipt.receiptCount -ne 1) { throw 'V0014 verification is missing.' }
if (Test-Path -LiteralPath $CandidateRoot) { throw 'Candidate destination must be new; existing artifacts are never overwritten.' }
New-Item -ItemType Directory -Path $CandidateRoot | Out-Null
Copy-Item -LiteralPath $PublishRoot -Destination (Join-Path $CandidateRoot 'application') -Recurse
$root=[IO.Path]::GetFullPath((Join-Path $CandidateRoot 'application')).TrimEnd('\','/')
$files=[ordered]@{}
Get-ChildItem -LiteralPath $root -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative=$_.FullName.Substring($root.Length).TrimStart('\','/').Replace('\','/')
    $files[$relative]=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
$migration=Join-Path $PSScriptRoot '../backend/db/hospital-proposals/V0014__disposable_clinical_authorization.sql'
$manifest=[ordered]@{
    candidateRoot=$root; files=$files; testedBackendAssembly=[IO.Path]::GetFullPath($TestedBackendAssembly)
    trxSha256=(Get-FileHash -LiteralPath $TrxPath -Algorithm SHA256).Hash.ToLowerInvariant()
    securityVersion='V0014'; securityMigrationScript=[IO.Path]::GetFullPath($migration)
    securityVerificationReceipt=[IO.Path]::GetFullPath($SecurityVerificationReceipt)
    productionApproved=$false
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Output "Copied and fingerprinted $($files.Count) files; Production approval remains separate."
