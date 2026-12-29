[CmdletBinding()]
param([string]$TemporaryParent)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $repository 'scripts/phase0s/TransientBuildCleanup.ps1')
if (!$TemporaryParent) { $TemporaryParent = Join-Path $repository '.local' }
$prefix = if ($PSBoundParameters.ContainsKey('TemporaryParent')) { 'pc-' } else { 'pack-clean-' }
$root = Join-Path $TemporaryParent ($prefix + [guid]::NewGuid().ToString('N').Substring(0,10))
$null = New-Item -ItemType Directory -Path $root
function Assert-Scratch([bool]$Value,[string]$Message) { if (!$Value) { throw "Package cleanup: $Message" } }
function Write-FixtureFile([string]$Path,[string]$Value='generated') {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllText($Path,$Value)
}
function New-FixturePackage([string]$Name, [switch]$Setup) {
    $output = "$root\outputs\$Name"
    $stage = if ($Setup) { $output } else { "$output-stage" }
    $work = "$stage\.build"
    $prefix = $work
    if (!$Setup) {
        $prefix = "$work\setup"
        Write-FixtureFile "$work\internal\JueMingR.Features.dll"
        Write-FixtureFile "$work\bundle\payload.zip"
        Write-FixtureFile "$work\manual-runtime-build-record.json"
    }
    Write-FixtureFile "$prefix\bin\JueMingR.Setup\x86\Release\net472\JueMingR.Setup.exe"
    Write-FixtureFile "$prefix\obj\JueMingR.Setup\project.assets.json"
    foreach ($key in @('phase-0-s-build-record.json','setup.exe','archive.zip','pair\JueMingR.dll','pair\Terraria.exe.config')) {
        Write-FixtureFile "$stage\$key"
    }
    $sha = (Get-FileHash "$stage\setup.exe").Hash
    $record = @{setup=@{sha256=$sha};bundle=@{members=@(@{path='JueMingR.Features.dll';sha256=$sha})}}
    $plan = New-JmrPackageCleanupPlan $root $stage $output $record $null
    if (!$Setup) { [IO.Directory]::Move($stage,$output) }
    return $plan
}
function New-FixtureCache([string]$Prefix) {
    $path = "$base\$($Prefix*24)\$([guid]::NewGuid().ToString('N'))"
    Write-FixtureFile "$path\bin\JueMingR.Features\x86\Release\net472\JueMingR.Features.dll"
    Write-FixtureFile "$path\obj\JueMingR.Features\project.assets.json"
    Write-FixtureFile "$path\build-record.json"
    $locks = [Collections.Generic.List[IDisposable]]::new()
    try { $digest = (Get-JmrPackageScratchSnapshot $root $path Runtime $locks $false).digest }
    finally { foreach ($lock in $locks) { $lock.Dispose() } }
    return @{root=$root;runtime=$path;marker=$digest}
}
$base = "$root\artifacts\build\ManualTest"
[void][IO.Directory]::CreateDirectory($base)
$stats = @{files=0;bytes=0L;retired=0}
$proof = @('workload-checkpoints\a','evidence-artifacts\b','Debug\work\c','Release\work\d','workload-evidence.json')
foreach ($key in $proof) { Write-FixtureFile "$root\artifacts\build\$key" }
$plan = New-FixturePackage 'ok'
$output = $plan.output
Assert-Scratch ([IO.Directory]::Exists("$output\.build\bundle")) 'pre-verification snapshot is read-only'
Assert-Scratch (@(Invoke-JmrPackageCleanup $plan).Count -eq 0) 'no JSON output'
foreach ($key in @('internal','bundle','setup')) { Assert-Scratch (![IO.Directory]::Exists("$output\.build\$key")) "deleted $key" }
foreach ($key in @('.build\manual-runtime-build-record.json','phase-0-s-build-record.json','setup.exe','archive.zip','pair\JueMingR.dll','pair\Terraria.exe.config')) {
    Assert-Scratch ([IO.File]::ReadAllText("$output\$key") -ceq 'generated') "retained $key"
}
$setupPlan = New-FixturePackage 'installer' -Setup
Invoke-JmrPackageCleanup $setupPlan
Assert-Scratch (![IO.Directory]::Exists("$root\outputs\installer\.build\bin")) 'installer-only success'
$external = $false
try { New-JmrPackageCleanupPlan $root $output "$root-other\outputs\ok" @{} $null }
catch { $external = $_.Exception.Message -like '*External output*' }
Assert-Scratch $external 'external and sibling prefix'
foreach ($case in @('unknown','changed','busy','link','hard','stream')) {
    $plan = New-FixturePackage $case
    $work = "$($plan.output)\.build"
    $target = "$work\bundle\payload.zip"
    $lock = $null
    try {
        switch ($case) {
            unknown { Write-FixtureFile "$work\setup\notes.txt" }
            changed { Write-FixtureFile $target 'edited' }
            busy { $lock = [IO.File]::OpenRead($target) }
            link {
                [IO.Directory]::Move("$work\bundle","$work\saved")
                $null = New-Item -ItemType Junction -Path "$work\bundle" -Target "$work\saved"
            }
            hard { $null = New-Item -ItemType HardLink -Path "$work\saved.zip" -Target $target }
            stream { Set-Content -LiteralPath $target -Stream 'notes' -Value 'keep' }
        }
        Invoke-JmrPackageCleanup $plan
        Assert-Scratch ([IO.File]::Exists($target) -and [IO.File]::Exists("$work\internal\JueMingR.Features.dll")) "fail closed on $case"
    } finally {
        if ($lock) { $lock.Dispose() }
        if ($case -eq 'link' -and [IO.Directory]::Exists("$work\bundle")) { [IO.Directory]::Delete("$work\bundle",$false) }
    }
}
$failed = New-FixtureCache 'F'
$first = New-FixtureCache 'A'
Invoke-JmrManualCacheRotation $first $stats
$busy = [IO.File]::OpenRead("$($first.runtime)\build-record.json")
try {
    $second = New-FixtureCache 'A'
    Invoke-JmrManualCacheRotation $second $stats
    Assert-Scratch ([IO.Directory]::Exists("$($first.runtime)\bin")) 'in-flight reuse'
} finally { $busy.Dispose() }
$other = New-FixtureCache 'B'
Invoke-JmrManualCacheRotation $other $stats
Assert-Scratch (![IO.Directory]::Exists("$($first.runtime)\bin") -and [IO.File]::Exists("$($first.runtime)\build-record.json")) 'duplicate retired without losing receipt'
Write-FixtureFile "$($other.runtime)\obj\JueMingR.Features\project.assets.json" 'corrupt'
foreach ($id in @('C','D','E')) {
    $current = New-FixtureCache $id
    Invoke-JmrManualCacheRotation $current $stats
}
Assert-Scratch (![IO.Directory]::Exists("$($second.runtime)\bin") -and $stats.retired -eq 2) 'three latest distinct valid builds'
foreach ($entry in @($failed,$other,$current)) { Assert-Scratch ([IO.Directory]::Exists("$($entry.runtime)\bin")) 'failed, changed, current retained' }
foreach ($key in $proof) { Assert-Scratch ([IO.File]::ReadAllText("$root\artifacts\build\$key") -ceq 'generated') "protected $key" }
# Run the actual ordinary-profile promotion branch over inert directories.
# Substitute only its external verifier and source/evidence admission seams.
$builder = [IO.File]::ReadAllText((Join-Path $repository 'scripts/build-phase0s-validation-package.ps1'))
$start = $builder.IndexOf('$verificationArguments=@()')
$end = $builder.IndexOf('$result = [ordered]@{schemaVersion=1;status=', $start)
$promotion = [scriptblock]::Create('$PSScriptRoot=$repositoryRoot;' + $builder.Substring($start,$end-$start))
& {
    function powershell.exe { }
    function Stop-WorkloadReadWindow { }
    function Start-WorkloadReadWindow { }
    function Initialize-WorkloadWorkspace { }
    function Get-WorkloadIdentity { return $sourceIdentity }
    function Test-PackageBuildAdmission { return $case -ne 'admission' }
    function Invoke-JmrPackageCleanup {
        $effects.called++
        $effects.promoted = [IO.Directory]::Exists($outputRoot) -and ![IO.Directory]::Exists($stagingRoot)
        throw 'Simulated collection error.'
    }
    $repositoryRoot=$root
    $ManualTest=$BlueprintDiagnostic=$TargetGestureDiagnostic=$false
    $ApprovedRetainedAssets=$productVersion=$admission=$buildRecord=$null
    $sourceIdentity=@{fingerprint='same'}
    $externalBuildRecord=@{archive=@{sha256='hash'}}
    $cleanupPlan=@{root=$root}
    $recordPath=$zipPath=$setupPath=$sourceCommit='fixture'
    foreach ($case in 'consumer','admission','move','complete') {
        $stagingRoot="$root\$case-new"
        $outputRoot="$root\$case-final"
        [void][IO.Directory]::CreateDirectory($stagingRoot)
        if ($case -eq 'move') { [void][IO.Directory]::CreateDirectory($outputRoot) }
        $LASTEXITCODE=[int]($case -eq 'consumer')
        $effects=@{called=0;promoted=$false}
        $failed=$false
        try { . $promotion } catch { $failed=$true; Write-Host $_.Exception.Message }
        if ($case -eq 'complete') {
            Assert-Scratch (!$failed -and $effects.called -eq 1 -and $effects.promoted) 'post-promotion cleanup failure is non-fatal'
        } else {
            Assert-Scratch ($failed -and $effects.called -eq 0 -and [IO.Directory]::Exists($stagingRoot)) "no collection after $case failure"
        }
    }
}
Write-Output 'PASS: package scratch, isolated manual rotation, verified output and evidence preservation.'
