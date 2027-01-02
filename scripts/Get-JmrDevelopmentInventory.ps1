# Windows, metadata only. No package, registration or cleanup operations.
# $r = & ./scripts/Get-JmrDevelopmentInventory.ps1 -Scope Local -Task example
# $r.Tasks | Sort-Object LogicalBytes -Descending | Select-Object -First 10
[CmdletBinding()]
param(
    [ValidateSet('All','Local','Artifacts','Transient')][string]$Scope = 'All',
    [ValidateScript({ $_ -and $_ -notmatch '[\\/:*?"<>|\x00-\x1f]|[. ]\z' })][string]$Task,
    [ValidateRange(1,2147483647)][int]$MaxEntries = 50000
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
. (Join-Path $PSScriptRoot 'phase0s/PackageCleanup.Support.ps1')
Initialize-WorkloadCleanupLease

$rows = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$transient = @{ Complete=$false; Runs=@{}; Markers=@{} }
$report = [pscustomobject]@{
    Complete=$false; BudgetExceeded=$false; Entries=0; Files=0; LogicalBytes=0L
    EvidenceBytes=0L; CacheBytes=0L; UnknownBytes=0L; Skipped=0; Unreadable=0; Tasks=@()
}
function Get-InventoryRow($Area, $Name) {
    $key = "$Area/$Name"
    if (!$rows.ContainsKey($key)) {
        $rows[$key] = [pscustomobject]@{
            Scope=$Area; Task=$Name; State='Unknown'; Files=0; LogicalBytes=0L
            EvidenceBytes=0L; CacheBytes=0L; UnknownBytes=0L; Skipped=0; Unreadable=0
        }
    }
    return $rows[$key]
}

function Measure-InventoryDirectory([IO.DirectoryInfo]$Directory, $Area, $Owner, [int]$Depth) {
    $lease = $null
    $iterator = $null
    try {
        # Keep the entire descent pinned. A stale directory entry alone cannot
        # rule out substitution by a junction before we open the next level.
        $lease = [JueMingR.WorkloadDeleteLease]::new($Directory.FullName,$true,$false)
        $iterator = $Directory.EnumerateFileSystemInfos().GetEnumerator()
        while ($iterator.MoveNext()) {
            if ($report.Entries -ge $MaxEntries) { $report.BudgetExceeded = $true; return }
            $report.Entries++
            $entry = $iterator.Current
            $name = $entry.Name
            $folder = $entry -is [IO.DirectoryInfo]
            $row = $Owner
            $marker = $false
            if (!$Owner) {
                # Compare names from this one directory. Never build a path
                # from a selector or a registration file's contents.
                if ($Area -eq 'Local' -and $name -ceq 'jmr-t' -and $folder) {
                    if ($Scope -ne 'Transient' -and $Task -and ![string]::Equals($Task,$name,[StringComparison]::Ordinal)) { continue }
                    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                        (Get-InventoryRow Transient '.').Skipped++
                    } else { Measure-InventoryDirectory $entry Transient $null 0 }
                    if ($report.BudgetExceeded) { return }
                    continue
                }
                if ($Area -eq 'Local' -and $Scope -eq 'Transient') { continue }
                $id = if ($folder) { $name } else { '.' }
                if ($Area -eq 'Transient' -and !$folder -and
                    $name -cmatch '^([sb]-[0-9a-f]{32})(?:\.setup)?\.ready\z') {
                    $marker = $true
                    $id = $Matches[1]
                }
                if ($Task -and !($Area -eq 'Transient' -and $Scope -ne 'Transient') -and
                    ![string]::Equals($Task,$id,[StringComparison]::Ordinal)) { continue }
                $row = Get-InventoryRow $Area $id
            }
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                $name -match '[. ]\z' -or ($folder -and $Depth -ge 64)) {
                $row.Skipped++
                continue
            }
            if ($folder) {
                if (!$Owner -and $Area -eq 'Transient') {
                    if ($name -cmatch '^[sb]-[0-9a-f]{32}\z') { $transient.Runs[$name] = $true }
                    elseif ($name -cmatch '^e-[0-9a-f]{32}\z') { $row.State = 'Experiment' }
                }
                Measure-InventoryDirectory $entry $Area $row ($Depth + 1)
                if ($report.BudgetExceeded) { return }
                continue
            }
            # FileInfo from a directory enumeration carries the default stream
            # length. Hard links count per name. These are layout hints only,
            # never a claim about physical space, ownership or deletability.
            $size = $entry.Length
            $row.Files++
            $row.LogicalBytes += $size
            if ($marker) {
                $transient.Markers[$id] = $true
                $row.EvidenceBytes += $size
            } elseif ($name -match '(\.log|(?:^|[-.])(?:build-record|receipt|evidence)\.json)\z' -or
                $entry.FullName -match '\\artifacts\\build\\(?:workload-checkpoints|evidence-artifacts)\\') {
                $row.EvidenceBytes += $size
            } elseif ($entry.FullName -cmatch '\\((?:bin|obj)\\[^\\]+\\(?:(?:x86\\)?(?:Debug|Release)\\net472\\)?[^\\]+)\z' -and
                (Test-JmrTransientBuildFile ($Matches[1].Replace('\','/')))) {
                $row.CacheBytes += $size
            } else { $row.UnknownBytes += $size }
        }
        if (!$Owner -and $Area -eq 'Transient') { $transient.Complete = $true }
    } catch [IO.IOException], [UnauthorizedAccessException], [ComponentModel.Win32Exception], [InvalidOperationException] {
        if (!$Owner) { $Owner = Get-InventoryRow $Area '.' }
        $Owner.Unreadable++
    } finally {
        if ($null -ne $iterator) { $iterator.Dispose() }
        if ($null -ne $lease) { $lease.Dispose() }
    }
}

$repo = [IO.Path]::GetDirectoryName($PSScriptRoot)
$ancestors = [Collections.Generic.List[IDisposable]]::new()
try {
    Enter-JmrCleanupDirectory -Root $repo -Path $repo -Leases $ancestors
    foreach ($area in 'Local','Artifacts') {
        if ($Scope -ne 'All' -and $Scope -ne $area -and !($area -eq 'Local' -and $Scope -eq 'Transient')) { continue }
        $leaf = if ($area -eq 'Local') { '.local' } else { 'artifacts' }
        $path = [IO.Path]::Combine($repo,$leaf)
        try {
            if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) {
                (Get-InventoryRow $area '.').Skipped++
                continue
            }
        } catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] { continue }
        catch [IO.IOException], [UnauthorizedAccessException] { (Get-InventoryRow $area '.').Unreadable++; continue }
        Measure-InventoryDirectory ([IO.DirectoryInfo]::new($path)) $area $null 0
        if ($report.BudgetExceeded) { break }
    }
} finally { foreach ($lease in $ancestors) { $lease.Dispose() } }

$report.Tasks = @($rows.Values)
foreach ($row in $report.Tasks) {
    # A marker can sort before or after the run. Never infer its absence
    # from a truncated listing, nor interruption from a missing marker.
    if ($row.Scope -eq 'Transient' -and $row.Task -cmatch '^[sb]-[0-9a-f]{32}\z') {
        $id = $row.Task
        if ($transient.Markers[$id] -and $transient.Runs[$id]) { $row.State = 'ReadyMarker' }
        elseif ($transient.Complete -and $transient.Runs[$id]) { $row.State = 'Unregistered' }
        elseif ($transient.Complete -and $transient.Markers[$id]) { $row.State = 'MarkerOnly' }
    }
    foreach ($field in 'Files','LogicalBytes','EvidenceBytes','CacheBytes','UnknownBytes','Skipped','Unreadable') {
        $report.$field += $row.$field
    }
}
$report.Complete = !$report.BudgetExceeded -and !$report.Skipped -and !$report.Unreadable
$report
