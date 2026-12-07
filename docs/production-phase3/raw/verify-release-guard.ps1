$ErrorActionPreference='Stop'
$phaseRoot=(Get-Content -LiteralPath (Join-Path $env:TEMP 'apollo-phase3-root.txt') -Raw).Trim()
$settings=Get-Content -LiteralPath (Join-Path $phaseRoot 'postgres-environment.json') -Raw | ConvertFrom-Json
$env:TEST_POSTGRES_CONNECTION="Host=127.0.0.1;Port=$($settings.port);Database=cx_audit_test_phase3;Username=apollo_phase3_admin;Pooling=false"
$env:APOLLO_TEST_DATABASE_DISPOSABLE='1'
$env:APOLLO_WORKSPACE_BROWSER='1'
$env:APOLLO_PUBLISH_ROOT=Join-Path $phaseRoot 'release-candidate/application'
$trxPath=Join-Path $phaseRoot 'qualification-release.trx'
$manifestPath=Join-Path $phaseRoot 'qualification-manifest.json'
$guard=Join-Path (Get-Location) 'scripts/Assert-ReleaseQualification.ps1'
$directory=Join-Path $phaseRoot 'guard-cases-final'
New-Item -ItemType Directory -Path $directory | Out-Null
$script:cases=@()
function Check([string]$name,[scriptblock]$action,[string]$expected,[bool]$success=$false) {
 $log=Join-Path $directory ($name+'.log')
 $succeeded=$true
 try { & $action *> $log; $message=[IO.File]::ReadAllText($log) }
 catch { $succeeded=$false; $message=$_.Exception.Message; $message | Add-Content -LiteralPath $log -Encoding UTF8 }
 $passed=($succeeded -eq $success) -and ($success -or $message -match $expected)
 $script:cases+=@{case=$name;result=$(if($passed){'PASS'}else{'FAIL'});guardAccepted=$succeeded;expectedAccepted=$success;evidence=$log;message=$message}
 if (!$passed) { throw "Guard case failed: $name : $message" }
}
function Variant([string]$name,[scriptblock]$change) {
 $m=Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
 & $change $m
 $p=Join-Path $directory ('synthetic-'+$name+'.json')
 $m | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $p -Encoding UTF8
 return $p
}
Check 'local-qualified' { & $guard -TrxPath $trxPath -QualificationManifestPath $manifestPath -Scope LocalQualification } '' $true
Check 'original-critical-failure' { & $guard -TrxPath (Join-Path $phaseRoot 'phase2-reproduction.trx') -QualificationManifestPath $manifestPath -Scope LocalQualification } 'Qualification failed.*Failed'
[xml]$original=Get-Content -LiteralPath $trxPath -Raw -Encoding UTF8
$ns=[System.Xml.XmlNamespaceManager]::new($original.NameTable);$ns.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
$security=@($original.SelectNodes('//t:UnitTestResult',$ns) | Where-Object { $_.testName -match 'Phase3AdversarialSqlTests|Phase2DatabaseBoundaryTests.RuntimeRole_CannotDirectlyMutateAnUnassignedHospitalNote' })
foreach ($case in $security) {
 [xml]$copy=$original.OuterXml
 $copyNs=[System.Xml.XmlNamespaceManager]::new($copy.NameTable);$copyNs.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
 $node=$copy.SelectSingleNode("//t:UnitTestResult[@testId='$($case.testId)']",$copyNs)
 $node.ParentNode.RemoveChild($node) | Out-Null
 $file=Join-Path $directory ('synthetic-omit-'+$case.testId+'.trx');$copy.Save($file)
 Check ('omitted-'+($case.testName.Split('.')[-1])) { & $guard -TrxPath $file -QualificationManifestPath $manifestPath -Scope LocalQualification } 'Mandatory result absent'
}
[xml]$skip=$original.OuterXml
$skipNs=[System.Xml.XmlNamespaceManager]::new($skip.NameTable);$skipNs.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
$skipNode=$skip.SelectSingleNode("//t:UnitTestResult[@testId='$($security[0].testId)']",$skipNs);$skipNode.SetAttribute('outcome','NotExecuted')
$skipPath=Join-Path $directory 'synthetic-skipped-control.trx';$skip.Save($skipPath)
Check 'skipped-security-control' { & $guard -TrxPath $skipPath -QualificationManifestPath $manifestPath -Scope LocalQualification } 'Qualification failed.*NotExecuted'
$badHash=Variant 'candidate-hash' { param($m) $m.files.'Apollo.Backend.dll'=('0'*64) }
Check 'candidate-hash-mismatch' { & $guard -TrxPath $trxPath -QualificationManifestPath $badHash -Scope LocalQualification } 'Candidate file mismatch'
$wrongAssembly=Join-Path $directory 'synthetic-wrong-assembly.bin';'SYNTHETIC GUARD FIXTURE' | Set-Content -LiteralPath $wrongAssembly -Encoding UTF8
$badAssembly=Variant 'assembly' { param($m) $m.testedBackendAssembly=$wrongAssembly }
Check 'tested-assembly-mismatch' { & $guard -TrxPath $trxPath -QualificationManifestPath $badAssembly -Scope LocalQualification } 'does not match.*assembly'
$badVersion=Variant 'migration-version' { param($m) $m.securityVersion='V0013' }
Check 'missing-v0014-version' { & $guard -TrxPath $trxPath -QualificationManifestPath $badVersion -Scope LocalQualification } 'Required V0014'
$badScript=Variant 'migration-script' { param($m) $m.securityMigrationScript=$wrongAssembly }
Check 'migration-script-mismatch' { & $guard -TrxPath $trxPath -QualificationManifestPath $badScript -Scope LocalQualification } 'Required V0014'
$badReceipt=Variant 'missing-receipt' { param($m) $m.securityVerificationReceipt=(Join-Path $directory 'does-not-exist.json') }
Check 'missing-migration-receipt' { & $guard -TrxPath $trxPath -QualificationManifestPath $badReceipt -Scope LocalQualification } 'Cannot find path|does not exist'
$badInventory=Variant 'dependency-inventory' { param($m) $m.files.PSObject.Properties.Remove('Npgsql.dll') }
Check 'incomplete-dependency-inventory' { & $guard -TrxPath $trxPath -QualificationManifestPath $badInventory -Scope LocalQualification } 'Incomplete or changed'
$runtimeCopy=Join-Path $directory 'synthetic-runtime-copy'
Copy-Item -LiteralPath $env:APOLLO_PUBLISH_ROOT -Destination $runtimeCopy -Recurse
$deleteTarget=[IO.Path]::GetFullPath((Join-Path $runtimeCopy 'Npgsql.dll'))
if (!$deleteTarget.StartsWith([IO.Path]::GetFullPath($directory)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe synthetic deletion target' }
Remove-Item -LiteralPath $deleteTarget
$badRuntime=Variant 'declared-runtime-missing' { param($m) $m.candidateRoot=$runtimeCopy; $m.files.PSObject.Properties.Remove('Npgsql.dll') }
Check 'declared-runtime-dependency-missing' { & $guard -TrxPath $trxPath -QualificationManifestPath $badRuntime -Scope LocalQualification } 'Declared runtime dependency is absent'
Check 'production-gates-unresolved' { & $guard -TrxPath $trxPath -QualificationManifestPath $manifestPath -ExternalGateEvidencePath docs/production-phase3/PRODUCTION_GATES.json } 'Production promotion BLOCKED.*institutionalAuthentication.*brokerDurability'
Check 'writeback-gate-unresolved' { & $guard -TrxPath $trxPath -QualificationManifestPath $manifestPath -ExternalGateEvidencePath docs/production-phase3/PRODUCTION_GATES.json -WritebackEnabled } 'Production promotion BLOCKED.*writebackApproval'
Check 'production-evidence-absent' { & $guard -TrxPath $trxPath -QualificationManifestPath $manifestPath } 'Production promotion BLOCKED.*absent'
Check 'candidate-copy-rejects-failed-tests' { & ./scripts/New-QualificationManifest.ps1 -TrxPath (Join-Path $phaseRoot 'phase2-reproduction.trx') -PublishRoot $env:APOLLO_PUBLISH_ROOT -CandidateRoot (Join-Path $directory 'must-not-be-created') -TestedBackendAssembly backend/tests/dist/Release/net10.0/Apollo.Backend.dll -SecurityVerificationReceipt (Join-Path $phaseRoot 'qualification-release-evidence/adversarial-sql/v0014-reapplication.json') -OutputPath (Join-Path $directory 'must-not-be-created.json') } 'failed or empty qualification'
if (Test-Path -LiteralPath (Join-Path $directory 'must-not-be-created')) { throw 'Failed tests created a candidate' }
$script:cases | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $phaseRoot 'guard-verification-results.json') -Encoding UTF8
Write-Output "PASS: $($script:cases.Count) guard cases; Production and writeback promotion remain blocked."
