# File-only synthetic fixtures. Each invocation owns one small isolated tree.
[CmdletBinding()]
param([string]$TemporaryParent)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
. (Join-Path $PSScriptRoot '../../scripts/phase0s/TransientBuildCleanup.ps1')

function Assert-Scratch([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}
function Write-Fixture([string]$Path, [string]$Text) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllText($Path,$Text)
}
function New-ProbeFixture {
    $run = New-JmrTransientBuildRoot -RepositoryRoot $sandbox
    Write-Fixture "$run\$binary" 'compiled'
    Write-Fixture "$run\$cache" 'restored'
    return $run
}

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$prefix = 't-'
if (!$TemporaryParent) { $TemporaryParent = Join-Path $repo '.local'; $prefix = 'transient-test-' }
$sandbox = Join-Path $TemporaryParent ($prefix + [guid]::NewGuid().ToString('N').Substring(0,8))
[void](New-Item -ItemType Directory -Path $sandbox)
$binary = 'bin\NativeWorldTextProbe\x86\Debug\net472\NativeWorldTextProbe.exe'
$cache = 'obj\NativeWorldTextProbe\project.assets.json'
$legacy = "$sandbox\.local\previous-task\$binary"
Write-Fixture $legacy 'historical'
Assert-Scratch (@(Invoke-JmrTransientBuildCleanup $sandbox).Count -eq 0) 'Empty queue produced pipeline data.'
$active = New-ProbeFixture
$success = New-ProbeFixture
$changed = New-ProbeFixture
$busy = New-ProbeFixture
$invalid = New-ProbeFixture
$linked = New-ProbeFixture
$hard = New-ProbeFixture
$streamed = New-ProbeFixture
$keep = @(
    "$success\bin\NativeWorldTextProbe\x86\Debug\net472\other.exe",
    "$success\obj\NativeWorldTextProbe\test.log",
    "$success\obj\NativeWorldTextProbe\handwritten.cs",
    "$success\workload-checkpoints\evidence.json"
)
foreach ($path in $keep) { Write-Fixture $path 'preserve' }
foreach ($run in $success,$changed,$busy,$invalid,$linked,$hard,$streamed) {
    Complete-JmrTransientBuild -RepositoryRoot $sandbox -BuildRoot $run
    Assert-Scratch ([IO.File]::Exists("$run.ready")) 'Successful build was not registered.'
}
Write-Fixture "$changed\$binary" 'replaced'
Write-Fixture "$invalid.ready" $legacy
[void](New-Item -ItemType HardLink -Path "$hard\alias" -Target "$hard\$binary")
Set-Content -LiteralPath "$streamed\$cache" -Stream private -Value 'alternate'
$junction = "$linked\bin\NativeWorldTextProbe\x86\Debug\net472"
[IO.Directory]::Move($junction,"$linked\displaced")
$lock = [IO.File]::Open("$busy\$cache",'Open','Read','None')
try {
    [void](New-Item -ItemType Junction -Path $junction -Target "$linked\displaced")
    try { Assert-Scratch (@(Invoke-JmrTransientBuildCleanup $sandbox 6>$null).Count -eq 0) 'Cleanup polluted package output.' }
    finally { [IO.Directory]::Delete($junction) }
    Assert-Scratch (![IO.File]::Exists("$success\$binary") -and ![IO.File]::Exists("$success\$cache") -and
        ![IO.File]::Exists("$success.ready")) 'A healthy completed probe was not collected.'
    foreach ($path in $keep) { Assert-Scratch ([IO.File]::ReadAllText($path) -ceq 'preserve') "Touched $path" }
    foreach ($run in $active,$changed,$busy,$invalid,$hard,$streamed) {
        Assert-Scratch ([IO.File]::Exists("$run\$binary") -and [IO.File]::Exists("$run\$cache")) "Partial deletion in $run"
    }
    Assert-Scratch ([IO.File]::Exists("$linked\displaced\NativeWorldTextProbe.exe") -and [IO.File]::Exists("$linked\$cache")) 'Followed a junction.'
    Assert-Scratch ([IO.File]::ReadAllText($legacy) -ceq 'historical') 'A marker selected historical data.'
} finally { $lock.Dispose() }

# A fake game reference and matching DLL are enough to check ownership. Setup
# also deliberately writes corrupt payloads, which are never garbage candidates.
$setup = New-JmrTransientBuildRoot $sandbox -SetupChecks
Write-Fixture "$sandbox\external\TerrariaRefs\Terraria.exe" 'game'
Write-Fixture "$setup\bin\SetupServiceChecks\Release\net472\SetupServiceChecks.exe" 'compiled'
Write-Fixture "$setup\obj\SetupServiceChecks\project.assets.json" 'restored'
Write-Fixture "$setup\targets\cli-update\JueMingR.dll" 'installed'
Write-Fixture "$setup\targets\manual\JueMingR.dll" 'installed'
Write-Fixture "$setup\targets\partial\JueMingR.dll" 'different'
Write-Fixture "$setup\targets\legacy\Terraria.exe" 'game'
Write-Fixture "$setup\targets\edited-config\Terraria.exe" 'wrong'
Write-Fixture "$setup\targets\unknown\Terraria.exe" 'game'
$dllHash = (Get-FileHash -LiteralPath "$setup\targets\cli-update\JueMingR.dll").Hash
Complete-JmrTransientBuild $sandbox $setup $dllHash
$alias = "$sandbox-alias"
[void](New-Item -ItemType Junction -Path $alias -Target $sandbox)
try { Invoke-JmrTransientBuildCleanup $alias 6>$null } finally { [IO.Directory]::Delete($alias) }
Assert-Scratch ([IO.File]::Exists("$setup.setup.ready") -and [IO.File]::Exists("$busy\$cache")) 'Followed a repository ancestor junction.'
Invoke-JmrTransientBuildCleanup $sandbox 6>$null
Assert-Scratch (![IO.File]::Exists("$busy\$cache")) 'Unlocked build was not retried.'
Assert-Scratch (![IO.File]::Exists("$setup\targets\legacy\Terraria.exe") -and ![IO.File]::Exists("$setup\targets\manual\JueMingR.dll")) 'Known copies survived.'
foreach ($path in 'targets\unknown\Terraria.exe','targets\edited-config\Terraria.exe','targets\partial\JueMingR.dll','targets\cli-update\JueMingR.dll') {
    Assert-Scratch ([IO.File]::Exists("$setup\$path")) "Unexpected Setup fixture deletion in $path"
}
Write-Host "PASS transient build and Setup scratch cleanup ($sandbox)"
