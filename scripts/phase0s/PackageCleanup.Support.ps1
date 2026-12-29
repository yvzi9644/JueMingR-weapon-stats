# No path-recursive deletion. Pin every ancestor before inspecting children.
. (Join-Path $PSScriptRoot '../workload/Workload.Cleanup.ps1')

function Enter-JmrCleanupDirectory {
    param([string]$Root, [string]$Path, [Collections.Generic.List[IDisposable]]$Leases)
    $root = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $path = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    if ($root -notmatch '^[a-z]:\\' -or ($path -ine $root -and
        !$path.StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase))) {
        throw 'Cleanup path outside local root.'
    }
    $current = [IO.Path]::GetPathRoot($path)
    $Leases.Add([JueMingR.WorkloadDeleteLease]::new($current,$true,$false))
    foreach ($part in $path.Substring($current.Length).Split('\')) {
        if (!$part -or $part -match '[:*?]|[. ]$') { throw 'Invalid cleanup path.' }
        $current = [IO.Path]::Combine($current,$part)
        $Leases.Add([JueMingR.WorkloadDeleteLease]::new($current,$true,$false))
    }
}

function Test-JmrTransientBuildFile([string]$RelativePath) {
    # Directory.Build.props and our net472 projects. A suffix alone cannot
    # distinguish a compiler output from a note, log or independent fixture.
    if ($RelativePath -cnotmatch '^(bin|obj)/(JueMingR\.(?:Bootstrap|Features|Infrastructure|Platform|PredictionWorker|Setup|TerrariaHost|ArchitectureTests)|NativeWorldTextProbe|SetupServiceChecks|TwoFileColdStart|Phase0SFixtureTerraria)/(?:(?:x86/)?(?:Debug|Release)/net472/)?([^/\\:]+)\z') { return $false }
    $tree = $Matches[1]
    $project = $Matches[2]
    $name = $Matches[3]
    $escaped = [regex]::Escape($project)
    if ($RelativePath -ceq "$tree/$project/$name") {
        return $tree -ceq 'obj' -and ($name -cin @('project.assets.json','project.nuget.cache') -or
            $name -cmatch "^$escaped\.csproj\.nuget\.(?:dgspec\.json|g\.props|g\.targets)\z")
    }
    $assembly = switch ($project) {
        'JueMingR.Bootstrap' { 'JueMingR' }
        'TwoFileColdStart' { 'ColdStartDriver' }
        'Phase0SFixtureTerraria' { 'Terraria' }
        default { $project }
    }
    if ($name -ceq "$assembly.pdb") { return $true }
    if ($project -cin @('JueMingR.Bootstrap','JueMingR.Platform','JueMingR.Features','JueMingR.Infrastructure','JueMingR.TerrariaHost')) {
        if ($name -ceq "$assembly.dll") { return $true }
    } elseif ($name -ceq "$assembly.exe" -or ($tree -ceq 'bin' -and $name -ceq "$assembly.exe.config") -or
        ($tree -ceq 'obj' -and $name -ceq "$assembly.exe.withSupportedRuntime.config")) { return $true }
    if ($tree -ceq 'bin') {
        if ($project -cin @('JueMingR.Features','JueMingR.Infrastructure')) { return $name -cmatch '^JueMingR\.Platform\.(dll|pdb)\z' }
        return $project -cin @('JueMingR.TerrariaHost','JueMingR.ArchitectureTests','NativeWorldTextProbe') -and
            $name -cmatch '^JueMingR\.(Platform|Features|Infrastructure)\.(dll|pdb)\z'
    }
    return $name -ceq '.NETFramework,Version=v4.7.2.AssemblyAttributes.cs' -or
        $name -cmatch "^$escaped\.(?:AssemblyInfo\.cs|AssemblyInfoInputs\.cache|assets\.cache|GeneratedMSBuildEditorConfig\.editorconfig|csproj\.(?:AssemblyReference\.cache|CoreCompileInputs\.cache|FileListAbsolute\.txt))\z" -or
        ($project -ceq 'JueMingR.Setup' -and $name -ceq 'setup-payload.identity') -or
        ($project -ceq 'JueMingR.TerrariaHost' -and $name -cin @('PredictionBuildIdentity.g.cs','PredictionRuleIdentity.g.cs')) -or
        ($project -clike 'JueMingR.*' -and $name -cmatch '^JueMingR\.[0-9A-F]{8}\.Up2Date\z')
}

# Only SDK outputs from this Release graph, never an arbitrary tree supplied
# by a receipt. A new SDK layout is retained until explicitly recognised.
function Test-JmrPackageScratchFile([string]$Kind,[string]$Name) {
    if ($Kind -eq 'Package') {
        if ($Name -cmatch '^internal/(?:0Harmony\.dll|Harmony-2\.4\.2-LICENSE\.txt|THIRD-PARTY-NOTICES\.md|phase-0-s-runtime\.manifest|JueMingR\.(?:(?:Features|Infrastructure|Platform|TerrariaHost)\.dll|PredictionWorker\.exe(?:\.config)?))\z' -or
            $Name -cmatch '^bundle/(?:bundle\.index|payload\.zip|Terraria\.exe\.config)\z') { return $true }
        if ($Name.StartsWith('bundle/container-build/')) {
            $Name = $Name.Substring('bundle/container-build/'.Length)
            $Kind = 'Bootstrap'
        } elseif ($Name.StartsWith('setup/')) {
            $Name = $Name.Substring(6)
            $Kind = 'Setup'
        } else { return $false }
    }
    if ($Name -cnotmatch '^(?:bin|obj)/JueMingR\.([a-zA-Z]+)/(?:x86/Release/net472/)?[^/]+\z') { return $false }
    if ($Kind -eq 'Runtime') {
        if ($Matches[1] -cnotin @('Platform','Infrastructure','Features','PredictionWorker','TerrariaHost')) { return $false }
    } elseif ($Kind -cne $Matches[1]) { return $false }
    return Test-JmrTransientBuildFile -RelativePath $Name
}

function Get-JmrPackageScratchSnapshot {
    param($Root, $Path, [ValidateSet('Package','Setup','Runtime')]$Kind, $Leases, [bool]$Removing)
    Enter-JmrCleanupDirectory -Root $Root -Path $Path -Leases $Leases
    $rows = [Collections.Generic.List[string]]::new()
    $rows.Add("$Kind|$($Leases[$Leases.Count-1].Identity)")
    $files = @{}
    $dirs = [Collections.Generic.Stack[IDisposable]]::new()
    $queue = [Collections.Generic.Queue[string]]::new()
    if ($Kind -eq 'Package') {
        foreach ($name in @('internal','bundle','setup')) { $queue.Enqueue($name) }
    } else {
        $queue.Enqueue('bin')
        $queue.Enqueue('obj')
    }
    if ($Kind -eq 'Runtime') {
        # Get-ManualTestRelease opens this file with FileShare.Read. A delete
        # lease conflicts with a live consumer. The receipt itself is retained.
        $record = [JueMingR.WorkloadDeleteLease]::new("$Path\build-record.json",$false,$Removing,$true)
        $Leases.Add($record)
        if ([IO.Directory]::GetFileSystemEntries($Path).Count -ne 3) { throw 'Unexpected runtime cache entry.' }
        $recordHash = $record.SHA256()
        $rows.Add("record|$($record.Identity)|$recordHash")
    } else {
        $recordHash = $null
    }
    while ($queue.Count) {
        $relative = $queue.Dequeue()
        $dir = [IO.Path]::Combine($Path,$relative.Replace('/','\'))
        $lease = [JueMingR.WorkloadDeleteLease]::new($dir,$true,$Removing,$true)
        $Leases.Add($lease)
        $dirs.Push($lease)
        $rows.Add("$relative|$($lease.Identity)")
        $children = [IO.Directory]::GetFileSystemEntries($dir)
        if (!$children.Count) { throw "Empty scratch directory $relative" }
        foreach ($child in $children) {
            $key = "$relative/$([IO.Path]::GetFileName($child))"
            if ($key -cmatch '^(?:bundle/container-build|(?:(?:bundle/container-build|setup)/)?(?:bin|obj)(?:/JueMingR\.[a-zA-Z]+(?:/x86(?:/Release(?:/net472)?)?)?)?)\z') {
                $queue.Enqueue($key)
                continue
            }
            if (!(Test-JmrPackageScratchFile $Kind $key)) { throw "Unknown scratch entry $key" }
            $file = [JueMingR.WorkloadDeleteLease]::new($child,$false,$Removing,$true)
            $Leases.Add($file)
            $hash = $file.SHA256()
            $files.Add($key,@{lease=$file;hash=$hash})
            $rows.Add("$key|$($file.Identity)|$hash")
        }
    }
    $rows.Sort([StringComparer]::Ordinal)
    $stream = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes(($rows -join [char]10)))
    try { $digest = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
    return @{digest=$digest; files=$files; dirs=$dirs; recordHash=$recordHash}
}

function Remove-JmrPackageScratch($Snapshot, $Digest, $Stats) {
    if (!$Digest -or $Snapshot.digest -cne $Digest) { throw 'Scratch identity or contents changed.' }
    # All members have been checked and remain pinned. A late arrival cannot
    # become a deletion target, even when it prevents removal of a directory.
    foreach ($item in $Snapshot.files.Values) {
        $item.lease.DeleteOwnedObject()
        $item.lease.Dispose()
        $Stats.files++
        $Stats.bytes += $item.lease.Length
    }
    foreach ($dir in $Snapshot.dirs) { $dir.DeleteOwnedObject(); $dir.Dispose() }
}

function New-JmrPackageCleanupPlan {
    param($Root, $Stage, $Output, $Package, $Runtime)
    $leases = [Collections.Generic.List[IDisposable]]::new()
    try {
        Initialize-WorkloadCleanupLease
        $root = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        if (!$Output.StartsWith("$root\outputs\",[StringComparison]::OrdinalIgnoreCase) -and
            !$Output.StartsWith("$root\artifacts\",[StringComparison]::OrdinalIgnoreCase)) { throw 'External output.' }
        $kind = if ($Stage -ine $Output) { 'Package' } else { 'Setup' }
        $scratch = Get-JmrPackageScratchSnapshot $Root "$Stage\.build" $kind $leases $false
        $prefix = ''
        if ($kind -eq 'Package') {
            $prefix = 'setup/'
            foreach ($member in $Package.bundle.members) {
                if ($scratch.files["internal/$($member.path)"].hash -cne $member.sha256) { throw 'Staging payload changed.' }
            }
        }
        if ($scratch.files[$prefix+'bin/JueMingR.Setup/x86/Release/net472/JueMingR.Setup.exe'].hash -cne $Package.setup.sha256) {
            throw 'Staging installer changed.'
        }
        $plan = @{root=$root; output=$Output; kind=$kind; digest=$scratch.digest; runtime=$null; marker=$null}
        if ($Runtime) {
            $plan.runtime = $Runtime.root
            if (!$Runtime.reused) {
                $cache = Get-JmrPackageScratchSnapshot $Root $Runtime.root 'Runtime' $leases $false
                if ($cache.recordHash -cne $Package.sourceBuildRecordSha256) { throw 'Runtime receipt changed.' }
                foreach ($member in $Runtime.outputs) {
                    if ($cache.files[$member.path].hash -cne $member.sha256) { throw 'Runtime output changed.' }
                }
                $plan.marker = $cache.digest
            }
        }
        return $plan
    } finally { foreach ($lease in $leases) { $lease.Dispose() } }
}

function Invoke-JmrManualCacheRotation($Plan,$Stats) {
    $base = [IO.Path]::Combine($Plan.root,'artifacts\build\ManualTest')
    $ancestors = [Collections.Generic.List[IDisposable]]::new()
    try {
        Enter-JmrCleanupDirectory -Root $Plan.root -Path $base -Leases $ancestors
        # Only a freshly compiled and successfully promoted manual package
        # authorises future rotation. Never adopt an older cache on reuse.
        $keep = @{}
        if ($Plan.runtime) {
            $suffix = $Plan.runtime.Substring($base.Length)
            if ($Plan.runtime -ine ($base + $suffix) -or $suffix -cnotmatch '^\\([A-F0-9]{24})\\([a-f0-9]{32})\z') {
                throw 'Unexpected runtime cache path.'
            }
            $keep[$Matches[1]] = $true
            if ($Plan.marker) {
                $stamp = [DateTime]::UtcNow.Ticks
                $path = "$base\$stamp-$($Matches[1])-$($Matches[2]).jmr-ready"
                $bytes = [Text.Encoding]::ASCII.GetBytes($Plan.marker)
                $stream = [IO.File]::Open($path,'CreateNew','Write','None')
                try { $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
            }
        }
        $markers = [IO.Directory]::GetFiles($base,'*.jmr-ready')
        [Array]::Sort($markers,[StringComparer]::Ordinal)
        [Array]::Reverse($markers)
        foreach ($path in $markers) {
            $name = [IO.Path]::GetFileName($path)
            if ($name -cnotmatch '^[0-9]{18,19}-([A-F0-9]{24})-([a-f0-9]{32})\.jmr-ready\z') { continue }
            $fingerprint = $Matches[1]
            $run = "$base\$fingerprint\$($Matches[2])"
            if ($run -ieq $Plan.runtime) { continue }
            $leases = [Collections.Generic.List[IDisposable]]::new()
            try {
                $marker = [JueMingR.WorkloadDeleteLease]::new($path,$false,$true,$true)
                $leases.Add($marker)
                if ($marker.Length -ne 64) { throw 'Invalid registration.' }
                $snapshot = Get-JmrPackageScratchSnapshot $Plan.root $run 'Runtime' $leases $true
                if ($snapshot.digest -cne $marker.ReadText()) { throw 'Changed runtime cache.' }
                if (!$keep.ContainsKey($fingerprint) -and $keep.Count -lt 3) {
                    $keep[$fingerprint] = $true
                    continue
                }
                Remove-JmrPackageScratch $snapshot $marker.ReadText() $Stats
                $marker.DeleteOwnedObject()
                $Stats.retired++
            } catch { Write-Host "Manual cache retained or partial ($name): $($_.Exception.Message)" }
            finally { foreach ($lease in $leases) { $lease.Dispose() } }
        }
    } finally { foreach ($lease in $ancestors) { $lease.Dispose() } }
}

function Invoke-JmrPackageCleanup($Plan) {
    $ErrorActionPreference = 'Stop'
    $stats = @{files=0;bytes=0L;retired=0}
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $leases = [Collections.Generic.List[IDisposable]]::new()
    try {
        $snapshot = Get-JmrPackageScratchSnapshot $Plan.root "$($Plan.output)\.build" $Plan.kind $leases $true
        Remove-JmrPackageScratch $snapshot $Plan.digest $stats
    } catch { Write-Host "Package scratch retained or partial: $($_.Exception.Message)" }
    finally { foreach ($lease in $leases) { $lease.Dispose() } }
    try { Invoke-JmrManualCacheRotation $Plan $stats }
    catch { Write-Host "Manual cache rotation skipped: $($_.Exception.Message)" }
    try { Invoke-JmrTransientBuildCleanup -RepositoryRoot $Plan.root }
    catch { Write-Host "Transient cleanup skipped: $($_.Exception.Message)" }
    Write-Host "Package cleanup: $($stats.files) package/cache files, $($stats.bytes) bytes, $($stats.retired) retired caches; $($timer.ElapsedMilliseconds) ms after verification."
}
