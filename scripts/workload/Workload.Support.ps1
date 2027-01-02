. (Join-Path $PSScriptRoot 'DevelopmentEnvironment.ps1')
. (Join-Path $PSScriptRoot 'Workload.Definitions.ps1')
. (Join-Path $PSScriptRoot 'Workload.NativeContent.ps1')
. (Join-Path $PSScriptRoot 'Workload.ReadWindow.ps1')
. (Join-Path $PSScriptRoot 'Workload.Compilation.ps1')
. (Join-Path $PSScriptRoot 'Workload.NativeDispatch.ps1')
# Shared by the existing build and its thin CPU runner. No build/test recursion.
function Invoke-WorkloadGit {
    param([string] $Root, [string[]] $Arguments)
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = (Get-Command git.exe -ErrorAction Stop).Source
    # Direct Windows argv quoting; stderr warnings are not filenames, and UTF-8
    # paths must not depend on the Windows PowerShell console code page.
    $quoted = foreach ($argument in (@('-C', $Root, '-c', 'core.quotepath=false') + $Arguments)) {
        '"' + [regex]::Replace([regex]::Replace($argument, '(\\*)"', '$1$1\"'), '(\\+)$', '$1$1') + '"'
    }
    $start.Arguments = $quoted -join ' '; $start.UseShellExecute = $false; $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    $process = New-Object Diagnostics.Process; $process.StartInfo = $start
    try {
        [void]$process.Start(); $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit(); $result = $stdout.GetAwaiter().GetResult(); $errorText = $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw ('Git input query failed: ' + $errorText) }
        # Explicit string[] keeps Framework and modern .NET Split overload binding identical.
        return $result.Split([string[]]@("`r`n", "`n"), [StringSplitOptions]::RemoveEmptyEntries)
    } finally { $process.Dispose() }
}
function Get-WorkloadIdentity {
    param([string] $Root)
    $paths = @(Invoke-WorkloadGit $Root @('ls-files', '--cached', '--others', '--exclude-standard') | Sort-Object -Unique)
    if ($paths.Count -eq 0) { throw 'No source inputs.' }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $rows = foreach ($path in $paths) {
            $file = Join-Path $Root $path
            $hash = if ([IO.File]::Exists($file)) { (Get-WorkloadFileHash -LiteralPath $file -Algorithm SHA256).Hash } else { 'MISSING' }
            [string]$path + ':' + $hash
        }
        $bytes = [Text.Encoding]::UTF8.GetBytes(($rows -join "`n"))
        return [ordered]@{ commit = [string](Invoke-WorkloadGit $Root @('rev-parse', 'HEAD'));
            fingerprint = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', ''); inputCount = $paths.Count; inputs = @($rows) }
    } finally { $sha.Dispose() }
}
function Get-WorkloadChanges {
    param([string] $Root, [string] $Baseline)
    $resolved = $null; $reason = $null
    try {
        if ([string]::IsNullOrWhiteSpace($Baseline)) { $Baseline = [string](Invoke-WorkloadGit $Root @('merge-base', 'HEAD', 'origin/main')) }
        $resolved = [string](Invoke-WorkloadGit $Root @('rev-parse', '--verify', ($Baseline + '^{commit}')))
    } catch { $reason = 'No usable comparison baseline; classify task risks before delivery.' }
    $paths = @()
    if ($resolved) { $paths += @(Invoke-WorkloadGit $Root @('diff', '--name-only', '--no-renames', $resolved, 'HEAD', '--')) }
    # Separate index/worktree diffs retain changes that cancel each other in net HEAD diff.
    $paths += @(Invoke-WorkloadGit $Root @('diff', '--name-only', '--no-renames', '--cached', '--'))
    $paths += @(Invoke-WorkloadGit $Root @('diff', '--name-only', '--no-renames', '--'))
    $paths += @(Invoke-WorkloadGit $Root @('ls-files', '--others', '--exclude-standard'))
    return [ordered]@{ baseline = $resolved; paths = @($paths | Sort-Object -Unique); reason = $reason }
}
function Get-WorkloadRoute {
    param([string[]] $Paths)
    $groups = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    [void]$groups.Add('core')
    if ($Paths -contains '@full') {
        $Paths=@($Paths | Where-Object {$_ -cne '@full'})+@('src/JueMingR.TerrariaHost/Input/HostInputState.cs')
        foreach($group in @('legacy-worker','workload-tools','package-tools','input-boundary','llm-host')){[void]$groups.Add($group)}
    }
    $unknown = @()
    foreach ($path in $Paths) {
        $path=$path.Replace('\','/')
        if (Test-WorkloadNonExecutableInput $path) { continue }
        # TXT selection uses the worker's batch limit and the file adapters.
        # Keep their instrument routes as well as the shared picker checks.
        if($path -cin @('src/JueMingR.Features/Instruments/InstrumentLibraryWorker.cs',
                        'src/JueMingR.Infrastructure/Instruments/WindowsInstrumentFileDialog.cs',
                        'src/JueMingR.Infrastructure/Instruments/InstrumentLibraryStorage.cs',
                        'src/JueMingR.Platform/Instruments/IInstrumentFileDialog.cs')){
            [void]$groups.Add('check:BlueprintDialogChecks')
        }
        # The companion's real-order native creator also uses Mouse/Point from
        # this grouped helper. Add that consumer without replacing its existing
        # UI/tool routes or the conservative explicit-graphics fallback.
        if($path -ceq 'tests/NativeWorldTextProbe/NativeToolsUiChecks.cs'){[void]$groups.Add('companion-host')}
        # These consumers use the shared Reset/Sample and Tile/Frame helpers,
        # but their own normal routes do not include tools-host.
        if($path -cin @('tests/NativeWorldTextProbe/NativeToolExecutionChecks.cs','tests/NativeWorldTextProbe/NativeToolsChecks.cs')){
            foreach($scope in @('BlueprintQualificationCpu','CompanionNavigationCpu','CompanionCountedMiningCpu','CompanionManualModelCpu')){[void]$groups.Add('check:native-'+$scope)}
        }
        # Recovery exercises cloud moves through the rename fixture's memory cloud.
        if($path -ceq 'tests/NativeWorldTextProbe/NativePlayerRenameChecks.cs'){[void]$groups.Add('check:native-RecoveryCpu')}
        # Cross-domain fixture calls supplement their existing groups. Shop
        # setup reaches the real coin faults and angler. Total/Bank are also
        # used by sale, reforge, supply and background automation checks.
        if($path -ceq 'tests/NativeWorldTextProbe/NativeProcessingFlowChecks.cs'){
            foreach($scope in @('CoinConsumersCpu','CoinDepositCpu','FishingAnglerContinuousCpu','FishingCpu')){[void]$groups.Add('check:native-'+$scope)}
        }
        if($path -ceq 'tests/NativeWorldTextProbe/NativeCoinChecks.cs'){
            foreach($scope in @('InventoryStackingCpu','ProcessingCpu','RuntimeFailureActiveCpu','CompanionSuppliesCpu','BackgroundCpu','F5AutomationCpu')){[void]$groups.Add('check:native-'+$scope)}
        }
        # Blueprint placement also drives the live zone editor. Keep the
        # companion routes without scheduling every blueprint family.
        if($path -cmatch '^src/JueMingR\.TerrariaHost/(F5/CompanionZone(Editor|Overlay|Toolbar)|Companions/CompanionZone(s|Draft|Map(\.Storage)?))\.cs$'){
            [void]$groups.Add('companion-zone-input')
        }
        # The same trajectory and swing geometry gate real AI item use.
        # Preserve the original player groups and include the AI consumer.
        if($path -cin @('src/JueMingR.TerrariaHost/Fishing/FishingChum.cs','src/JueMingR.TerrariaHost/Tools/NetGeometry.cs')){
            [void]$groups.Add('companion-host')
        }
        $leaves=@(Get-WorkloadPathChecks $path)
        if ($leaves.Count) {
            # Its explicit combat leaf must retain the existing worker plan,
            # including the Integration-dependent private-image check.
            if($path -ceq 'tests/NativeWorldTextProbe/NativeCombatWorkerAssetChecks.cs'){[void]$groups.Add('legacy-worker')}
            if(($leaves -join '|') -ceq 'workload-PackageVerification'){[void]$groups.Add('package-tools')}
            else{foreach($name in $leaves){[void]$groups.Add('check:'+$name)}}
            # Quick hosts the native composition itself. Its named specialist
            # consumers augment the shared route instead of shadowing it.
            if($path -cne 'tests/NativeWorldTextProbe/NativeQuickItemChecks.cs'){continue}
        }
        switch -Regex ($path) {
            '^src/JueMingR\.(Features|Infrastructure|Platform)/Llm/' { [void]$groups.Add('llm-host'); continue }
            '^src/[^/]+/Companions/|^src/JueMingR.TerrariaHost/F5/Companion|^tests/Companions/|^tests/NativeWorldTextProbe/NativeCompanion' { [void]$groups.Add('companion-host'); continue }
            # Deployment changes select package/tool consumers, not every game
            # feature. The production CLR/Setup mechanisms have explicit fixture
            # evidence; Host/Worker edits retain their own routes below. The
            # exact pair-repack/metadata tools must precede the phase0s catch-all.
            '^src/JueMingR.Bootstrap/|^src/JueMingR.Setup/|^tests/(TwoFileDistribution|TwoFileColdStart)/|^tests/Phase0S/Invoke-TwoFileColdStartChecks\.ps1$|^scripts/TwoFileBundle.Support\.ps1$|^scripts/build-setup-from-existing-pair\.ps1$|^scripts/distribution/|^scripts/phase0s/(Install-Phase0S|Restore-Phase0S|Phase0S.ScriptSupport|Start-InputDiagnostic|Read-TwoFilePackageMetadata)\.ps1$' { [void]$groups.Add('package-tools'); [void]$groups.Add('workload-tools'); continue }
            # The editor's native world gate is also consumed by the existing
            # held-item owners. A pure blueprint-view edit must retain those
            # direct automatic-consumer regressions, without all-group fallback.
            '^src/JueMingR.TerrariaHost/WorldGenPreview/|^tests/NativeWorldTextProbe/NativeWorldGenPreview' { [void]$groups.Add('worldgen-preview'); continue }
            '^src/JueMingR.TerrariaHost/Blueprint/(HostBlueprint|BlueprintHooks)\.cs$' { [void]$groups.Add('blueprint-host'); [void]$groups.Add('tools-host'); continue }
            '^src/[^/]+/Blueprint/|^src/JueMingR.TerrariaHost/F5/Blueprint[^/]*\.cs$|^tests/JueMingR.ArchitectureTests/Blueprint|^tests/NativeWorldTextProbe/NativeBlueprint' { [void]$groups.Add('blueprint-host'); continue }
            # Material identity shares the one browser catalog. Icon values
            # are now consumed by the browser and both blueprint view modes.
            '^src/JueMingR.TerrariaHost/ItemBrowser/(NativeItemCatalog|NativeMaterialPlacement|NativePlacementNames|HostItemKnowledge)\.cs$' { [void]$groups.Add('browser-host'); [void]$groups.Add('blueprint-host'); continue }
            '^src/JueMingR.TerrariaHost/Items/(PreparedItemIcons|ItemsRenderer)\.cs$' { [void]$groups.Add('storage-host'); [void]$groups.Add('browser-host'); [void]$groups.Add('blueprint-host'); [void]$groups.Add('companion-host'); continue }
            '^tests/Workload/BusinessAssertionProtocol\.cs$' { [void]$groups.Add('shared-host'); continue }
            # Shared graphics/asset fixture is consumed by the native host
            # scopes; its changes do not confer graphical execution evidence.
            '^tests/NativeWorldTextProbe/ProbeGraphics\.cs$' { [void]$groups.Add('shared-host'); continue }
            # The stage reader is loaded by build, package and original-ZIP
            # verification; retain both tool consumer groups when it changes.
            '^scripts/workload/(AimStage\.Development|DevelopmentCandidate|DevelopmentEnvironment|Workload\.Cleanup)\.ps1$' { [void]$groups.Add('workload-tools');[void]$groups.Add('package-tools');continue }
            '^scripts/(build-phase0s-validation-package|test-phase0s)\.ps1$|^scripts/phase0s/(ManualTestBuild\.Support|PackageCleanup\.Support|TransientBuildCleanup)\.ps1$|^tests/Phase0S/Invoke-PackageCleanupChecks\.ps1$' { [void]$groups.Add('workload-tools');[void]$groups.Add('package-tools');continue }
            '^scripts/workload/|^scripts/(build|test-workload-regressions|test-world-object-text)\.ps1$|^tests/Workload/' { [void]$groups.Add('workload-tools'); continue }
            # These capture/alignment/effect owners and their real Probe driver
            # are also consumed by the private Native Worker. Bind both sides
            # of the page/protocol change; default Rolling remains independent.
            '^src/JueMingR.TerrariaHost/Combat/Prediction/(SegmentedNpcPrediction|NativePlayerMotion|NativeActorContext|NativePredictionAlignment|NativeEffectBoundary|NativePortableStoolSnapshot|NativeParticleInitialization|PredictionWire|PredictionPipeProtocol)\.cs$|^src/JueMingR.TerrariaHost/Combat/NpcPredictionSource\.cs$|^src/JueMingR.Platform/Combat/|^tests/NativeWorldTextProbe/NativeCombatWorkerChecks\.cs$' { [void]$groups.Add('combat-host');[void]$groups.Add('legacy-worker');continue }
            '^src/JueMingR.PredictionWorker/|^src/JueMingR.TerrariaHost/Combat/Prediction/' { [void]$groups.Add('legacy-worker'); continue }
            '^tests/NativeWorldTextProbe/NativeCombat(Worker|Private|Snapshot|Production|History|Preparation|Legal|Dd2|EventBirth|TileManifest)' { [void]$groups.Add('legacy-worker'); continue }

            '^tests/NativeWorldTextProbe/NativeOuterInputBoundaryChecks\.cs$' { [void]$groups.Add('input-boundary'); continue }
            '^tests/NativeWorldTextProbe/(NativeNpcLifetimeChecks|NativeAimLightChecks|NativeFlightVisualChecks|NativeFlyingCritterChecks)\.cs$' { [void]$groups.Add('combat-host'); continue }
            '^tests/NativeWorldTextProbe/NativeGoblinChecks\.cs$' { [void]$groups.Add('processing-host'); continue }
            '^tests/NativeWorldTextProbe/NativeSpelunkerChecks\.cs$' { [void]$groups.Add('map-host'); [void]$groups.Add('processing-host'); continue }
            '^scripts/verify-existing-package\.ps1$|^scripts/phase0s/PackageVerification\.Support\.ps1$|^tests/Phase0S/Invoke-PackageVerificationChecks\.ps1$' { [void]$groups.Add('package-tools'); continue }
            '^src/JueMingR.PredictionWorker/' { [void]$groups.Add('combat-host'); continue }
            '^src/[^/]+/Combat/|^src/JueMingR.TerrariaHost/F5/Combat(Controls|IntervalDrag)\.cs$|^tests/JueMingR.ArchitectureTests/Combat/|^tests/NativeWorldTextProbe/(NativeCombat|NativeSamplePresentation|NativeFiniteFlight|NativeYoyo|CombatNetworkFixture)' { [void]$groups.Add('combat-host'); continue }
            '^src/JueMingR.TerrariaHost/F5/MiscAutomationPanel\.cs$|^tests/NativeWorldTextProbe/NativePageComposition' { [void]$groups.Add('pages-host'); continue }
            '^src/[^/]+/Tools/|^tests/JueMingR.ArchitectureTests/Tools/|^tests/NativeWorldTextProbe/Native(Tools|ToolCadence|ToolExecution|ToolWait|SeedDiscovery|Capture|Herb|Mining|FishingBorrow)' { [void]$groups.Add('tools-host'); continue }
            '^src/JueMingR.Platform/Fishing/|^src/JueMingR.TerrariaHost/Fishing/FishingPresentation' { [void]$groups.Add('fishing-host'); [void]$groups.Add('companion-host'); continue }
            '^src/[^/]+/Fishing/|^tests/JueMingR.ArchitectureTests/Fishing/|^tests/NativeWorldTextProbe/Native(Fishing|PlayerRename|BackgroundAutomation|F5Automation)' { [void]$groups.Add('fishing-host'); continue }
            '^src/JueMingR.TerrariaHost/Feedback/|^tests/NativeWorldTextProbe/NativeShortFeedback' { [void]$groups.Add('shared-host'); continue }
            '^src/[^/]+/Processing/|^tests/JueMingR.ArchitectureTests/Processing/|^tests/Processing/|^tests/NativeWorldTextProbe/Native(Processing|Extraction|Reforge)' { if($path.StartsWith('src/')){[void]$groups.Add('tools-host')}; [void]$groups.Add('processing-host'); continue }
            # G08 consumes the existing bank guards and their account facts.
            '^src/JueMingR.TerrariaHost/Recovery/(HostRecovery|RecoveryHooks|RecoveryBankGuards|RecoverySource)\.cs$' { [void]$groups.Add('tools-host'); [void]$groups.Add('recovery-host'); [void]$groups.Add('processing-host'); continue }
            '^src/[^/]+/Recovery/|^tests/JueMingR.ArchitectureTests/Recovery/|^tests/Recovery/|^tests/NativeWorldTextProbe/NativeRecovery' { [void]$groups.Add('recovery-host'); continue }
            # Consuming shared input/storage does not make a feature-local edit
            # a change to those providers. Keep reverse dependencies below.
            '^src/[^/]+/(About|Onboarding)/|^tests/(About|Onboarding)/|^tests/Phase0U/AboutChecks\.cs$|^tests/JueMingR.ArchitectureTests/Onboarding|^tests/NativeWorldTextProbe/NativeAbout' { [void]$groups.Add('about-host'); continue }
            '^src/[^/]+/ChestFavorites/' { [void]$groups.Add('shared-host'); [void]$groups.Add('coin-deposit-host'); [void]$groups.Add('companion-host'); continue }
            '^src/[^/]+/CoinDeposit/|^tests/JueMingR.ArchitectureTests/CoinDeposit/|^tests/CoinDeposit/|^tests/NativeWorldTextProbe/NativeCoin' { [void]$groups.Add('coin-deposit-host'); continue }
            # The exact shared composition fixture belongs to the existing
            # shared/storage rule below; other Quick/Favorite leaves stay local.
            '^src/[^/]+/(QuickItems|KeepFavorited)/|^tests/JueMingR.ArchitectureTests/(QuickItems|KeepFavorited)/|^tests/NativeWorldTextProbe/Native(Quick(?!ItemChecks\.cs$)|Favorite)' { if($path.StartsWith('src/')){[void]$groups.Add('tools-host')}; [void]$groups.Add('quick-items-host'); continue }
            # Native target GPU checks remain explicit specialists, while their
            # compiled fixture inputs conservatively retain the browser group.
            '^tests/NativeWorldTextProbe/(NativeBrowserChecks|NativeBrowserVisualChecks|NativeBrowserLocatorVisualChecks|NativeBrowserLifecycleChecks|NativeTargetOriginalChecks|NativeChestScanChecks)\.cs$' { [void]$groups.Add('browser-host'); continue }
            '^src/[^/]+/(ItemCatalog|ItemBrowser|ChestLocator|Announcements)/|^tests/(ItemBrowser|ChestLocator|Announcements)/' { [void]$groups.Add('browser-host'); continue }
            # About copies via NotesClipboard; onboarding consults prepared
            # Notes overlap geometry. Neither consumes the Notes text editor.
            '^src/JueMingR.TerrariaHost/Notes/NotesClipboard\.cs$' { [void]$groups.Add('fishing-host'); [void]$groups.Add('notes-host'); [void]$groups.Add('browser-host'); [void]$groups.Add('about-host'); [void]$groups.Add('processing-host'); continue }
            '^src/JueMingR.TerrariaHost/Notes/NotesPresentation\.cs$' { [void]$groups.Add('notes-host'); [void]$groups.Add('about-host'); continue }
            # BrowserPresentation also shares NotesInput, but not the rest of Notes UI.
            '^src/JueMingR.TerrariaHost/Notes/NotesInput\.cs$' { [void]$groups.Add('notes-host'); [void]$groups.Add('browser-host'); [void]$groups.Add('processing-host'); continue }
            '^src/[^/]+/Notes/|^tests/Notes/' { [void]$groups.Add('notes-host'); continue }
            '^src/[^/]+/Text/' { [void]$groups.Add('fishing-host'); [void]$groups.Add('notes-host'); [void]$groups.Add('map-host'); [void]$groups.Add('browser-host'); [void]$groups.Add('processing-host'); continue }
            '^src/[^/]+/Footprints/|^tests/Footprints/|^tests/NativeWorldTextProbe/NativeFootprintVisualChecks\.cs$' { [void]$groups.Add('footprints-host'); [void]$groups.Add('map-host'); [void]$groups.Add('storage-host'); continue }
            # These direct graphics assertions require real XNA resources. Keep
            # their compile inputs in the map group without claiming that the
            # CPU Exploration leaf executes their active Shell/Draw bodies.
            '^tests/NativeWorldTextProbe/NativeMap(Visual|SearchVisual|SecondaryNavigation)Checks\.cs$' { [void]$groups.Add('map-host'); continue }
            '^src/[^/]+/(MapMarkers|Exploration|Landmarks)/|^src/JueMingR.TerrariaHost/Map/|^tests/MapMarkers/' { [void]$groups.Add('map-host'); [void]$groups.Add('death-host'); continue }
            '^src/JueMingR.TerrariaHost/EntityLabels/(Style|Hex)|^tests/EntityLabels/EntityStyle|^tests/WorldTargets/WorldTargetStyle' { [void]$groups.Add('style-host'); continue }
            '^src/[^/]+/WorldObjectText/Opened|^tests/JueMingR.ArchitectureTests/WorldObjectText/Opened' { [void]$groups.Add('records'); continue }
            '^src/JueMingR.Infrastructure/Storage/|^src/JueMingR.Platform/(Persistence|Settings)/' { [void]$groups.Add('storage-host'); continue }
            '^src/[^/]+/(DeathHistory|WorldTime)/|^tests/DeathHistory/' { [void]$groups.Add('death-host'); continue }
            '^src/[^/]+/Information/' { [void]$groups.Add('shared-host'); [void]$groups.Add('style-host'); [void]$groups.Add('storage-host'); continue }
            '^src/[^/]+/Movement/|^src/JueMingR.TerrariaHost/F5/MovementControls\.cs$|^tests/JueMingR.ArchitectureTests/Movement/|^tests/NativeWorldTextProbe/Native(Movement|TeleportMovement)' { [void]$groups.Add('movement-host'); continue }
            '^src/[^/]+/View/|^src/JueMingR.TerrariaHost/F5/ViewControls\.cs$|^tests/NativeWorldTextProbe/NativeView|^tests/Phase0U/ViewControlChecks\.cs$|^tests/JueMingR.ArchitectureTests/ViewPreferenceChecks\.cs$' { [void]$groups.Add('view-host'); continue }
            '^src/[^/]+/Journey/|^src/JueMingR.TerrariaHost/F5/JourneyControls\.cs$|^src/JueMingR.TerrariaHost/Hotkeys/JourneyHotkeys\.cs$|^tests/NativeWorldTextProbe/NativeJourney' { [void]$groups.Add('journey-host'); continue }
            '^src/[^/]+/(Guidance|Npcs)/' { [void]$groups.Add('shared-host'); [void]$groups.Add('storage-host'); continue }
            '^src/JueMingR.TerrariaHost/(F5|Input)/|^src/JueMingR.TerrariaHost/(Phase0|StartupHooks\.cs$)|^src/JueMingR.Platform/Runtime/' { [void]$groups.Add('shared-host'); continue }
            # Terrain/Native capture and raw tile consumers share the section
            # knowledge owner; unknown client tiles are not an empty world.
            '^src/JueMingR.TerrariaHost/World/WorldTileKnowledge\.cs$' { [void]$groups.Add('tools-host'); [void]$groups.Add('world-host'); [void]$groups.Add('recovery-host'); [void]$groups.Add('processing-host'); [void]$groups.Add('combat-host'); [void]$groups.Add('legacy-worker'); continue }
            # Furniture consumes this shared raw tile source and its value DTO.
            '^src/JueMingR.TerrariaHost/World/WorldTileObservation\.cs$|^src/JueMingR.Platform/WorldTargets/WorldTargetObservation\.cs$' { [void]$groups.Add('tools-host'); [void]$groups.Add('world-host'); [void]$groups.Add('recovery-host'); [void]$groups.Add('processing-host'); continue }
            '^src/[^/]+/Instruments/' { [void]$groups.Add('afk-host'); [void]$groups.Add('tools-host'); continue }
            '^src/JueMingR.TerrariaHost/Rendering/WorldRangeView\.cs$' { [void]$groups.Add('movement-host'); [void]$groups.Add('combat-host'); [void]$groups.Add('afk-host'); continue }
            '^src/[^/]+/(WorldObjectText|WorldTargets|World|Rendering)/|^tests/(WorldObjectText|WorldTargets)/' { [void]$groups.Add('world-host'); continue }
            '^src/[^/]+/(EntityLabels|Hotkeys|Items|Settings|Biomes)/|^tests/(EntityLabels|Hotkeys|Items|Phase0U|Phase0V)/|^tests/NativeWorldTextProbe/NativeInventoryStackingChecks\.cs$' { [void]$groups.Add('shared-host'); continue }
            '^tests/NativeWorldTextProbe/(NativeChecks|NativeInformationChecks|NativeQuickItemChecks|Program|CheckCatalog|NativeStrategyScopes|NativeScopeDispatch)\.cs$|^tests/NativeWorldTextProbe/.*\.csproj$|^scripts/phase0s/|^scripts/prepare-|^scripts/build-phase0|^scripts/test-phase0|^tests/Phase0|^tests/JueMingR.ArchitectureTests/|^eng/|^src/.*\.(csproj|props|targets)$|^Directory\.Build\.|^global\.json$|^JueMingR\.sln$|^NuGet\.Config$|^\.github/' { [void]$groups.Add('shared-host'); [void]$groups.Add('storage-host'); continue }
            default { $unknown += $path }
        }
    }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host')) { [void]$groups.Add('movement-host'); [void]$groups.Add('view-host'); [void]$groups.Add('journey-host'); [void]$groups.Add('about-host'); [void]$groups.Add('death-host'); [void]$groups.Add('map-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host')) { [void]$groups.Add('tools-host') }
    if ($groups.Contains('tools-host')) { [void]$groups.Add('fishing-host'); [void]$groups.Add('quick-items-host'); [void]$groups.Add('recovery-host'); [void]$groups.Add('processing-host'); [void]$groups.Add('coin-deposit-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host')) { [void]$groups.Add('quick-items-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host')) { [void]$groups.Add('processing-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host') -or $groups.Contains('quick-items-host') -or $groups.Contains('coin-deposit-host')) { [void]$groups.Add('recovery-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host') -or $groups.Contains('quick-items-host')) { [void]$groups.Add('coin-deposit-host') }
    if ($groups.Contains('map-host') -or $groups.Contains('shared-host') -or $groups.Contains('storage-host')) { [void]$groups.Add('footprints-host') }
    # Browser text editing and chest/target resolution consume these shared
    # paths even when no ItemBrowser file itself changed in the current diff.
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host') -or $groups.Contains('world-host')) { [void]$groups.Add('browser-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host')) {
        foreach ($group in @('notes-host','records','style-host','world-host','hotkeys','preferences','information','guidance','entity','items','biomes','pages-host','legacy-worker','blueprint-host')) { [void]$groups.Add($group) }
    }
    if ($groups.Contains('fishing-host')) { [void]$groups.Add('information') }
    if ($groups.Contains('quick-items-host') -or $groups.Contains('notes-host') -or $groups.Contains('pages-host')) { [void]$groups.Add('hotkeys') }
    if ($groups.Contains('processing-host')) { [void]$groups.Add('items') }
    if ($groups.Contains('world-host')) { [void]$groups.Add('records'); [void]$groups.Add('entity') }
    if ($groups.Contains('tools-host')) { [void]$groups.Add('pages-host') }
    if ($groups.Contains('shared-host') -or $groups.Contains('storage-host') -or $groups.Contains('tools-host')) { [void]$groups.Add('combat-host') }
    return [ordered]@{ groups = @($groups | Sort-Object); unknown = $unknown; slowGraphics = $false }
}
function Test-WorkloadBuildMatch {
    param([string] $Root, $Record, $Identity, $InputIdentity=$null)
    if ($null -eq $Record) { return $false }
    foreach ($key in @('schemaVersion','inputFingerprint','outputs','configuration','sdk')) {
        if ($null -eq $Record.PSObject.Properties[$key]) { return $false }
    }
    if ($null -eq $InputIdentity) {$InputIdentity=Get-WorkloadEvidenceInput $Root $Identity}
    $matches=$Record.inputFingerprint -ceq $InputIdentity.fingerprint
    if ($null -ne $Record.PSObject.Properties['compileInputs']) {
        $matches=$Record.compileFingerprint -ceq (Get-WorkloadHash @($Record.compileInputs)) -and $Record.compileFingerprint -ceq (Get-WorkloadCompileFingerprint $InputIdentity)
    }
    if ($Record.schemaVersion -ne 4 -or $Record.configuration -cne 'Debug' -or $Record.sdk -cne '10.0.203' -or -not $matches) { return $false }
    return Test-WorkloadOutputs (Join-Path $Root 'artifacts/build/Debug/work') $Record.outputs
}

. (Join-Path $PSScriptRoot 'Workload.Evidence.ps1')
. (Join-Path $PSScriptRoot 'Workload.Planning.ps1')
. (Join-Path $PSScriptRoot 'Workload.Workspace.ps1')
. (Join-Path $PSScriptRoot 'Workload.Cleanup.ps1')
. (Join-Path $PSScriptRoot 'AimStage.Development.ps1')
