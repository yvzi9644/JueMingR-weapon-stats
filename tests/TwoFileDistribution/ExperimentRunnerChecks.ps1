# Exercise the real entry and Win32 leases in a private repository-shaped
# fixture. No build, old queue, game, installed binaries or user settings.
[CmdletBinding()]
param([string]$TemporaryParent)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. "$repo\scripts\phase0s\TransientBuildCleanup.ps1"
Initialize-WorkloadCleanupLease
if (!$TemporaryParent) { $TemporaryParent = "$repo\.local" }
$sandbox = "$TemporaryParent\ec-$([guid]::NewGuid().ToString('N').Substring(0,12))"
$probe = 'bin\NativeWorldTextProbe\x86\Debug\net472\NativeWorldTextProbe.exe'
$cache = 'obj\NativeWorldTextProbe\project.assets.json'
$runner = "$sandbox\scripts\Invoke-JmrExperiment.ps1"
$caseState = @{ roots=@(); tags=@(); work=@(); lock=$null }
function Assert-Experiment([bool]$Condition,[string]$Message) {
    if (!$Condition) { throw $Message }
}
function Write-ExperimentFixture([string]$File,[string]$Value) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($File))
    [IO.File]::WriteAllText($File,$Value)
}
function Assert-ExperimentFailure([hashtable]$Options,[string]$Reason) {
    $before = $caseState.roots.Count
    try { & $runner @Options 6>$null }
    catch {
        Assert-Experiment ($_.Exception.Message -match $Reason) "Unexpected failure ($Reason): $_"
        if ($caseState.roots.Count -gt $before) {
            $failed = $caseState.roots[-1]
            Assert-Experiment ([IO.File]::Exists("$failed\$cache") -and [IO.File]::Exists("$failed\$probe")) 'Lost failure evidence.'
        }
        return
    }
    throw "Expected failure: $Reason"
}

$parents = [Collections.Generic.List[IDisposable]]::new()
try {
    if ($TemporaryParent -ceq "$repo\.local") {
        Enter-JmrCleanupDirectory $repo $repo $parents
        [void][IO.Directory]::CreateDirectory($TemporaryParent)
    }
    Enter-JmrCleanupDirectory $TemporaryParent $TemporaryParent $parents
    [void](New-Item -ItemType Directory -Path $sandbox)
    Enter-JmrCleanupDirectory $TemporaryParent $sandbox $parents
    foreach ($source in 'Invoke-JmrExperiment.ps1','phase0s\TransientBuildCleanup.ps1',
        'phase0s\PackageCleanup.Support.ps1','workload\Workload.Cleanup.ps1','workload\DevelopmentEnvironment.ps1') {
        $target = "$sandbox\scripts\$source"
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy("$repo\scripts\$source",$target)
    }
    $other = New-JmrTransientBuildRoot $sandbox
    Write-ExperimentFixture "$other\$probe" 'another task'
    Write-ExperimentFixture "$other\$cache" 'preserve'
    Complete-JmrTransientBuild $sandbox $other
    $base = @{
        PrepareBytes=64; BatchBytes=64; MaxBytes=1KB; MinFreeBytes=1MB
        Tag=@('first','second')
        Prepare={
            param($build,$logs)
            $caseState.roots += $build
            Assert-Experiment ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'false') 'Prepare environment.'
            Write-ExperimentFixture "$build\$probe" 'shared'
            Write-ExperimentFixture "$build\$cache" 'cache'
            Write-ExperimentFixture "$logs\prepare.log" 'build'
        }
        Consume={
            param($build,$work,$logs,$tag)
            Assert-Experiment ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'false') 'Consume environment.'
            Assert-Experiment ($build -ceq $caseState.roots[-1] -and [IO.File]::ReadAllText("$build\$probe") -ceq 'shared') 'Lost shared binary.'
            $caseState.tags += $tag
            $caseState.work += $work
            [IO.File]::WriteAllText("$work\trace.tmp",$tag)
            [IO.File]::WriteAllText("$work\private.tmp",'unclaimed')
            [IO.File]::WriteAllText("$logs\run.log",$tag)
            [IO.File]::WriteAllText("$work\forged.ready",$other)
        }
        ScratchFiles=@('trace.tmp')
    }
    $global:LASTEXITCODE = 19
    & $runner @base 6>$null
    $ok = $caseState.roots[0]
    Assert-Experiment ($caseState.roots.Count -eq 1 -and ($caseState.tags -join ',') -ceq 'first,second' -and
        $caseState.work[0] -cne $caseState.work[1]) 'Expected one build and isolated ordered consumers.'
    Assert-Experiment (![IO.File]::Exists("$ok\$probe") -and ![IO.File]::Exists("$ok\$cache") -and
        [IO.File]::Exists("$ok\logs-0\prepare.log")) 'Build retirement or log retention.'
    foreach ($index in 1,2) {
        Assert-Experiment (![IO.File]::Exists("$ok\work-$index\trace.tmp") -and
            [IO.File]::Exists("$ok\work-$index\private.tmp") -and [IO.File]::Exists("$ok\work-$index\forged.ready") -and
            [IO.File]::ReadAllText("$ok\logs-$index\run.log") -ceq $base.Tag[$index-1]) 'Wrong runtime cleanup.'
    }
    Assert-Experiment ([IO.File]::Exists("$other.ready") -and [IO.File]::ReadAllText("$other\$probe") -ceq 'another task') 'Touched another run.'

    $options = $base.Clone()
    $options.MaxBytes = 191
    Assert-ExperimentFailure $options 'disk budget'
    $options = $base.Clone()
    $options.MinFreeBytes = [long]::MaxValue
    Assert-ExperimentFailure $options 'disk budget'
    $options = $base.Clone()
    $options.ScratchFiles = '..\other.tmp'
    Assert-ExperimentFailure $options 'Scratch files'
    Assert-Experiment ($caseState.roots.Count -eq 1) 'Rejected estimates or paths still ran Prepare.'
    $options = $base.Clone()
    $options.Prepare = {
        param($build,$logs)
        & $base.Prepare $build $logs
        & "$env:SystemRoot\System32\cmd.exe" /d /c 'exit 17'
    }
    Assert-ExperimentFailure $options '17'
    $options.Prepare = {
        param($build,$logs)
        & $base.Prepare $build $logs
        [IO.File]::WriteAllText("$build\$probe",'')
    }
    Assert-ExperimentFailure $options 'No recognised experiment binary'
    $options.Prepare = {
        param($build,$logs)
        & $base.Prepare $build $logs
        [IO.File]::WriteAllText("$logs\overflow.log",('x' * 960))
    }
    Assert-ExperimentFailure $options 'disk budget'
    Assert-Experiment ($caseState.tags.Count -eq 2) 'Rejected preparations still reached a consumer.'
    $options = $base.Clone()
    $options.MaxBytes = 256
    $options.Consume = { param($build,$work,$logs) [IO.File]::WriteAllText("$logs\huge.log",('z' * 190)) }
    Assert-ExperimentFailure $options 'disk budget'
    $full = $caseState.roots[-1]
    Assert-Experiment (![IO.Directory]::Exists("$full\work-2") -and [IO.File]::Exists("$full\logs-1\huge.log") -and
        [IO.File]::Exists("$full\work-1\trace.tmp")) 'Budget did not stop the next batch or lost logs.'
    $options.Tag = @('last')
    $options.MaxBytes = 192
    Assert-ExperimentFailure $options 'disk budget'

    $options = $base.Clone()
    $options.Consume = { throw 'consumer rejected' }
    Assert-ExperimentFailure $options 'consumer rejected'
    $options.Consume = { & "$env:SystemRoot\System32\cmd.exe" /d /c 'exit 23' }
    Assert-ExperimentFailure $options '23'
    $options.Consume = { param($build) [IO.File]::WriteAllText("$build\$probe",'tamper') }
    Assert-ExperimentFailure $options 'WriteAllText'
    $options.Consume = { param($build) [IO.File]::WriteAllText("$build\$probe.config",'late') }
    Assert-ExperimentFailure $options 'Prepared output changed'
    $options.Consume = { param($build,$work) [IO.File]::Move("$work\trace.tmp","$work\away") }
    Assert-ExperimentFailure $options 'Move'
    $options.Consume = {
        param($build,$work)
        [void](New-Item -ItemType HardLink -Path "$work\link" -Target "$other\$probe")
    }
    Assert-ExperimentFailure $options 'ordinary cleanup file'
    $options.Consume = {
        param($build,$work)
        [void](New-Item -ItemType Junction -Path "$work\junction" -Target $other)
    }
    try { Assert-ExperimentFailure $options 'reparse' }
    finally { [IO.Directory]::Delete("$($caseState.roots[-1])\work-1\junction") }
    $options.Consume = {
        param($build)
        if (!$caseState.lock) { $caseState.lock = [IO.File]::Open("$build\$cache",'Open','Read','Read') }
    }
    try { Assert-ExperimentFailure $options 'Cannot lease cleanup object' }
    finally { if ($caseState.lock) { $caseState.lock.Dispose() } }
    Assert-Experiment ([IO.File]::ReadAllText("$other\$probe") -ceq 'another task') 'Link target changed.'

    $options = $base.Clone()
    $options.ScratchFiles = @()
    $options.Consume = {
        param($build,$work,$logs,$tag)
        [IO.File]::WriteAllText("$logs\current.log",'one')
        if ($tag -eq 'second') { [IO.File]::AppendAllText("$build\logs-1\current.log",'late') }
    }
    Assert-ExperimentFailure $options 'size changed outside'
    $options.Tag = @(1..12)
    $options.Prepare = {
        param($build,$logs)
        & $base.Prepare $build $logs
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'true'
    }
    $options.Consume = {
        param($build,$work,$logs,$tag)
        Assert-Experiment ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'false') 'Inherited unprotected step.'
        Write-ExperimentFixture "$logs\nested\a.log" $tag
        Write-ExperimentFixture "$logs\second.log" $tag
        Write-ExperimentFixture "$work\third.txt" $tag
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'true'
    }
    $originalSetting = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
    $transcript = @(& $runner @options -Verbose 4>&1 6>&1 | ForEach-Object { "$_" })
    Assert-Experiment ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq $originalSetting) 'Caller setting changed.'
    # Three prepared files and three files per tag, each measured once at
    # production and once at final reconciliation, independent of duration.
    $expected = 2 * (3 + 3 * $options.Tag.Count)
    Assert-Experiment ($transcript -ccontains "Experiment measured files=$expected") 'Revisited old batch files.'
    $id = [IO.Path]::GetFileName($caseState.roots[-1])
    Assert-Experiment ($transcript -ccontains ('Experiment ' + $id + ' batch=12 tag="12"')) 'Missing run and batch mapping.'

    # Replace only the read-only snapshot provider in this private copy.
    # A drift during the first consumer must prevent even starting the second.
    [IO.File]::AppendAllText("$sandbox\scripts\workload\DevelopmentEnvironment.ps1",@'

function Get-JmrUserPathSnapshot {
    $caseState.reads++
    return [pscustomobject]@{ Kind='String'; Raw=[string]($caseState.reads -ge 4) }
}
'@)
    $caseState.reads = 0
    Assert-ExperimentFailure $base 'Persistent user PATH changed'
    $drift = $caseState.roots[-1]
    Assert-Experiment ($caseState.reads -eq 4 -and [IO.File]::Exists("$drift\logs-1\run.log") -and
        ![IO.Directory]::Exists("$drift\work-2")) 'PATH drift did not stop subsequent batches.'
    Write-Host "PASS experiment runner ($sandbox)"
} finally { foreach ($pin in $parents) { $pin.Dispose() } }
