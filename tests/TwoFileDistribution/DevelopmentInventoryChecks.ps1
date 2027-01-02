# Exercise the public script in a disposable layout, including its fixed
# script-relative roots. No caller-supplied target or test mode in production.
[CmdletBinding()]
param([string]$TemporaryParent)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $repo 'scripts/phase0s/PackageCleanup.Support.ps1')
Initialize-WorkloadCleanupLease
function Assert-Inventory([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}

$local = if ($TemporaryParent) { [IO.Path]::GetFullPath($TemporaryParent).TrimEnd('\') } else { Join-Path $repo '.local' }
$sandbox = Join-Path $local ('inventory-' + [guid]::NewGuid().ToString('N'))
$leases = [Collections.Generic.List[IDisposable]]::new()
try {
    if ($TemporaryParent) {
        Enter-JmrCleanupDirectory $local $local $leases
    } else {
        Enter-JmrCleanupDirectory $repo $repo $leases
        [void][IO.Directory]::CreateDirectory($local)
        $leases.Add([JueMingR.WorkloadDeleteLease]::new($local,$true,$false))
    }
    [void](New-Item -ItemType Directory -Path $sandbox)
    $tool = "$sandbox\scripts\Get-JmrDevelopmentInventory.ps1"
    $ready = 's-' + ('1' * 32)
    $open = 'b-' + ('2' * 32)
    $experiment = 'e-' + ('3' * 32)
    $queue = "$sandbox\.local\jmr-t"
    $task = "$sandbox\.local\alpha"
    $target = "$sandbox\outside"
    [void][IO.Directory]::CreateDirectory("$sandbox\scripts\phase0s")
    [void][IO.Directory]::CreateDirectory("$sandbox\scripts\workload")
    foreach ($file in 'Get-JmrDevelopmentInventory.ps1','phase0s\PackageCleanup.Support.ps1','workload\Workload.Cleanup.ps1') {
        [IO.File]::Copy("$repo\scripts\$file","$sandbox\scripts\$file")
    }
    [void][IO.Directory]::CreateDirectory($target)
    [IO.File]::WriteAllText("$target\private.txt",('x' * 1024))
    [void](New-Item -ItemType Junction -Path "$sandbox\.local" -Target $target)
    try {
        $r = & $tool -Scope Transient
        Assert-Inventory (!$r.Complete -and $r.Skipped -eq 1 -and !$r.Entries) 'Followed root link.'
    } finally { [IO.Directory]::Delete("$sandbox\.local") }

    [void][IO.Directory]::CreateDirectory("$task\obj\NativeWorldTextProbe")
    [IO.File]::WriteAllText("$task\obj\NativeWorldTextProbe\project.assets.json",'cache')
    [IO.File]::WriteAllText("$task\obj\NativeWorldTextProbe\stray.dll",'unknown')
    [IO.File]::WriteAllText("$task\result.log",'log')
    [IO.File]::WriteAllText("$sandbox\.local\private.txt",'t')
    foreach ($run in $ready,$open,$experiment) { [void][IO.Directory]::CreateDirectory("$queue\$run") }
    [IO.File]::WriteAllText("$queue\$ready.setup.ready",'opaque')
    [IO.File]::WriteAllText("$queue\$open\data",'open')
    # Force a directory lease failure without changing permissions. Other
    # roots should still report results instead of yielding a false zero.
    [IO.File]::WriteAllText("$sandbox\artifacts",'blocked')
    $r = & $tool
    Assert-Inventory (!$r.Complete -and !$r.BudgetExceeded -and $r.Unreadable -eq 1 -and
        $r.Files -eq 6 -and $r.LogicalBytes -eq 26) 'Dropped partial results or hid an invalid root.'
    [IO.File]::Delete("$sandbox\artifacts")
    [void][IO.Directory]::CreateDirectory("$sandbox\artifacts\beta")
    [IO.File]::WriteAllText("$sandbox\artifacts\beta\build-record.json",'record')
    $locked = [IO.File]::Open("$queue\$ready.setup.ready",'Open','Read','None')
    try {
        $r = & $tool
        Assert-Inventory ($r.Complete -and $r.Files -eq 7 -and $r.LogicalBytes -eq 32 -and
            $r.CacheBytes -eq 5 -and $r.EvidenceBytes -eq 15 -and $r.UnknownBytes -eq 12) 'Wrong totals.'
        Assert-Inventory ($r.Tasks.Count -eq 6 -and $r.Tasks.Task -cnotcontains 'private.txt') 'Leaked a loose filename.'
        foreach ($pair in @(@($ready,'ReadyMarker'),@($open,'Unregistered'),@($experiment,'Experiment'))) {
            $one = & $tool -Scope Transient -Task $pair[0]
            Assert-Inventory ($one.Complete -and $one.Tasks.Count -eq 1 -and
                $one.Tasks[0].State -ceq $pair[1]) 'Wrong transient selection or state.'
        }
    } finally { $locked.Dispose() }
    Assert-Inventory ([IO.File]::ReadAllText("$queue\$ready.setup.ready") -ceq 'opaque') 'Modified registration.'
    [void](New-Item -ItemType Junction -Path "$task\link" -Target $target)
    try {
        $r = & $tool -Scope Local -Task alpha
        Assert-Inventory (!$r.Complete -and $r.Skipped -eq 1 -and $r.LogicalBytes -eq 15 -and
            $r.Tasks.Count -eq 1) 'Followed nested link or traversed a sibling.'
        $r = & $tool -Scope Local -MaxEntries 1
        Assert-Inventory (!$r.Complete -and $r.BudgetExceeded -and $r.Entries -eq 1) 'Budget not enforced.'
    } finally { [IO.Directory]::Delete("$task\link") }
    foreach ($name in '..','..\outside','/outside','C:\','alpha*','alpha.','alpha:stream') {
        $rejected = $false
        try { $null = & $tool -Task $name } catch [Management.Automation.ParameterBindingException] { $rejected = $true }
        Assert-Inventory $rejected 'Accepted a nonliteral task selector.'
    }
    Assert-Inventory ([IO.File]::ReadAllText("$target\private.txt").Length -eq 1024) 'Changed the link target.'
    # Only this freshly created sandbox, after detaching both test links.
    if ([IO.Path]::GetDirectoryName($sandbox) -cne $local -or
        [IO.Path]::GetFileName($sandbox) -cnotmatch '^inventory-[a-f0-9]{32}\z') { throw 'Invalid fixture root.' }
    [IO.Directory]::Delete($sandbox,$true)
} finally { foreach ($lease in $leases) { $lease.Dispose() } }
Write-Host 'PASS development inventory (metadata only, bounded, no link traversal)'
