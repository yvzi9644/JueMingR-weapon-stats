# One set of trusted synchronous inputs, one build. Callbacks must wait for
# their children, check each command and throw on failure. Use the supplied
# work/log directories only for the current batch, never a previous batch.
# Keep tags non-sensitive and retain the console mapping. This is a boundary
# check between steps, not a quota on a running process or a security sandbox.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string[]]$Tag,
    [Parameter(Mandatory)][long]$PrepareBytes,
    [Parameter(Mandatory)][long]$BatchBytes,
    [Parameter(Mandatory)][long]$MaxBytes,
    [Parameter(Mandatory)][long]$MinFreeBytes,
    [Parameter(Mandatory)][scriptblock]$Prepare,
    [Parameter(Mandatory)][scriptblock]$Consume,
    [string[]]$ScratchFiles = @()
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
. (Join-Path $PSScriptRoot 'phase0s/TransientBuildCleanup.ps1')
. (Join-Path $PSScriptRoot 'workload/DevelopmentEnvironment.ps1')

function Assert-JmrExperimentBudget([decimal]$Used, [decimal]$Next) {
    $free = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($repositoryRoot)).AvailableFreeSpace
    Write-Host "Experiment bytes: used=$Used projectedGrowth=$Next limit=$MaxBytes free=$free reserve=$MinFreeBytes"
    if ($Used + $Next -gt $MaxBytes -or $free - $Next -lt $MinFreeBytes) {
        throw 'Experiment disk budget exceeded.'
    }
}

function New-JmrExperimentDirectory([string]$Name) {
    $path = [IO.Path]::Combine($run,$Name)
    [void](New-Item -ItemType Directory -Path $path)
    $pin = [JueMingR.WorkloadDeleteLease]::new($path,$true,$false,$true)
    $pins.Add($pin)
    $prepared[$path] = $pin.Identity
    return $path
}

function Invoke-JmrExperimentStep([scriptblock]$Step,[object[]]$StepArguments) {
    # Native commands update the global automatic variable, not a local
    # shadow. A PowerShell-only callback must not inherit a stale failure.
    # Reapply process protection and observe persistent PATH before handing
    # off to another callback, even when the previous one changed its host.
    Invoke-JmrDevelopmentCommand -Action {
        $global:LASTEXITCODE = 0
        $PSNativeCommandUseErrorActionPreference = $true
        & $Step @StepArguments
        if (!$? -or $global:LASTEXITCODE -ne 0) { throw "Experiment step failed (exit $global:LASTEXITCODE)." }
    }
}

function Assert-JmrExperimentLayout {
    # Pinned build members cannot be replaced, but a consumer could still add
    # a file beside them. Check names only, never reacquire all build handles.
    foreach ($directory in $fixedDirectories) {
        foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($directory)) {
            if (!$prepared.ContainsKey($path)) { throw "Prepared output changed: $path" }
        }
    }
}

function Measure-JmrExperiment([string[]]$Directories,[switch]$Freeze) {
    # The caller pins the supplied roots. Keep parents pinned during descent.
    # Only prepared bin/obj members need to stay locked between batches.
    $scan = [Collections.Generic.List[IDisposable]]::new()
    $queue = [Collections.Generic.Queue[string]]::new()
    foreach ($directory in $Directories) { $queue.Enqueue($directory) }
    $bytes = 0L
    $hasBinary = $false
    try {
        while ($queue.Count) {
            $directory = $queue.Dequeue()
            foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($directory)) {
                if ($path -match '[. ]\z') { throw 'Ambiguous experiment path.' }
                $key = $path.Substring($run.Length + 1).Replace('\','/')
                $build = $key -match '^(bin|obj)(/|$)'
                $isDirectory = ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::Directory) -ne 0
                $lease = [JueMingR.WorkloadDeleteLease]::new($path,$isDirectory,$false,$true)
                if ($isDirectory) {
                    $queue.Enqueue($path)
                    if ($build -and $Freeze) { $fixedDirectories.Add($path) }
                } else {
                    $measurement.Files++
                    $bytes += $lease.Length
                }
                if ($build -and $Freeze) { $pins.Add($lease) }
                elseif ($isDirectory) { $scan.Add($lease) }
                else { $lease.Dispose() }
                if ($build -or $directory -ceq $run) {
                    if ($Freeze) { $prepared[$path] = $lease.Identity }
                    elseif ($prepared[$path] -cne $lease.Identity) { throw "Prepared output changed: $key" }
                }
                if ($Freeze -and $build -and !$isDirectory -and (Test-JmrTransientBuildFile $key)) {
                    $owned.Add($path,@{ Lease=$lease; Hash=$lease.SHA256() })
                    if ($key -cmatch '^bin/.+\.(exe|dll)\z' -and $lease.Length) { $hasBinary = $true }
                }
            }
        }
        if ($Freeze -and !$hasBinary) { throw 'No recognised experiment binary in bin.' }
        return $bytes
    } finally { foreach ($lease in $scan) { $lease.Dispose() } }
}

function Invoke-JmrExperimentBatch([int]$Number,[string]$Label) {
    Write-Host "Experiment $runId batch=$Number tag=$(ConvertTo-Json -Compress -InputObject $Label)"
    $work = New-JmrExperimentDirectory "work-$Number"
    $logs = New-JmrExperimentDirectory "logs-$Number"
    $scratch = @{}
    foreach ($name in $ScratchFiles) {
        $path = [IO.Path]::Combine($work,$name)
        # Overlap the two handles. Allow in-place writes but never leave a
        # gap for delete/rename between creation and the end of the batch.
        $created = [IO.File]::Open($path,'CreateNew','Write','ReadWrite')
        try {
            $pin = [IO.File]::Open($path,'Open','Read','ReadWrite')
            $pins.Add($pin)
        } finally { $created.Dispose() }
        $original = [JueMingR.WorkloadDeleteLease]::new($path,$false,$false,$true)
        try {
            if ($original.Length) { throw 'Unexpected initial scratch file.' }
            $scratch.Add($path,@{ Pin=$pin; Identity=$original.Identity.Substring(0,40) })
        } finally { $original.Dispose() }
    }
    Invoke-JmrExperimentStep $Consume @($run,$work,$logs,$Label)
    Assert-JmrExperimentLayout
    $measurement.Bytes += Measure-JmrExperiment @($work,$logs)
    foreach ($path in $scratch.Keys) {
        $lease = [JueMingR.WorkloadDeleteLease]::new($path,$false,$false,$true)
        $pins.Add($lease)
        # Volume, file index and creation time must match. Only the final
        # write time in WorkloadDeleteLease.Identity may change during use.
        if ($lease.Identity.Substring(0,40) -cne $scratch[$path].Identity) { throw 'Replaced experiment scratch file.' }
        $scratch[$path].Pin.Dispose()
        $owned.Add($path,@{ Lease=$lease; Hash=$lease.SHA256() })
    }
}

$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ($PrepareBytes -le 0 -or $BatchBytes -le 0 -or $MaxBytes -le 0 -or $MinFreeBytes -le 0) {
    throw 'All experiment budget values must be positive byte counts.'
}
foreach ($name in $ScratchFiles) {
    if ($name -cnotmatch '^[A-Za-z0-9_-]+\.tmp\z' -or $name -match '^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\.') {
        throw 'Scratch files must be simple, non-device .tmp names.'
    }
}
Assert-JmrExperimentBudget 0 ([decimal]$PrepareBytes + [decimal]$BatchBytes * $Tag.Count)
$pins = [Collections.Generic.List[IDisposable]]::new()
$prepared = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$fixedDirectories = [Collections.Generic.List[string]]::new()
$measurement = @{ Files=0L; Bytes=0L }
$owned = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
try {
    $run = New-JmrTransientBuildRoot -RepositoryRoot $repositoryRoot -ExperimentLeases $pins
    $runId = [IO.Path]::GetFileName($run)
    $fixedDirectories.Add($run)
    Write-Host "Experiment $runId prepare root=$run"
    Invoke-JmrExperimentStep $Prepare @($run,(New-JmrExperimentDirectory 'logs-0'))
    $measurement.Bytes = Measure-JmrExperiment $run -Freeze
    for ($i = 0; $i -lt $Tag.Count; $i++) {
        Assert-JmrExperimentBudget $measurement.Bytes $BatchBytes
        Invoke-JmrExperimentBatch ($i + 1) $Tag[$i]
    }
    # Charge closed batches once. Reconcile the whole run before cleanup to
    # catch late growth, links and other violations of the write boundary.
    $actual = Measure-JmrExperiment $run
    Write-Verbose "Experiment measured files=$($measurement.Files)"
    Assert-JmrExperimentBudget $actual 0
    if ($actual -ne $measurement.Bytes) { throw 'Experiment size changed outside the current batch.' }

    # No external receipt can grant deletion. Only after every callback and
    # environment check succeeded, reacquire the exact in-memory set under
    # delete handles. Validate the complete set before deleting the first file.
    $deletions = [Collections.Generic.List[IDisposable]]::new()
    foreach ($path in $owned.Keys) {
        $item = $owned[$path]
        $item.Lease.Dispose()
        $lease = [JueMingR.WorkloadDeleteLease]::new($path,$false,$true,$true)
        $pins.Add($lease)
        if ($lease.Identity -cne $item.Lease.Identity -or $lease.SHA256() -cne $item.Hash) {
            throw "Experiment file changed: $path"
        }
        $deletions.Add($lease)
    }
    foreach ($lease in $deletions) { $lease.DeleteOwnedObject() }
    Write-Host "Collected $($deletions.Count) experiment files. Logs retained in $run"
} finally { foreach ($pin in $pins) { $pin.Dispose() } }
