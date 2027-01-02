# A scratch run becomes eligible only after its last consumer succeeds. No
# search for old bin/obj folders, evidence references, or plausible timestamps.
. (Join-Path $PSScriptRoot 'PackageCleanup.Support.ps1')

function New-JmrTransientBuildRoot([string]$RepositoryRoot, [switch]$SetupChecks,
    [Collections.Generic.List[IDisposable]]$ExperimentLeases) {
    $ErrorActionPreference = 'Stop'
    Initialize-WorkloadCleanupLease
    $leases = [Collections.Generic.List[IDisposable]]::new()
    try {
        Enter-JmrCleanupDirectory -Root $RepositoryRoot -Path $RepositoryRoot -Leases $leases
        $path = $RepositoryRoot
        foreach ($child in '.local','jmr-t') {
            $path = [IO.Path]::Combine($path, $child)
            [void][IO.Directory]::CreateDirectory($path)
            $leases.Add([JueMingR.WorkloadDeleteLease]::new($path, $true, $false, $true))
        }
        # Short paths leave room for Framework MAX_PATH in Setup fixtures.
        # Experiments never issue .ready markers. Hand their caller the pinned
        # path directly so it remains the same private root through cleanup.
        $prefix = if ($null -ne $ExperimentLeases) { 'e-' } elseif ($SetupChecks) { 's-' } else { 'b-' }
        $run = [IO.Path]::Combine($path, $prefix + [guid]::NewGuid().ToString('N'))
        [void](New-Item -ItemType Directory -Path $run)
        $leases.Add([JueMingR.WorkloadDeleteLease]::new($run, $true, $false, $true))
        if ($null -ne $ExperimentLeases) {
            $ExperimentLeases.AddRange($leases)
            $leases.Clear()
        }
        return $run
    } finally { foreach ($lease in $leases) { $lease.Dispose() } }
}

function Get-JmrTransientSnapshot($RepositoryRoot, $BuildRoot, $Leases, $Files, [bool]$Removing, [string]$SetupDllHash) {
    $id = [IO.Path]::GetFileName($BuildRoot)
    $run = [JueMingR.WorkloadDeleteLease]::new($BuildRoot, $true, $false, $true)
    $Leases.Add($run)
    $rows = [Collections.Generic.List[string]]::new()
    $directories = [Collections.Generic.Queue[string]]::new()
    $directories.Enqueue('bin')
    $directories.Enqueue('obj')
    $installedHash = $null
    if ($id.StartsWith('s-')) {
        $refs = [IO.Path]::Combine($RepositoryRoot, 'external\TerrariaRefs')
        Enter-JmrCleanupDirectory -Root $RepositoryRoot -Path $refs -Leases $Leases
        $game = [JueMingR.WorkloadDeleteLease]::new([IO.Path]::Combine($refs,'Terraria.exe'), $false, $false, $true)
        $Leases.Add($game)
        $gameHash = $game.SHA256()
        # Only Fresh() cases in SetupServiceChecks / RuntimeCleanupChecks.
        # A new case keeps its files until explicitly included here.
        $fixtures = @(
            'configuration-reset','locked-preferences','non-file-recovery','partial-reset',
            'a-b-c','cli-link','cli-update','edited-config','expanded','interrupt-remove-runtime-member',
            'interrupt-replace-config','interrupt-verify-runtime-binding','interrupt-write-receipt',
            'late-worker','legacy-malformed-baseline','legacy-other-baseline','legacy','locked-expansion',
            'locked','lost-JueMingR.dll','lost-Terraria.exe.config','lost-before-first-check','make-a',
            'make-b','manual','mismatch-expansion','ordinary-file-check','pair-fresh','pair-locked',
            'pair-same-id','pair-unexpanded','partial','rename-race','running-test-owned-worker',
            'unknown-legacy','中文 新装'
        )
        # The CLI upgrade case has an authenticated installed copy. Keep that
        # anchor, as well as the original payload in the separate results folder.
        # UI-only checks have no such case and never retire any installed DLL.
        if ($SetupDllHash) {
            $cli = [IO.Path]::Combine($BuildRoot, 'targets\cli-update')
            Enter-JmrCleanupDirectory -Root $RepositoryRoot -Path $cli -Leases $Leases
            $installed = [JueMingR.WorkloadDeleteLease]::new([IO.Path]::Combine($cli,'JueMingR.dll'), $false, $false, $true)
            $Leases.Add($installed)
            $installedHash = $installed.SHA256()
            if (!$Removing -and $installedHash -cne $SetupDllHash) { throw 'Setup DLL identity mismatch.' }
            $rows.Add("anchor|$($installed.Identity)|$installedHash")
        }
        $directories.Enqueue('targets')
        foreach ($path in [IO.Directory]::GetDirectories($BuildRoot)) {
            $child = [IO.Path]::GetFileName($path)
            if ($child -cin @('cli target 中文','cli-target','linked-config','linked-runtime-target')) { $directories.Enqueue($child) }
        }
    }
    # Descend only after pinning each parent. In particular, Setup deliberately
    # creates junctions BELOW target fixtures; never inspect their contents.
    while ($directories.Count) {
        $relative = $directories.Dequeue()
        $path = [IO.Path]::Combine($BuildRoot, $relative.Replace('/','\'))
        $Leases.Add([JueMingR.WorkloadDeleteLease]::new($path, $true, $false, $true))
        $build = $relative -cmatch '^(bin|obj)(/|$)'
        if ($build -or $relative -ceq 'targets') {
            foreach ($directory in [IO.Directory]::GetDirectories($path)) {
                $child = [IO.Path]::GetFileName($directory)
                if ($child -cmatch '[. ]\z') { throw 'Ambiguous scratch directory.' }
                if (($relative -ceq 'targets' -and $child -cin $fixtures) -or "$relative/$child" -cmatch '^(bin|obj)/[A-Za-z0-9.]+(?:/x86)?(?:/(Debug|Release)(?:/net472)?)?\z') {
                    $directories.Enqueue("$relative/$child")
                }
            }
        }
        foreach ($file in [IO.Directory]::GetFiles($path)) {
            $name = [IO.Path]::GetFileName($file)
            $key = "$relative/$name"
            if ($build) {
                if (!(Test-JmrTransientBuildFile $key)) { continue }
            } elseif ($relative -ceq 'targets') { continue }
            elseif ($name -ceq 'JueMingR.dll' -and $installedHash -and $relative -cne 'targets/cli-update') { $expected = $installedHash }
            elseif ($name -ceq 'Terraria.exe') { $expected = $gameHash }
            else { continue }
            $lease = [JueMingR.WorkloadDeleteLease]::new($file, $false, $Removing, $true)
            $Leases.Add($lease)
            $hash = $lease.SHA256()
            if (!$build -and $hash -cne $expected) { continue }
            $Files.Add($lease)
            $rows.Add("$key|$($lease.Identity)|$hash")
        }
    }
    if (!$rows.Count) { throw 'No owned transient outputs.' }
    $rows.Sort([StringComparer]::Ordinal)
    return "JMR-Transient-1|$id|$($run.Identity)" + [char]10 + ($rows -join [char]10)
}

function Complete-JmrTransientBuild([string]$RepositoryRoot, [string]$BuildRoot, [string]$SetupDllHash) {
    $ErrorActionPreference = 'Stop'
    $leases = [Collections.Generic.List[IDisposable]]::new()
    try {
        Initialize-WorkloadCleanupLease
        $parent = [IO.Path]::Combine($RepositoryRoot, '.local\jmr-t')
        $id = [IO.Path]::GetFileName($BuildRoot)
        if ($id -cnotmatch '^[sb]-[0-9a-f]{32}\z' -or $BuildRoot -cne [IO.Path]::Combine($parent,$id)) { throw 'Not a transient build root.' }
        Enter-JmrCleanupDirectory -Root $RepositoryRoot -Path $parent -Leases $leases
        $files = [Collections.Generic.List[IDisposable]]::new()
        $snapshot = Get-JmrTransientSnapshot $RepositoryRoot $BuildRoot $leases $files $false $SetupDllHash
        $bytes = [Text.Encoding]::UTF8.GetBytes($snapshot)
        $suffix = if ($SetupDllHash) { '.setup.ready' } else { '.ready' }
        $stream = [IO.File]::Open($BuildRoot+$suffix, 'CreateNew', 'Write', 'None')
        try { $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    } catch { Write-Host "Transient output retained without registration: $($_.Exception.Message)" }
    finally { foreach ($lease in $leases) { $lease.Dispose() } }
}

function Invoke-JmrTransientBuildCleanup([string]$RepositoryRoot) {
    $ErrorActionPreference = 'Stop'
    $ancestors = [Collections.Generic.List[IDisposable]]::new()
    try {
        Initialize-WorkloadCleanupLease
        $parent = [IO.Path]::Combine($RepositoryRoot, '.local\jmr-t')
        Enter-JmrCleanupDirectory -Root $RepositoryRoot -Path $RepositoryRoot -Leases $ancestors
        foreach ($child in [IO.Path]::Combine($RepositoryRoot,'.local'),$parent) {
            if (![IO.Directory]::Exists($child)) { return }
            $ancestors.Add([JueMingR.WorkloadDeleteLease]::new($child,$true,$false,$true))
        }
        foreach ($marker in [IO.Directory]::GetFiles($parent,'*.ready')) {
            $name = [IO.Path]::GetFileName($marker)
            if ($name -cnotmatch '^([sb]-[0-9a-f]{32})(?:\.setup)?\.ready\z') { continue }
            $run = [IO.Path]::Combine($parent,$Matches[1])
            $leases = [Collections.Generic.List[IDisposable]]::new()
            $files = [Collections.Generic.List[IDisposable]]::new()
            try {
                # Never interpret the marker as paths or instructions. Rebuild
                # the entire snapshot under delete leases before the first write.
                $ready = [JueMingR.WorkloadDeleteLease]::new($marker,$false,$true, $true)
                $leases.Add($ready)
                $mode = if ($name.EndsWith('.setup.ready')) { 'verify-anchor' } else { '' }
                $snapshot = Get-JmrTransientSnapshot $RepositoryRoot $run $leases $files $true $mode
                $digest = [Security.Cryptography.SHA256]::Create()
                try { $hash = [BitConverter]::ToString($digest.ComputeHash([Text.Encoding]::UTF8.GetBytes($snapshot))).Replace('-','') }
                finally { $digest.Dispose() }
                if ($ready.SHA256() -cne $hash) { throw 'Transient contents changed.' }
                foreach ($file in $files) { $file.DeleteOwnedObject() }
                $ready.DeleteOwnedObject()
                Write-Host "Collected $($files.Count) transient files from $name"
            } catch { Write-Host "Transient cleanup incomplete for $name - $($_.Exception.Message)" }
            finally { foreach ($lease in $leases) { $lease.Dispose() } }
        }
    } catch { Write-Host "Transient cleanup skipped: $($_.Exception.Message)" }
    finally { foreach ($lease in $ancestors) { $lease.Dispose() } }
}
