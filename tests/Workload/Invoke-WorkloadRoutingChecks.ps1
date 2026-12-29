[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $repositoryRoot 'scripts/workload/Workload.Support.ps1')
# A few text files in an isolated Git fixture exercise real diff shapes; this is
# neither another project checkout nor a replacement runtime/production model.
$fixtureRoot = Join-Path ([IO.Path]::GetTempPath()) ('JueMingR-routing-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixtureRoot) | Out-Null
function Write-Fixture {
    param([string] $Relative, [string] $Value)
    $path = Join-Path $fixtureRoot $Relative
    [IO.Directory]::CreateDirectory((Split-Path -Parent $path)) | Out-Null
    [IO.File]::WriteAllText($path, $Value, (New-Object Text.UTF8Encoding($false)))
}
function Assert-Route {
    param([bool] $Pass, [string] $Reason)
    if (-not $Pass) { throw ('Workload route: ' + $Reason) }
}
# Shared providers keep their prior consumer propagation. Additional task
# leaves must invalidate on their actual providers and assertion helpers.
$continuationProviders=@{
    'tests/NativeWorldTextProbe/NativeProcessingFlowChecks.cs'=@('native-ProcessingCpu','native-InventoryStackingCpu');
    'tests/NativeWorldTextProbe/NativeReforgeChecks.cs'=@('native-ProcessingCpu','native-InventoryStackingCpu');
    'tests/NativeWorldTextProbe/NativeProcessingGestureChecks.cs'=@('native-ProcessingCpu','native-RuntimeFailureActiveCpu');
    'src/JueMingR.TerrariaHost/Tools/ToolUse.cs'=@('native-ToolsCpu','native-FishingCpu','native-AfkModeBackgroundCpu','native-InventoryStackingCpu');
    'src/JueMingR.TerrariaHost/Items/ItemSourceHooks.cs'=@('native-ToolsCpu','native-FishingCpu','native-AfkModeBackgroundCpu','native-InventoryStackingCpu');
    'src/JueMingR.TerrariaHost/CoinDeposit/HostCoinDeposit.cs'=@('native-CoinDepositCpu','native-CoinContinuationCpu','native-CoinConsumersCpu','native-RecoveryCpu');
    'tests/NativeWorldTextProbe/NativeFishingChecks.cs'=@('native-FishingCpu','native-FishingBackgroundRecoveryCpu','native-InventoryStackingCpu','native-AfkOuterBackground');
    'tests/NativeWorldTextProbe/NativeCoinChecks.cs'=@('native-CoinDepositCpu','native-CoinConsumersCpu');
    'tests/NativeWorldTextProbe/NativeCoinUseChecks.cs'=@('native-CoinDepositCpu','native-CoinConsumersCpu');
    'tests/NativeWorldTextProbe/NativeCoinContinuationChecks.cs'=@('native-CoinDepositCpu','native-CoinContinuationCpu');
    'tests/NativeWorldTextProbe/NativeViewOriginalChecks.cs'=@('native-AfkOuterBackground');
    'tests/NativeWorldTextProbe/NativeAfkOuterBackgroundChecks.cs'=@('native-AfkOuterBackground');
    'tests/JueMingR.ArchitectureTests/Llm/LlmBudgetUsageChecks.cs'=@('LlmConnections');
    'tests/NativeWorldTextProbe/NativeCompanionChatBudgetChecks.cs'=@('native-CompanionFishingLineCpu');
    'tests/NativeWorldTextProbe/NativeCompanionCommandSemanticsChecks.cs'=@('native-CompanionFishingLineCpu');
    'tests/NativeWorldTextProbe/NativeCompanionWorldMemoryChecks.cs'=@('native-CompanionFishingLineCpu');
    'tests/NativeWorldTextProbe/NativeCompanionWorldMemoryRuntimeChecks.cs'=@('native-CompanionFishingLineCpu');
    'src/JueMingR.TerrariaHost/F5/ChatDraftLayout.cs'=@('native-CompanionConfigVisual','native-CompanionFishingLineCpu');
    'src/JueMingR.TerrariaHost/World/WorldMemory.Materials.cs'=@('native-CompanionFishingLineCpu')
}
foreach($path in $continuationProviders.Keys){
    $before=[pscustomobject]@{inputs=@($path+':A')};$after=[pscustomobject]@{inputs=@($path+':B')}
    Assert-Route (@((Get-WorkloadRoute @($path)).unknown).Count -eq 0) ('known continuation provider '+$path)
    foreach($consumer in $continuationProviders[$path]){
        Assert-Route ((Get-WorkloadCheckFingerprint $before $consumer) -cne (Get-WorkloadCheckFingerprint $after $consumer)) ('provider invalidates real consumer '+$path+' -> '+$consumer)
    }
}
$outerPath='tests/NativeWorldTextProbe/NativeAfkOuterBackgroundChecks.cs'
$outerBefore=[pscustomobject]@{inputs=@($outerPath+':A')};$outerAfter=[pscustomobject]@{inputs=@($outerPath+':B')}
Assert-Route ((Get-WorkloadCheckFingerprint $outerBefore 'native-CoinContinuationCpu') -ceq (Get-WorkloadCheckFingerprint $outerAfter 'native-CoinContinuationCpu')) 'explicit outer fixture does not invalidate unrelated coin proof'
$outerPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() (Get-WorkloadRoute @($outerPath)).groups)
Assert-Route (@($outerPlan | Where-Object {$_.name.StartsWith('native-')}).Count -eq 0) 'explicit graphics outer fixture does not enter automatic CPU scopes'
$toolPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() (Get-WorkloadRoute @('src/JueMingR.TerrariaHost/Tools/ToolUse.cs')).groups)
foreach($consumer in @('native-ToolsCpu','native-FishingCpu','native-AfkModeBackgroundCpu','native-InventoryStackingCpu')){Assert-Route (@($toolPlan.name) -contains $consumer) ('shared tool provider selects '+$consumer)}
# New task leaves have one exact formal native responsibility each.
foreach($guidedHelper in @('NativeCombatGuidedBudgetChecks.cs','NativeCombatGuidedLiquidChecks.cs')){
    $guidedPath='tests/NativeWorldTextProbe/'+$guidedHelper
    $guidedRoute=Get-WorkloadRoute @($guidedPath)
    $guidedPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $guidedRoute.groups)
    Assert-Route ($guidedRoute.unknown.Count -eq 0 -and $guidedRoute.groups -notcontains 'combat-host' -and
        $guidedPlan.Count -eq 1 -and $guidedPlan[0].name -ceq 'native-CombatGuidedNavigationCpu') ('Guided private helper selects its actual parent alone: '+$guidedHelper)
    $guidedBefore=[pscustomobject]@{inputs=@($guidedPath+':'+('A'*64))}
    $guidedAfter=[pscustomobject]@{inputs=@($guidedPath+':'+('B'*64))}
    Assert-Route ((Get-WorkloadCheckFingerprint $guidedBefore 'native-CombatGuidedNavigationCpu') -cne
        (Get-WorkloadCheckFingerprint $guidedAfter 'native-CombatGuidedNavigationCpu')) ('Guided private helper invalidates its true consumer: '+$guidedHelper)
    Assert-Route ((Get-WorkloadCheckFingerprint $guidedBefore 'native-CombatControlCpu') -ceq
        (Get-WorkloadCheckFingerprint $guidedAfter 'native-CombatControlCpu')) ('Guided private helper preserves unrelated control proof: '+$guidedHelper)
}
$guidedProductionRoute=Get-WorkloadRoute @('src/JueMingR.TerrariaHost/Combat/HostAttackAim.Preview.cs')
Assert-Route ($guidedProductionRoute.groups -contains 'combat-host') 'Guided private test mapping does not narrow the production shared combat route'
$guidedProductionPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $guidedProductionRoute.groups)
Assert-Route ($guidedProductionPlan.name -contains 'native-CombatGuidedNavigationCpu' -and $guidedProductionPlan.name -contains 'native-CombatControlCpu') 'Production retains Guided parent and shared Control consumers'
$hoikPath='tests/NativeWorldTextProbe/NativeBlueprintHoikChecks.cs'
$hoikConsumers=@('native-BlueprintHoikCpu','native-BlueprintConstructionCpu','native-BlueprintAppearanceCpu','native-BlueprintHoikSubstitutionCpu')
foreach($consumer in $hoikConsumers){Assert-Route (@(Get-WorkloadPathChecks $hoikPath) -contains $consumer) ('Hoik manufacturing helper includes actual consumer '+$consumer)}
foreach($helper in @('Build','Construction','ConstructionAppearance')){
    $path='tests/NativeWorldTextProbe/NativeBlueprint'+$helper+'Checks.cs'
    Assert-Route (@(Get-WorkloadPathChecks $path) -contains 'native-BlueprintHoikCpu') ('shared helper includes actual Hoik caller '+$helper)
    $route=Get-WorkloadRoute @($path)
    Assert-Route (@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $route.groups|ForEach-Object {$_.name}) -contains 'native-BlueprintHoikCpu') ('shared helper plan contains Hoik '+$helper)
}
$hoikBefore=[pscustomobject]@{inputs=@($hoikPath+':A')};$hoikAfter=[pscustomobject]@{inputs=@($hoikPath+':B')}
foreach($consumer in $hoikConsumers){Assert-Route ((Get-WorkloadCheckFingerprint $hoikBefore $consumer) -cne (Get-WorkloadCheckFingerprint $hoikAfter $consumer)) ('Hoik helper invalidates actual consumer '+$consumer)}
Assert-Route ((Get-WorkloadCheckFingerprint $hoikBefore 'native-ViewZoomControlCpu') -ceq (Get-WorkloadCheckFingerprint $hoikAfter 'native-ViewZoomControlCpu')) 'Hoik helper preserves unrelated view proof'
foreach($identityHelper in @('NativePlacementIdentityChecks.cs','NativeSwitchIdentityChecks.cs','NativeLegacyPlacementIdentityChecks.cs')){
    $identityPath='tests/NativeWorldTextProbe/'+$identityHelper
    $identityConsumers=@(if($identityHelper -ceq 'NativeLegacyPlacementIdentityChecks.cs'){@('native-BrowserCpu','native-BlueprintImportedMaterialsCpu','native-BlueprintExchangeCpu','native-BlueprintPayloadCpu','native-BlueprintChristmasTreeCpu')}else{@('native-BrowserCpu')})
    Assert-Route (((@(Get-WorkloadPathChecks $identityPath)|Sort-Object)-join '|') -ceq (($identityConsumers|Sort-Object)-join '|')) ('identity helper actual consumers '+$identityHelper)
    $identityRoute=Get-WorkloadRoute @($identityPath)
    Assert-Route ($identityRoute.unknown.Count -eq 0) ('identity helper classified '+$identityHelper)
    $identityPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $identityRoute.groups)
    Assert-Route ($identityPlan.Count -eq $identityConsumers.Count -and (($identityPlan.name|Sort-Object)-join '|') -ceq (($identityConsumers|Sort-Object)-join '|') -and @($identityPlan|Where-Object {$_.arguments[-1] -cne $_.name.Substring(7)}).Count -eq 0) ('identity helper selects real formal consumers '+$identityHelper)
    $identityBefore=[pscustomobject]@{inputs=@($identityPath+':'+('A'*64))}
    $identityAfter=[pscustomobject]@{inputs=@($identityPath+':'+('B'*64))}
    Assert-Route ((Get-WorkloadCheckFingerprint $identityBefore 'native-BrowserCpu') -cne (Get-WorkloadCheckFingerprint $identityAfter 'native-BrowserCpu')) ('identity bytes invalidate actual consumer '+$identityHelper)
    Assert-Route ((Get-WorkloadCheckFingerprint $identityBefore 'native-BlueprintAppearanceCpu') -ceq (Get-WorkloadCheckFingerprint $identityAfter 'native-BlueprintAppearanceCpu')) ('identity private helper preserves unrelated appearance proof '+$identityHelper)
}
$queueHelper='tests/NativeWorldTextProbe/NativeBlueprintQueueRecoveryChecks.cs'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeBlueprintReachAdmissionChecks.cs') -join '|') -ceq 'native-BlueprintNearQueueCpu') 'tool recovery admission fixture has exact queue consumer'
Assert-Route ((@(Get-WorkloadPathChecks $queueHelper) -join '|') -ceq 'native-BlueprintNearQueueCpu') 'queue recovery assertions have one actual private consumer'
$queueRoute=Get-WorkloadRoute @($queueHelper)
$queuePlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $queueRoute.groups)
Assert-Route ($queueRoute.unknown.Count -eq 0 -and $queuePlan.Count -eq 1 -and $queuePlan[0].name -ceq 'native-BlueprintNearQueueCpu') 'queue recovery helper selects actual formal leaf'
$queueBefore=[pscustomobject]@{inputs=@($queueHelper+':'+('A'*64))}
$queueAfter=[pscustomobject]@{inputs=@($queueHelper+':'+('B'*64))}
Assert-Route ((Get-WorkloadCheckFingerprint $queueBefore 'native-BlueprintNearQueueCpu') -cne (Get-WorkloadCheckFingerprint $queueAfter 'native-BlueprintNearQueueCpu')) 'private recovery assertions invalidate queue proof'
Assert-Route ((Get-WorkloadCheckFingerprint $queueBefore 'native-BlueprintSupplyContinuationCpu') -ceq (Get-WorkloadCheckFingerprint $queueAfter 'native-BlueprintSupplyContinuationCpu')) 'private recovery body preserves independent SupplyRepair proof'
$emptyReceiptPath='tests/NativeWorldTextProbe/NativeBlueprintEmptyReceiptChecks.cs'
Assert-Route (((@(Get-WorkloadPathChecks $emptyReceiptPath)|Sort-Object)-join '|') -ceq 'native-BlueprintAppearanceCpu|native-BlueprintConstructionCpu') 'empty receipt case owns its actual appearance runner consumers'
$emptyBefore=[pscustomobject]@{inputs=@($emptyReceiptPath+':'+('A'*64))}
$emptyAfter=[pscustomobject]@{inputs=@($emptyReceiptPath+':'+('B'*64))}
Assert-Route ((Get-WorkloadCheckFingerprint $emptyBefore 'native-BlueprintAppearanceCpu') -cne (Get-WorkloadCheckFingerprint $emptyAfter 'native-BlueprintAppearanceCpu')) 'empty receipt assertions invalidate actual appearance proof'
Assert-Route ((Get-WorkloadCheckFingerprint $emptyBefore 'native-BlueprintNearQueueCpu') -ceq (Get-WorkloadCheckFingerprint $emptyAfter 'native-BlueprintNearQueueCpu')) 'private empty receipt assertions preserve unrelated queue proof'
foreach($privateHelper in @('tests/NativeWorldTextProbe/NativeBlueprintSettledPaintAdmissionChecks.cs','tests/NativeWorldTextProbe/NativeBlueprintReachAdmissionChecks.cs')){
    $privateRoute=Get-WorkloadRoute @($privateHelper)
    $privatePlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $privateRoute.groups)
    $expectedPrivate=if($privateHelper -match 'SettledPaint'){@('native-BlueprintAppearanceCpu','native-BlueprintConstructionCpu')}else{@('native-BlueprintNearQueueCpu')}
    Assert-Route ($privateRoute.unknown.Count -eq 0 -and (($privatePlan.name|Sort-Object)-join '|') -ceq (($expectedPrivate|Sort-Object)-join '|')) ('private admission case actual formal consumers '+$privateHelper)
    $privateBefore=[pscustomobject]@{inputs=@($privateHelper+':'+('A'*64))};$privateAfter=[pscustomobject]@{inputs=@($privateHelper+':'+('B'*64))}
    foreach($consumer in $expectedPrivate){Assert-Route ((Get-WorkloadCheckFingerprint $privateBefore $consumer) -cne (Get-WorkloadCheckFingerprint $privateAfter $consumer)) ('private admission bytes invalidate actual consumer '+$consumer)}
    Assert-Route ((Get-WorkloadCheckFingerprint $privateBefore 'native-BlueprintSupplyContinuationCpu') -ceq (Get-WorkloadCheckFingerprint $privateAfter 'native-BlueprintSupplyContinuationCpu')) ('private admission helper preserves unrelated SupplyRepair '+$privateHelper)
}
foreach($name in @('JUEMINGR_FONT_BASELINE_HOST','JUEMINGR_FONT_BASELINE_FILTER_ONLY')){
    $dispatch=Read-WorkloadNativeDispatch
    Assert-Route ($dispatch.selectors.Contains($name) -and $dispatch.overrides.Contains($name)) ('explicit historical font axis is registered and cleared by formal native admission '+$name)
}
$wormholeComparison='JUEMINGR_COMPANION_WORMHOLE_COMPARISON'
$dispatch=Read-WorkloadNativeDispatch
Assert-Route ($dispatch.selectors.Contains($wormholeComparison) -and $dispatch.overrides.Contains($wormholeComparison)) 'explicit wormhole candidate is cleared by formal native admission'
foreach($scope in @('CompanionFontVisual','CompanionConfigVisual','CompanionExitVisual','CompanionCreationInputVisual','CompanionResourceBarsVisual','CompanionShowcaseVisual','CompanionNetworkCpu','CompanionWormholeCpu','CompanionPasswordCpu','CompanionSuppliesCpu','CompanionObservationCombatCpu','CompanionSessionCpu','CompanionNavigationCpu','CompanionCreationCpu','CompanionItemsCpu','CompanionCpu','AfkModeCompletionCpu','AfkModeBorrowCpu','BlueprintNearQueueCpu','RuntimeFailureBuildUsingSelectionCpu','RuntimeFailureBuildUsingScrollCpu','BlueprintImportedMaterialsCpu','BlueprintHoikSubstitutionCpu')){
    $plan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() @('check:native-'+$scope))
    Assert-Route ($plan.Count -eq 1 -and $plan[0].name -ceq ('native-'+$scope) -and $plan[0].arguments[-1] -ceq $scope) ('exact new native scope '+$scope)
    Assert-Route ($null -ne (Get-WorkloadExpectedNativeLeaf ('native-'+$scope))) ('new scope completion registered '+$scope)
}
foreach($helper in @('','Behavior','Continuous','Lifecycle','Persistence','Prediction','Transport','Ui')){
    $companionLeaf='tests/NativeWorldTextProbe/NativeCompanion'+$helper+'Checks.cs'
    $expectedCompanionLeaf=switch -CaseSensitive ($helper) {
        'Ui' { 'native-CompanionCpu|native-CompanionSessionCpu|native-CompanionVisual|native-CompanionCreationInputVisual|native-CompanionPasswordCpu' }
        'Transport' { 'native-CompanionCpu|native-CompanionNetworkCpu' }
        'Behavior' { 'native-CompanionCpu|native-CompanionNavigationCpu' }
        'Persistence' { 'native-CompanionCpu|native-CompanionSharedRosterCpu' }
        '' { 'native-CompanionCpu|native-CompanionObservationCombatCpu' }
        default { 'native-CompanionCpu' }
    }
    Assert-Route ((@(Get-WorkloadPathChecks $companionLeaf)-join '|') -ceq $expectedCompanionLeaf) ('companion private leaf retains its real callers '+$companionLeaf)
}
foreach($name in @('DeathHost','DeathSource')){
    Assert-Route ((@(Get-WorkloadPathChecks ('tests/NativeWorldTextProbe/Native'+$name+'Checks.cs')) -join '|') -ceq 'native-DeathCpu') 'death checks exercise the isolated full Host'
}
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeFaultReportChecks.cs') -join '|') -ceq 'native-RuntimeFailureCpu|native-JourneyCloseCpu|native-PageCompositionCpu|native-FishingCpu|native-ProcessingCpu|native-InventoryStackingCpu|native-CoinConsumersCpu|native-CoinDepositCpu|native-RecoveryCpu') 'fault report reader reaches the recorder and business consumers'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeInformationFailureChecks.cs') -join '|') -ceq 'native-InformationCpu') 'information failures are run by the CPU fixture'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeAnnouncementInputChecks.cs') -join '|') -ceq 'native-BrowserCpu') 'announcement input runs inside browser composition'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeInventoryStackingChecks.Retry.cs') -join '|') -ceq 'native-InventoryStackingCpu') 'retry transfers run in the inventory stacking probe'
# Test the real dispatcher and the evidence projection independently. Partial
# class names alone cannot identify which probe actually runs a new case.
$ownerCases=@{
    'NativeInventoryStackingChecks.Sale'='native-InventoryStackingCpu'
    'NativeInventoryStackingChecks.ReturnedFish'='native-CompanionSharedRosterCpu'
    'NativeBlueprintFollowChecks'='native-BlueprintCpu'
    'NativeCompanionZoneInputChecks'='native-BlueprintCpu'
}
foreach($case in $ownerCases.Keys){
    $path='tests/NativeWorldTextProbe/'+$case+'.cs'
    Assert-Route ((@(Get-WorkloadPathChecks $path) -join '|') -ceq $ownerCases[$case]) ('actual private body owner '+$case)
}
$roster='native-CompanionSharedRosterCpu'
$localFish='native-CompanionLocalFishingCpu'
$stabilityProviders=@{
    'tests/NativeWorldTextProbe/NativeFaultReportChecks.cs'=@('native-CoinConsumersCpu','native-CoinDepositCpu','native-RecoveryCpu')
    'tests/NativeWorldTextProbe/NativePlayerRenameChecks.cs'=@('native-RecoveryCpu')
    'tests/NativeWorldTextProbe/NativeProcessingFlowChecks.cs'=@('native-CoinConsumersCpu','native-CoinDepositCpu','native-ProcessingCpu','native-InventoryStackingCpu','native-FishingAnglerContinuousCpu','native-FishingCpu')
    'tests/NativeWorldTextProbe/NativeCoinChecks.cs'=@('native-InventoryStackingCpu','native-ProcessingCpu','native-CoinConsumersCpu','native-CoinDepositCpu','native-RecoveryCpu','native-RuntimeFailureActiveCpu','native-CompanionSuppliesCpu','native-BackgroundCpu','native-F5AutomationCpu')
    'tests/NativeWorldTextProbe/NativeBlueprintSupplyLifecycleChecks.cs'=@('native-InventoryStackingCpu','native-BlueprintConstructionCpu','native-BlueprintWiringCpu','native-BlueprintSupplyContinuationCpu')
    'tests/NativeWorldTextProbe/NativeInventoryStackingChecks.cs'=@('native-InventoryStackingCpu',$roster)
    'tests/NativeWorldTextProbe/NativeCompanionCraftQuitChecks.cs'=@('native-CompanionCraftQuitCpu',$roster)
    'tests/NativeWorldTextProbe/NativeCompanionCraftWireChecks.cs'=@('native-CompanionCraftQuitCpu',$roster)
    'tests/NativeWorldTextProbe/NativeCompanionFishingLineChecks.cs'=@($localFish,$roster)
    'tests/NativeWorldTextProbe/NativeToolsUiChecks.cs'=@('native-BlueprintCpu',$roster)
    'tests/NativeWorldTextProbe/NativeTargetMotionInputChecks.cs'=@('native-BlueprintCpu','native-InformationCpu','native-BrowserCpu',$localFish)
    'tests/NativeWorldTextProbe/NativeChestScanChecks.cs'=@('native-BrowserCpu')
    'tests/NativeWorldTextProbe/NativeQuickItemChecks.cs'=@('native-BlueprintCpu','native-RecoveryCpu','native-CoinDepositCpu',$localFish,$roster)
    'src/JueMingR.TerrariaHost/Recovery/NursePayment.cs'=@('native-RecoveryCpu')
    'src/JueMingR.TerrariaHost/Recovery/TaxRecovery.cs'=@('native-RecoveryCpu')
    'src/JueMingR.TerrariaHost/Items/ItemRetryWrites.Replacements.cs'=@('native-InventoryStackingCpu','native-CoinConsumersCpu')
    'src/JueMingR.TerrariaHost/Items/ItemRetryWrites.cs'=@('native-InventoryStackingCpu')
}
foreach($case in $ownerCases.Keys){$stabilityProviders['tests/NativeWorldTextProbe/'+$case+'.cs']=@($ownerCases[$case])}
foreach($helper in @('NativeToolExecutionChecks','NativeToolsChecks')){
    $path='tests/NativeWorldTextProbe/'+$helper+'.cs'
    $stabilityProviders[$path]=@('native-ToolsCpu','native-FishingCpu','native-BlueprintCpu','native-BlueprintQualificationCpu','native-CompanionNavigationCpu','native-CompanionCountedMiningCpu','native-CompanionManualModelCpu','native-CompanionLocalFishingCpu','native-InventoryStackingCpu','native-AfkModeCompletionCpu','native-AfkModeBorrowCpu','native-AfkModeBackgroundCpu','native-FishingBackgroundRecoveryCpu','native-CompanionObservationCombatCpu','native-CombatFacingCpu','native-CombatWhipSwitchCpu')
    $before=[pscustomobject]@{inputs=@($path+':A')};$after=[pscustomobject]@{inputs=@($path+':B')}
    Assert-Route ((Get-WorkloadCheckFingerprint $before 'native-AfkOuterBackground') -cne (Get-WorkloadCheckFingerprint $after 'native-AfkOuterBackground')) ('specialist retains shared input '+$helper)
}
foreach($provider in @('F5/F5Shell','F5/CompanionWindow','F5/CompanionWindowContent','Companions/HostCompanions.FishStorage','Companions/HostCompanions.FishingGear')){
    $stabilityProviders['src/JueMingR.TerrariaHost/'+$provider+'.cs']=@($roster,$localFish)
}
foreach($provider in @('Platform/Items/ItemObservation','Features/Items/ItemAutomationFeature','Features/Items/ItemAcquisitionOpportunity','TerrariaHost/Items/ItemHostObservation','TerrariaHost/Items/ItemNearbyStorage')){
    $stabilityProviders['src/JueMingR.'+$provider+'.cs']=@($roster,'native-InventoryStackingCpu')
}
foreach($provider in @('F5/CompanionZoneOverlay','F5/CompanionZoneToolbar','F5/CompanionZoneEditor','Companions/CompanionZones','Companions/CompanionZoneDraft','Companions/CompanionZoneMap','Companions/CompanionZoneMap.Storage')){
    $stabilityProviders['src/JueMingR.TerrariaHost/'+$provider+'.cs']=@('native-BlueprintCpu','native-CompanionNavigationCpu')
}
# Check the existing dispatch table one provider at a time. Reconstructing
# broad plans here would rehash unrelated native graphics assets per row.
$providerScopes=Get-WorkloadNativeScopes
foreach($path in $stabilityProviders.Keys){
    $route=Get-WorkloadRoute @($path)
    $before=[pscustomobject]@{inputs=@($path+':A')};$after=[pscustomobject]@{inputs=@($path+':B')}
    foreach($consumer in $stabilityProviders[$path]){
        $scope=$consumer.Substring(7)
        $selected=$route.groups -ccontains ('check:'+$consumer) -or @($providerScopes[$scope] | Where-Object {$route.groups -ccontains $_}).Count -gt 0
        Assert-Route ($route.unknown.Count -eq 0 -and $providerScopes.Contains($scope) -and $selected) ('selected provider '+$path+' -> '+$consumer)
        Assert-Route ((Get-WorkloadCheckFingerprint $before $consumer) -cne (Get-WorkloadCheckFingerprint $after $consumer)) ('changed provider '+$path+' -> '+$consumer)
    }
}
$zonePlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() @('companion-zone-input'))
Assert-Route ($zonePlan.Count -eq 1 -and $zonePlan[0].name -ceq 'native-BlueprintCpu') 'zone editor adds only the actual placement consumer'
foreach($helper in @('NativeBrowserLocatorVisualChecks','NativeBrowserLifecycleChecks')){
    $visualRoute=Get-WorkloadRoute @(('tests/NativeWorldTextProbe/'+$helper+'.cs'))
    Assert-Route ($visualRoute.unknown.Count -eq 0 -and $visualRoute.groups -contains 'browser-host') 'browser graphical helpers keep the browser group without fabricating a GPU run'
}
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionCoreLifecycleChecks.cs') -join '|') -ceq 'native-CompanionFontVisual|native-CompanionConfigVisual|native-CompanionCreationInputVisual|native-CompanionShowcaseVisual|native-CompanionVisual|native-CompanionNetworkCpu|native-CompanionWormholeCpu|native-CompanionPasswordCpu|native-CompanionSuppliesCpu|native-CompanionObservationCombatCpu|native-CompanionSessionCpu|native-CompanionNavigationCpu|native-CompanionCpu|native-CompanionCreationCpu|native-CompanionItemsCpu|native-CompanionExitVisual|native-CompanionSharedRosterCpu|native-CompanionCraftDeathCpu|native-CompanionCraftQuitCpu|native-CompanionCountedMiningCpu|native-CompanionManualModelCpu|native-CompanionSwitchCpu') 'native companion preparation retains each actual caller'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionExitChecks.cs') -join '|') -ceq 'native-CompanionExitVisual|native-CompanionCraftQuitCpu') 'original save-and-exit body is used by restart/drawing and pending craft settlement'
foreach($leaf in @('DynamicFollow','DoorFollow','FacilityFollow')){
    Assert-Route ((@(Get-WorkloadPathChecks ('tests/NativeWorldTextProbe/NativeCompanion'+$leaf+'Checks.cs')) -join '|') -ceq 'native-CompanionNavigationCpu') ('native Follow scenario uses the actual navigation consumer '+$leaf)
}
foreach($leaf in @('Hoik','Mixed','Live','Dash')){
    Assert-Route ((@(Get-WorkloadPathChecks ('tests/NativeWorldTextProbe/NativeCompanionVerticalFollowChecks.'+$leaf+'.cs')) -join '|') -ceq 'native-CompanionNavigationCpu') ('continuous movement fixture uses the actual navigation consumer '+$leaf)
}
Assert-Route (@((Get-WorkloadRoute @('tests/NativeWorldTextProbe/ProbeGraphics.cs')).groups) -ccontains 'shared-host') 'common graphics fixture keeps all existing consumers as well as the new exit scope'
foreach($pair in @(@('Team','Network'),@('Navigation','Navigation'),@('Session','Session'))){
    $expected=@('native-Companion'+$pair[1]+'Cpu');if($pair[0] -ceq 'Session'){$expected+='native-CompanionVisual'}
    if($pair[0] -ceq 'Team'){$expected+='native-CompanionSuppliesCpu'} # Native TCP frame reader shared with the phone round trip.
    Assert-Route ((@(Get-WorkloadPathChecks ('tests/NativeWorldTextProbe/NativeCompanion'+$pair[0]+'Checks.cs')) -join '|') -ceq ($expected -join '|')) ('continuation helper has all actual consumers '+$pair[0])
}
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionUiV3Checks.cs') -join '|') -ceq 'native-CompanionVisual') 'V3 graphics helper selects the actual Draw consumer'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionPetPreviewChecks.cs') -join '|') -ceq 'native-CompanionVisual|native-CompanionShowcaseVisual') 'native pet dummy graphics helper selects its actual consumer'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionResourceBarChecks.cs') -join '|') -ceq 'native-CompanionResourceBarsVisual') 'native resource delegate oracle selects its exact graphical consumer'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionFancyResourceChecks.cs') -join '|') -ceq 'native-CompanionResourceBarsVisual') 'Fancy resource oracle shares only the direct resource graphical leaf'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionFeedbackChecks.cs') -join '|') -ceq 'native-CompanionCreationInputVisual') 'joining progress component check belongs to the actual joining input fixture'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionConfigurationChecks.cs') -join '|') -ceq 'native-CompanionConfigVisual|native-CompanionExitVisual') 'configuration and exit share the actual profile and UI fixture helpers'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionFontChecks.cs') -join '|') -ceq 'native-CompanionFontVisual') 'font fixture owns its actual narrow graphics leaf'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionPasswordChecks.cs') -join '|') -ceq 'native-CompanionPasswordCpu|native-CompanionConfigVisual|native-CompanionFontVisual') 'password capture is shared by its protocol and real drawing consumers'
Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionSupplyWireChecks.cs') -join '|') -ceq 'native-CompanionSuppliesCpu') 'split-wallet wire witness belongs to the actual supply scope'
foreach($leaf in @('ItemOnce','Furniture','SlotVisual','SupplyMenu','HotkeyFeedback','VoidPickup','VanityShop')){
    $consumer=if($leaf -cin @('ItemOnce','Furniture')){'native-CompanionSuppliesCpu'}
        elseif($leaf -cin @('VoidPickup','VanityShop')){'native-CompanionItemsCpu'}else{'native-CompanionConfigVisual'}
    Assert-Route ((@(Get-WorkloadPathChecks ('tests/NativeWorldTextProbe/NativeCompanion'+$leaf+'Checks.cs')) -join '|') -ceq $consumer) ('native companion direct consumer '+$leaf)
}
Assert-Route (@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeQuickItemChecks.cs') -ccontains 'native-CompanionFontVisual') 'font fixture binds its actual shared startup/wait helper'
foreach($provider in @('ItemsRenderer','PreparedItemIcons')){
    $route=Get-WorkloadRoute @('src/JueMingR.TerrariaHost/Items/'+$provider+'.cs')
    Assert-Route ($route.groups -ccontains 'companion-host' -and $route.groups -ccontains 'storage-host' -and $route.groups -ccontains 'browser-host' -and $route.groups -ccontains 'blueprint-host') ('shared companion image/text provider retains all actual consumers '+$provider)
}
Assert-Route (@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeQuickItemChecks.cs') -ccontains 'native-CompanionConfigVisual') 'configuration binds its actual shared startup and asynchronous archive wait helper'
Assert-Route (@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCombatAimFixture.cs') -ccontains 'native-CompanionCreationInputVisual') 'live creator binds its actual native body initialization provider'
$nativeUiHelper=Get-WorkloadRoute @('tests/NativeWorldTextProbe/NativeToolsUiChecks.cs')
Assert-Route ($nativeUiHelper.groups -ccontains 'companion-host' -and $nativeUiHelper.groups -ccontains 'tools-host' -and $nativeUiHelper.groups -ccontains 'items') 'new native UI helper consumer retains the old grouped UI consumers'
$supply='native-BlueprintSupplyContinuationCpu'
Assert-Route (@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeBlueprintConstructionDoorChecks.cs') -notcontains $supply) 'Door private body does not select SupplyRepair'
foreach($helper in @('SupplyConversion','SupplyHandoff','SupplyReady','PostProcessingContinuity','Build','Construction','WorldMatch','ConstructionAppearance')){
    $path='tests/NativeWorldTextProbe/NativeBlueprint'+$helper+'Checks.cs'
    Assert-Route (@(Get-WorkloadPathChecks $path) -contains $supply) ('actual SupplyRepair helper selects its consumer '+$helper)
    $route=Get-WorkloadRoute @($path)
    Assert-Route (@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $route.groups|ForEach-Object {$_.name}) -contains $supply) ('actual route/plan contains SupplyRepair '+$helper)
}
foreach($helper in @('SupplyHandoffChecks.cs','SchedulerOpportunityChecks.cs','SchedulerFreshnessChecks.cs','CompletionV2Checks.cs','LibraryWait.cs','PostProcessingContinuityChecks.cs','WiringZeroDebitChecks.cs','BuildMixedSourceChecks.cs','BuildProgressChecks.cs')){
    $path='tests/NativeWorldTextProbe/NativeBlueprint'+$helper
    $old=[pscustomobject]@{inputs=@($path+':A')};$new=[pscustomobject]@{inputs=@($path+':B')}
    Assert-Route (@(Get-WorkloadPathChecks $path) -contains 'native-BlueprintNearQueueCpu') ('NearQueue real helper route '+$helper)
    Assert-Route ((Get-WorkloadCheckFingerprint $old 'native-BlueprintNearQueueCpu') -cne (Get-WorkloadCheckFingerprint $new 'native-BlueprintNearQueueCpu')) ('NearQueue real helper body changes invalidate '+$helper)
}
# The real hidden-entry Shell helper remains a conservative shared input.
# Do not replace that existing responsibility with an exclusive two-leaf map.
$hiddenPath='tests/NativeWorldTextProbe/NativeHiddenEntryChecks.cs'
foreach($consumer in @('native-NpcProduction','native-NpcDiagnosticsOff')){
    $before=[pscustomobject]@{inputs=@($hiddenPath+':A')};$after=[pscustomobject]@{inputs=@($hiddenPath+':B')}
    Assert-Route ((Get-WorkloadCheckFingerprint $before $consumer) -cne (Get-WorkloadCheckFingerprint $after $consumer)) ('ordinary native window owns real hidden-entry prerequisite '+$consumer)
}
# Real Git-root and Windows-root callers must launch identical argv, rather
# than obtaining incompatible evidence signatures for the same directory.
$rootForms=@($repositoryRoot,$repositoryRoot.Replace([char]'\',[char]'/'))
$rootPlans=@(foreach($rootForm in $rootForms){
    $checks=Join-Path $rootForm 'artifacts/build/Debug/checks'
    $architecture=Join-Path $rootForm 'artifacts/build/Debug/work/bin/JueMingR.ArchitectureTests/x86/Debug/net472/JueMingR.ArchitectureTests.exe'
    $rows=@(Get-WorkloadPlan $rootForm $checks $architecture @('RootContract|core') @('core','combat-host','workload-tools') | ForEach-Object {
        $_.name+':'+(Get-WorkloadHash (@($_.executable)+@($_.arguments)))
    } | Sort-Object)
    [pscustomobject]@{rows=($rows -join "`n")}
})
Assert-Route ($rootPlans[0].rows -ceq $rootPlans[1].rows) 'Git and native Windows root spellings produce identical complete launch signatures'
$dispatchPath='tests/NativeWorldTextProbe/NativeScopeDispatch.cs'
$dispatchRoute=Get-WorkloadRoute @($dispatchPath)
Assert-Route ($dispatchRoute.unknown.Count -eq 0 -and $dispatchRoute.groups -contains 'combat-host' -and $dispatchRoute.groups -contains 'legacy-worker') 'actual native entry boundary routes its production and worker consumers'
foreach($consumer in @('native-NpcCaster','native-NpcWorkerFields','native-JourneyCpu','native-BrowserCpu')){
    Assert-Route ((Get-WorkloadCheckFingerprint ([pscustomobject]@{inputs=@($dispatchPath+':A')}) $consumer) -cne (Get-WorkloadCheckFingerprint ([pscustomobject]@{inputs=@($dispatchPath+':B')}) $consumer)) ('shared native dispatcher invalidates actual consumer '+$consumer)
}
$twoFileTools=@('scripts/build-setup-from-existing-pair.ps1','scripts/phase0s/Read-TwoFilePackageMetadata.ps1')
$cleanupTools=@('scripts/phase0s/ManualTestBuild.Support.ps1','scripts/phase0s/PackageCleanup.Support.ps1',
    'scripts/phase0s/TransientBuildCleanup.ps1','tests/Phase0S/Invoke-PackageCleanupChecks.ps1','tests/TwoFileDistribution/TransientBuildCleanupChecks.ps1')
$deploymentGroups=@('core','package-tools','workload-tools')
foreach($path in (@('src/JueMingR.Bootstrap/BundlePayload.cs','src/JueMingR.Setup/InstallService.cs','scripts/TwoFileBundle.Support.ps1','tests/TwoFileDistribution/SetupChecks.ps1','tests/TwoFileColdStart/Program.cs','tests/Phase0S/Invoke-TwoFileColdStartChecks.ps1')+$twoFileTools)){
    $route=Get-WorkloadRoute @($path)
    Assert-Route ($route.unknown.Count -eq 0 -and (($route.groups|Sort-Object)-join ',') -ceq (($deploymentGroups|Sort-Object)-join ',')) ('two-file deployment input has its complete tool responsibility: '+$path)
}
# Isolated tool-only inputs have exactly five consumers. This is not the plan
# for a full task that also changes Bootstrap, Setup, or shared Host behavior.
$toolChecks=@('workload-Routing','workload-Evidence','workload-Failure','workload-DevelopmentCandidate','workload-PackageVerification')
foreach($toolInput in @(
    @{label='existing-pair Setup';paths=@($twoFileTools[0])},
    @{label='isolated metadata reader';paths=@($twoFileTools[1])},
    @{label='combined pair tools';paths=$twoFileTools},
    @{label='shared cleanup lease';paths=@('scripts/workload/Workload.Cleanup.ps1')},
    @{label='post-package cleanup';paths=$cleanupTools}
)){
    $route=Get-WorkloadRoute $toolInput.paths
    Assert-Route ($route.unknown.Count -eq 0 -and (($route.groups|Sort-Object)-join ',') -ceq (($deploymentGroups|Sort-Object)-join ',')) ('exact deployment groups: '+$toolInput.label)
    $toolPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $route.groups)
    Assert-Route ($toolPlan.Count -eq $toolChecks.Count -and (($toolPlan.name|Sort-Object)-join ',') -ceq (($toolChecks|Sort-Object)-join ',')) ('actual five-check tool plan, each once: '+$toolInput.label)
}
$unregisteredTool='scripts/unregistered-two-file-helper.ps1'
$unknownToolRoute=Get-WorkloadRoute @($unregisteredTool)
Assert-Route ($unknownToolRoute.unknown.Count -eq 1 -and $unknownToolRoute.unknown[0] -ceq $unregisteredTool) 'unregistered top-level executable still blocks delivery'
$mixedToolRoute=Get-WorkloadRoute ($twoFileTools+@('src/JueMingR.TerrariaHost/Input/HostInputState.cs'))
$mixedToolPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $mixedToolRoute.groups)
Assert-Route ($mixedToolRoute.unknown.Count -eq 0 -and $mixedToolRoute.groups -contains 'package-tools' -and $mixedToolRoute.groups -contains 'workload-tools' -and $mixedToolRoute.groups -contains 'shared-host' -and $mixedToolPlan.name -contains 'native-FishingCpu' -and $mixedToolPlan.name -contains 'native-CombatCpu') 'pair tools plus shared Host input retain real business propagation'
# Graphics remains an explicit specialist. Editing its inputs must still select
# the registered module CPU responsibility rather than an unknown native leaf.
$previewVisual='tests/NativeWorldTextProbe/NativeWorldGenPreviewVisualChecks.cs'
$previewRoute=Get-WorkloadRoute @($previewVisual)
Assert-Route ($previewRoute.unknown.Count -eq 0 -and $previewRoute.groups -contains 'worldgen-preview') 'preview visual input selects the registered module group'
$previewPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $previewRoute.groups|ForEach-Object {$_.name})
Assert-Route ($previewPlan -contains 'native-WorldGenPreviewCpu' -and $previewPlan -notcontains 'native-WorldGenPreviewVisual' -and $previewPlan -notcontains 'native-NpcEyeBoss') 'preview visual edit selects CPU responsibility without implicit graphics or unrelated NPC work'
# The selection leaf also owns Step, a native update/purity fixture consumed
# by actual Effects/Aim/Control/Mechanics and visual callers. A private-test
# edit still changes this shared file under the current whole-file proof.
$selectionPath='tests/NativeWorldTextProbe/NativeCombatSelectionPreviewChecks.cs'
# NativeChecks sends each named family through the actual Effects.Run owner;
# its whole-file shared fixture proof also binds these finite consumers. The
# three narrow bodies retain the same aim/control fixture through Initialize.
# Keep this independent list in step with the actual C# entry/Run contracts.
$reviewedSharedConsumers=@('native-CombatEffectsNailCpu','native-CombatEffectsPiranhaCpu','native-CombatEffectsPhoenixCpu','native-CombatEffectsSpecialArrowCpu','native-CombatEffectsAttachedShotCpu','native-CombatEffectsPhantasmEchoCpu','native-CombatEffectsBetsyFlameCpu','native-CombatEffectsArcSwingCpu','native-CombatEffectsHomingEffectCpu','native-CombatEffectsJoustingLanceCpu','native-CombatEffectsWhipStarCpu','native-CombatEffectsThornCpu','native-DirectionalControl','native-NpcSelectedContinuation','native-TerrainLine')
# Only these family bodies actually call SelectionPreview.Step; sharing the
# aggregate entry does not call its sibling bodies.
$selectionFamilyConsumers=@('native-CombatEffectsPhoenixCpu','native-CombatEffectsAttachedShotCpu','native-CombatEffectsBetsyFlameCpu','native-CombatEffectsArcSwingCpu','native-CombatEffectsThornCpu','native-DirectionalControl','native-NpcSelectedContinuation','native-TerrainLine')
$selectionConsumers=@('native-CombatAimCpu','native-CombatControlCpu','native-CombatMechanicsCpu','native-CombatEffectsCpu','native-CombatIntegrationCpu','native-CombatCosts','native-CombatAttackCosts','native-CombatImpactVisual','native-CombatVisual','native-AfkModeCompletionCpu','native-AfkModeBorrowCpu','native-AfkModeBackgroundCpu','native-CombatFoxsparksCpu')+$selectionFamilyConsumers
Assert-Route (((Get-WorkloadPathChecks $selectionPath|Sort-Object)-join '|') -ceq (($selectionConsumers|Sort-Object)-join '|')) 'selection shared Step binds its complete actual consumer union'
$selectionRoute=Get-WorkloadRoute @($selectionPath)
$selectionPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $selectionRoute.groups|ForEach-Object {$_.name})
foreach($consumer in $selectionConsumers){
    if($consumer -in @('native-CombatImpactVisual','native-CombatVisual','native-CombatAttackCosts')){continue}
    Assert-Route ($selectionPlan -contains $consumer) ('shared Step actual parent selected '+$consumer)
    $before=[pscustomobject]@{inputs=@($selectionPath+':'+('A'*64))}
    $after=[pscustomobject]@{inputs=@($selectionPath+':'+('B'*64))}
    Assert-Route ((Get-WorkloadCheckFingerprint $before $consumer) -cne (Get-WorkloadCheckFingerprint $after $consumer)) ('shared Step bytes invalidate actual consumer proof '+$consumer)
}
Assert-Route ((Get-WorkloadCheckFingerprint $before 'native-NpcEyeBoss') -ceq (Get-WorkloadCheckFingerprint $after 'native-NpcEyeBoss')) 'shared Step edit does not invalidate unrelated NPC motion proof'
Assert-Route ($selectionPlan -notcontains 'native-NpcEyeBoss' -and $selectionPlan -notcontains 'native-CombatNavigationCpu') 'shared Step has no unrelated NPC or navigation consumer'
$attackConsumers=@('native-CombatAimCpu','native-CombatControlCpu','native-CombatGuidedNavigationCpu','native-CombatNavigationCpu','native-CombatMechanicsCpu','native-CombatEffectsCpu','native-CombatIntegrationCpu','native-CombatInputGeometryCpu','native-CombatSkyActionCpu','native-CombatCosts','native-CombatAttackCosts','native-CombatCpu','native-CombatYoyoCausal','native-CombatAimUi','native-CombatImpactVisual','native-CombatVisual')+$reviewedSharedConsumers
foreach($path in @('src/JueMingR.TerrariaHost/Combat/HostAttackControl.cs','src/JueMingR.TerrariaHost/Combat/HostAttackWindow.cs','src/JueMingR.TerrariaHost/Combat/HostYoyoNavigation.cs')){
    $consumers=@(Get-WorkloadPathChecks $path)
    Assert-Route ((($consumers|Sort-Object)-join '|') -ceq (($attackConsumers|Sort-Object)-join '|')) ('three attack owners bind all direct consumers '+$path)
    $route=Get-WorkloadRoute @($path)
    Assert-Route ($route.unknown.Count -eq 0 -and $route.groups -notcontains 'combat-host' -and $route.groups -notcontains 'legacy-worker') 'attack owners do not select unrelated NPC families'
    $plan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $route.groups|ForEach-Object {$_.name})
    foreach($name in @('native-CombatControlCpu','native-CombatCosts','native-CombatCpu','native-CombatYoyoCausal')){Assert-Route ($plan -contains $name) ('actual attack parent consumer selected '+$name)}
    Assert-Route ($plan -notcontains 'native-CombatNavigationCpu' -and $plan -notcontains 'native-CombatAttackCosts' -and $plan -notcontains 'native-NpcBasicMotion') 'parent plan neither duplicates specialist children nor selects NPC motion'
}
# This task's explicit leaf runs its actual Source/native/receiver helpers,
# without selecting the broad Aim or Effects matrices as a side effect.
$skyOnly=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() @('check:native-CombatSkyActionCpu')|ForEach-Object {$_.name})
Assert-Route ($skyOnly.Count -eq 1 -and $skyOnly[0] -ceq 'native-CombatSkyActionCpu') 'explicit sky scope dispatches exactly its one actual native leaf'
foreach($skyPath in @('NativeCombatSkyActionChecks.cs','NativeCombatSkyNextPoseChecks.cs','NativeCombatLunarChecks.cs','NativeCombatReflectionSeamsChecks.cs','NativeCombatSkyChecks.cs','NativeCombatFixedSkyChecks.cs','NativeCombatDedupModelChecks.cs','NativeCombatDedupReasons.cs','NativeCombatAmmoChecks.cs','NativeCombatPlacedPulseChecks.cs','NativeCombatClingerWallChecks.cs','NativeCombatDedupChecks.cs','NativeCombatBallisticCandidateChecks.cs','NativeCombatControlPreviewChecks.cs','NativeCombatAimFixture.cs','NativeCombatBalancedAimChecks.cs','NativeCombatWorkerAssetChecks.cs')){
    $skyFile='tests/NativeWorldTextProbe/'+$skyPath
    Assert-Route (@(Get-WorkloadPathChecks $skyFile) -contains 'native-CombatSkyActionCpu') ('actual sky helper is bound '+$skyPath)
    $skyBefore=[pscustomobject]@{inputs=@($skyFile+':'+('A'*64))};$skyAfter=[pscustomobject]@{inputs=@($skyFile+':'+('B'*64))}
    Assert-Route ((Get-WorkloadCheckFingerprint $skyBefore 'native-CombatSkyActionCpu') -cne (Get-WorkloadCheckFingerprint $skyAfter 'native-CombatSkyActionCpu')) ('changed actual sky helper invalidates the proof '+$skyPath)
}
Assert-Route (@(Get-WorkloadCheckGroups 'native-CombatSkyActionCpu') -notcontains 'legacy-worker') 'sky CPU does not inherit the worker catalogue'
foreach($movementPath in @('src/JueMingR.TerrariaHost/Movement/MovementSession.cs','src/JueMingR.TerrariaHost/Input/HostInputState.cs','src/JueMingR.Platform/Settings/PreferenceDocument.cs','@full')){
    $movementRoute=Get-WorkloadRoute @($movementPath)
    $movementPlan=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $movementRoute.groups | ForEach-Object {$_.name})
    foreach($movementScope in @('native-MovementJumpCpu','native-MovementDashCpu','native-MovementTeleportCpu')){Assert-Route ($movementPlan -contains $movementScope) ('movement native cumulative propagation '+$movementPath+' '+$movementScope)}
    Assert-Route ($movementPlan -notcontains 'native-MovementOriginal') 'actual device/content original specialist is separate from CPU cumulative plan'
}
try {
    Invoke-WorkloadGit $fixtureRoot @('init', '--quiet') | Out-Null
    Invoke-WorkloadGit $fixtureRoot @('config', 'core.autocrlf', 'false') | Out-Null
    $cases = [ordered]@{
        'src/JueMingR.TerrariaHost/Movement/MovementSession.cs' = 'movement-host';
        'src/JueMingR.Features/Movement/ContinuousDashGesture.cs' = 'movement-host';
        'src/JueMingR.TerrariaHost/F5/MovementControls.cs' = 'movement-host';
        'tests/JueMingR.ArchitectureTests/Movement/MovementPreferenceChecks.cs' = 'movement-host';
        'src/JueMingR.TerrariaHost/Feedback/NativePopupText.cs' = 'shared-host';
        'src/JueMingR.TerrariaHost/Feedback/LocalShortFeedback.cs' = 'shared-host';
        'tests/NativeWorldTextProbe/NativeShortFeedbackChecks.cs' = 'shared-host';
        'src/JueMingR.TerrariaHost/Recovery/HostRecovery.cs' = 'recovery-host';
        'src/JueMingR.TerrariaHost/Tools/AutoCapture.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativeFishingBorrowChecks.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativeToolCadenceChecks.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativeToolExecutionChecks.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativeToolWaitChecks.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativeSeedDiscoveryChecks.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativePageCompositionChecks.cs' = 'tools-host';
        'tests/NativeWorldTextProbe/NativeRecoveryChecks.cs' = 'recovery-host';
        'src/JueMingR.TerrariaHost/About/AboutPage.cs' = 'about-host';
        'src/JueMingR.TerrariaHost/Onboarding/HostOnboarding.cs' = 'about-host';
        'src/JueMingR.Features/Onboarding/OnboardingState.cs' = 'about-host';
        'src/JueMingR.TerrariaHost/About/Assets/wechat.png' = 'about-host';
        'tests/Phase0U/AboutChecks.cs' = 'about-host';
        'tests/JueMingR.ArchitectureTests/OnboardingFailureChecks.cs' = 'about-host';
        'tests/NativeWorldTextProbe/NativeAboutVisualChecks.cs' = 'about-host';
        'src/JueMingR.TerrariaHost/CoinDeposit/CoinTransfer.cs' = 'coin-deposit-host';
        'src/JueMingR.Features/CoinDeposit/CoinIntent.cs' = 'coin-deposit-host';
        'src/JueMingR.Platform/Items/ItemOperationOwnership.cs' = 'coin-deposit-host';
        'src/JueMingR.TerrariaHost/Items/ItemPendingGuards.cs' = 'coin-deposit-host';
        'src/JueMingR.TerrariaHost/Items/ItemSourceHooks.cs' = 'coin-deposit-host';
        'src/JueMingR.TerrariaHost/Input/HostInputState.cs' = 'coin-deposit-host';
        'src/JueMingR.TerrariaHost/QuickItems/QuickItemUse.cs' = 'quick-items-host';
        'src/JueMingR.TerrariaHost/KeepFavorited/FavoriteHooks.cs' = 'quick-items-host';
        'src/JueMingR.TerrariaHost/Notes/NotesCards.cs' = 'notes-host';
        'src/JueMingR.TerrariaHost/EntityLabels/StyleEditor.cs' = 'style-host';
        'src/JueMingR.Features/WorldObjectText/OpenedPositionStore.cs' = 'records';
        'src/JueMingR.Platform/Persistence/DocumentWorker.cs' = 'storage-host';
        'src/JueMingR.Infrastructure/Storage/AtomicFileDocument.cs' = 'storage-host';
        'src/JueMingR.TerrariaHost/F5/F5Layout.cs' = 'shared-host';
        'src/JueMingR.Features/Biomes/BiomeDisplayFeature.cs' = 'shared-host';
        'src/JueMingR.TerrariaHost/Hotkeys/HostHotkeys.cs' = 'shared-host';
        'src/JueMingR.TerrariaHost/Phase0TBiomeRuntime.cs' = 'shared-host';
        'src/JueMingR.TerrariaHost/Information/InformationHud.cs' = 'shared-host';
        'src/JueMingR.Features/Information/InformationPreferenceCodec.cs' = 'storage-host';
        'src/JueMingR.Platform/Information/InformationObservation.cs' = 'shared-host';
        'src/JueMingR.Features/DeathHistory/DeathArchive.cs' = 'death-host';
        'src/JueMingR.TerrariaHost/WorldTime/WorldTimeSourceHooks.cs' = 'death-host';
        'src/JueMingR.Features/MapMarkers/MarkerLibrary.cs' = 'map-host';
        'src/JueMingR.Features/Exploration/ExplorationCounter.cs' = 'map-host';
        'src/JueMingR.Features/Footprints/FootprintRecorder.cs' = 'footprints-host';
        'src/JueMingR.TerrariaHost/ItemBrowser/NativeItemCatalog.cs' = 'browser-host';
        'src/JueMingR.Platform/ItemCatalog/CatalogItem.cs' = 'browser-host';
        'src/JueMingR.Features/ChestLocator/ChestKnowledge.cs' = 'browser-host';
        'src/JueMingR.Features/Announcements/SafeChatText.cs' = 'browser-host';
        'src/JueMingR.Features/Text/TextEditBuffer.cs' = 'notes-host';
        'src/JueMingR.TerrariaHost/Notes/NotesClipboard.cs' = 'notes-host';
        'src/JueMingR.TerrariaHost/Notes/NotesInput.cs' = 'notes-host';
        'src/JueMingR.TerrariaHost/Notes/NotesPresentation.cs' = 'notes-host';
        'src/JueMingR.Features/WorldObjectText/WorldObjectResolver.cs' = 'world-host';
        'src/JueMingR.TerrariaHost/World/WorldTileObservation.cs' = 'world-host';
        'src/JueMingR.Platform/WorldTargets/WorldTargetObservation.cs' = 'world-host';
        'src/JueMingR.TerrariaHost/Map/FullscreenMapDrawing.cs' = 'map-host';
        'docs/guide.md' = 'core';
        'review-materials/aim-dedup-repair-20261014/evidence.md' = 'core';
        'review-materials/aim-dedup-repair-20261014/F-natural-time-summary.csv' = 'core';
        'review-materials/aim-dedup-repair-20261014/validation-map.json' = 'core'
    }
    $exactGroups = @{
        'src/JueMingR.TerrariaHost/Tools/AutoCapture.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/NativeWorldTextProbe/NativeFishingBorrowChecks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/NativeWorldTextProbe/NativeToolCadenceChecks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/NativeWorldTextProbe/NativeToolExecutionChecks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/NativeWorldTextProbe/NativeToolWaitChecks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/NativeWorldTextProbe/NativeSeedDiscoveryChecks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.TerrariaHost/Processing/HostProcessing.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.Features/Processing/ProcessingSettings.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/JueMingR.ArchitectureTests/Processing/ProcessingChecks.cs' = @('core','processing-host');
        'tests/NativeWorldTextProbe/NativeProcessingUiChecks.cs' = @('core','processing-host');
        'tests/NativeWorldTextProbe/NativeExtractionChecks.cs' = @('core','processing-host');
        'tests/NativeWorldTextProbe/NativeReforgeChecks.cs' = @('core','processing-host');
        'src/JueMingR.TerrariaHost/Recovery/RecoveryHooks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.TerrariaHost/Recovery/RecoveryBankGuards.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.TerrariaHost/Recovery/RecoverySource.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.TerrariaHost/Input/TextEditInput.cs' = @('core','shared-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.TerrariaHost/Input/SingleLineEditView.cs' = @('core','shared-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.Platform/Items/ItemOperationOwnership.cs' = @('core','shared-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');

        'src/JueMingR.TerrariaHost/Recovery/HostRecovery.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'tests/NativeWorldTextProbe/NativeRecoveryChecks.cs' = @('core','recovery-host');
        'src/JueMingR.TerrariaHost/About/AboutPage.cs' = @('core','about-host');
        'src/JueMingR.TerrariaHost/Onboarding/HostOnboarding.cs' = @('core','about-host');
        'src/JueMingR.Features/Onboarding/OnboardingState.cs' = @('core','about-host');
        'src/JueMingR.TerrariaHost/About/Assets/wechat.png' = @('core','about-host');
        'tests/Phase0U/AboutChecks.cs' = @('core','about-host');
        'tests/JueMingR.ArchitectureTests/OnboardingFailureChecks.cs' = @('core','about-host');
        'tests/NativeWorldTextProbe/NativeAboutVisualChecks.cs' = @('core','about-host');
        'src/JueMingR.TerrariaHost/CoinDeposit/CoinTransfer.cs' = @('core','coin-deposit-host','recovery-host');
        'src/JueMingR.Features/CoinDeposit/CoinIntent.cs' = @('core','coin-deposit-host','recovery-host');
        'src/JueMingR.TerrariaHost/QuickItems/QuickItemUse.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.TerrariaHost/KeepFavorited/FavoriteHooks.cs' = @('core','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.Features/Text/TextEditBuffer.cs' = @('core','notes-host','map-host','footprints-host','browser-host','processing-host');
        'src/JueMingR.TerrariaHost/Notes/NotesClipboard.cs' = @('core','notes-host','browser-host','about-host','processing-host');
        'src/JueMingR.TerrariaHost/Notes/NotesInput.cs' = @('core','notes-host','browser-host','processing-host');
        'src/JueMingR.TerrariaHost/Notes/NotesPresentation.cs' = @('core','notes-host','about-host');
        'src/JueMingR.Features/WorldObjectText/WorldObjectResolver.cs' = @('core','world-host','browser-host');
        'src/JueMingR.TerrariaHost/World/WorldTileObservation.cs' = @('core','world-host','browser-host','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.Platform/WorldTargets/WorldTargetObservation.cs' = @('core','world-host','browser-host','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host');
        'src/JueMingR.TerrariaHost/ItemBrowser/NativeItemCatalog.cs' = @('core','browser-host','blueprint-host');
        'src/JueMingR.TerrariaHost/Hotkeys/HostHotkeys.cs' = @('core','shared-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.TerrariaHost/F5/F5Layout.cs' = @('core','shared-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.TerrariaHost/Input/HostInputState.cs' = @('core','shared-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.Platform/Persistence/DocumentWorker.cs' = @('core','storage-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.Infrastructure/Storage/AtomicFileDocument.cs' = @('core','storage-host','death-host','map-host','footprints-host','browser-host','quick-items-host','coin-deposit-host','about-host','recovery-host','processing-host','tools-host');
        'src/JueMingR.TerrariaHost/Notes/NotesCards.cs' = @('core','notes-host');
        'src/JueMingR.Features/WorldObjectText/OpenedPositionStore.cs' = @('core','records');
        'src/JueMingR.TerrariaHost/EntityLabels/StyleEditor.cs' = @('core','style-host');
        'src/JueMingR.Features/DeathHistory/DeathArchive.cs' = @('core','death-host');
        'docs/guide.md' = @('core')
    }
    foreach ($name in @('NativeMaterialPlacement','NativePlacementNames','HostItemKnowledge')) {
        $path = 'src/JueMingR.TerrariaHost/ItemBrowser/' + $name + '.cs'
        $cases[$path] = 'blueprint-host'; $exactGroups[$path] = @('core','browser-host','blueprint-host')
    }
    foreach ($name in @('PreparedItemIcons','ItemsRenderer')) {
        $path = 'src/JueMingR.TerrariaHost/Items/' + $name + '.cs'
        $cases[$path] = 'storage-host'; $exactGroups[$path] = @($exactGroups['src/JueMingR.Platform/Persistence/DocumentWorker.cs'] + 'companion-host')
    }
    foreach ($name in @('HostBlueprint','BlueprintHooks')) {
        $path = 'src/JueMingR.TerrariaHost/Blueprint/' + $name + '.cs'
        $cases[$path] = 'blueprint-host'; $exactGroups[$path] = @('core','blueprint-host','tools-host','quick-items-host','coin-deposit-host','recovery-host','processing-host')
    }
    # Exercise production-only regressions too: a test-file edit must not be
    # required to select these assertions. Shared facts retain all consumers.
    foreach ($name in @('NetGeometry','AutoMining','MiningOverlay','MiningEligibility','HerbHarvest','HerbField','FishingBorrow','ToolHooks')) {
        $path = 'src/JueMingR.TerrariaHost/Tools/' + $name + '.cs'
        $cases[$path] = 'tools-host'; $exactGroups[$path] = $exactGroups['src/JueMingR.TerrariaHost/Tools/AutoCapture.cs']
    }
    $exactGroups['src/JueMingR.TerrariaHost/Tools/NetGeometry.cs'] += 'companion-host'
    $cases['src/JueMingR.TerrariaHost/Fishing/FishingChum.cs'] = 'fishing-host'
    $exactGroups['src/JueMingR.TerrariaHost/Fishing/FishingChum.cs'] = @('core','fishing-host','companion-host')
    foreach ($name in @('NativeCaptureWorkloadChecks','NativeToolsCacheChecks','NativeToolsWorkloadChecks','NativeCaptureChecks')) {
        $path = 'tests/NativeWorldTextProbe/' + $name + '.cs'
        $cases[$path] = 'tools-host'; $exactGroups[$path] = $exactGroups['src/JueMingR.TerrariaHost/Tools/AutoCapture.cs']
    }
    foreach ($path in @('src/JueMingR.TerrariaHost/Fishing/FishingEquipment.cs','src/JueMingR.Features/Fishing/FishFilter.cs','tests/JueMingR.ArchitectureTests/Fishing/FishingChecks.cs','tests/NativeWorldTextProbe/NativeFishingChecks.cs','tests/NativeWorldTextProbe/NativeFishingUiChecks.cs','tests/NativeWorldTextProbe/NativeFishingNetworkChecks.cs','tests/NativeWorldTextProbe/NativePlayerRenameChecks.cs','tests/NativeWorldTextProbe/NativeBackgroundAutomationChecks.cs','tests/NativeWorldTextProbe/NativeF5AutomationChecks.cs')) {
        $cases[$path] = 'fishing-host'; $exactGroups[$path] = @('core','fishing-host')
    }
    $exactGroups['tests/NativeWorldTextProbe/NativePlayerRenameChecks.cs'] += 'check:native-RecoveryCpu'
    $exactGroups['tests/NativeWorldTextProbe/NativeToolExecutionChecks.cs'] += @('check:native-BlueprintQualificationCpu','check:native-CompanionNavigationCpu','check:native-CompanionCountedMiningCpu','check:native-CompanionManualModelCpu')
    foreach ($path in @($exactGroups.Keys)) {
        if ($exactGroups[$path] -contains 'tools-host' -or $path -in @('src/JueMingR.Features/Text/TextEditBuffer.cs','src/JueMingR.TerrariaHost/Notes/NotesClipboard.cs')) {
            $exactGroups[$path] = @($exactGroups[$path] + 'fishing-host' | Sort-Object -Unique)
        }
    }
    foreach ($path in @($exactGroups.Keys)) {
        $expected = @($exactGroups[$path])
        if ($expected -contains 'shared-host' -or $expected -contains 'storage-host' -or $expected -contains 'tools-host') { $expected += 'combat-host' }
        if ($expected -contains 'shared-host' -or $expected -contains 'storage-host') {
            $expected += 'legacy-worker'
            $expected += @('notes-host','records','style-host','world-host','hotkeys','preferences','information','guidance','entity','items','biomes','pages-host','movement-host','view-host','journey-host','blueprint-host')
        }
        if ($expected -contains 'fishing-host') { $expected += 'information' }
        if ($expected -contains 'quick-items-host' -or $expected -contains 'notes-host') { $expected += 'hotkeys' }
        if ($expected -contains 'processing-host') { $expected += 'items' }
        if ($expected -contains 'world-host') { $expected += @('records','entity') }
        if ($expected -contains 'tools-host') { $expected += 'pages-host' }
        $exactGroups[$path] = @($expected | Sort-Object -Unique)
    }
    $cases['tests/NativeWorldTextProbe/NativePageCompositionChecks.cs'] = 'pages-host'
    $cases['tests/NativeWorldTextProbe/NativeCombatDedupChecks.cs'] = 'combat-host'
    $cases['tests/NativeWorldTextProbe/NativeCombatDedupPremiseChecks.cs'] = 'combat-host'
    $cases['tests/NativeWorldTextProbe/NativeCombatDedupReasons.cs'] = 'combat-host'
    $cases['tests/NativeWorldTextProbe/NativeCombatDedupPrefixChecks.cs'] = 'combat-host'
    $cases['tests/NativeWorldTextProbe/NativeCombatDedupModelChecks.cs'] = 'combat-host'
    $cases['tests/NativeWorldTextProbe/NativeCombatDedupSourceChecks.cs'] = 'combat-host'
    $exactGroups['tests/NativeWorldTextProbe/NativePageCompositionChecks.cs'] = @('core','hotkeys','pages-host')
    $cases['src/JueMingR.TerrariaHost/Npcs/NativeNpcObservation.cs'] = 'tools-host'
    $exactGroups['src/JueMingR.TerrariaHost/Npcs/NativeNpcObservation.cs'] = @($exactGroups['src/JueMingR.TerrariaHost/F5/F5Layout.cs'] + 'storage-host' | Sort-Object -Unique)
    foreach ($path in $cases.Keys) { Write-Fixture $path "baseline`n" }
    Invoke-WorkloadGit $fixtureRoot @('add', '.') | Out-Null
    Invoke-WorkloadGit $fixtureRoot @('-c', 'user.name=Workload fixture', '-c', 'user.email=fixture@example.invalid', '-c', 'commit.gpgSign=false', 'commit', '--quiet', '-m', 'fixture baseline') | Out-Null
    $baseline = [string](Invoke-WorkloadGit $fixtureRoot @('rev-parse', 'HEAD'))
    foreach ($path in $cases.Keys) {
        Write-Fixture $path "changed`n"
        $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
        $leaf=@(Get-WorkloadPathChecks $path)
        if($leaf.Count){
            $actual=@(Get-WorkloadPlan $repositoryRoot 'checks' 'architecture.exe' @() $route.groups | ForEach-Object {$_.name})
            $nativeCpu=Get-WorkloadNativeScopes
            $automaticLeaf=@($leaf | Where-Object {-not $_.StartsWith('native-') -or $nativeCpu.Contains($_.Substring(7))})
            foreach($specialist in @($leaf | Where-Object {$_ -notin $automaticLeaf})){
                Assert-Route ((Read-WorkloadNativeDispatch).leaves.ContainsKey($specialist.Substring(7))) ('excluded graphical leaf remains an exact explicit specialist '+$specialist)
            }
            Assert-Route ((($actual|Sort-Object)-join '|') -ceq (($automaticLeaf|Sort-Object)-join '|')) ('leaf dispatch exact automatic consumers '+$path)
            Write-Fixture $path "baseline`n";continue
        }
        Assert-Route ($changes.paths.Count -eq 1 -and $changes.paths[0] -ceq $path -and $route.groups -contains $cases[$path]) ('actual unstaged route ' + $path)
        Assert-Route (-not $route.slowGraphics -and $route.unknown.Count -eq 0) 'known local/document edits never automatically launch slow graphics'
        if ($exactGroups.ContainsKey($path)) {
            Assert-Route ((@($route.groups | Sort-Object) -join ',') -ceq (@($exactGroups[$path] | Sort-Object) -join ',')) ('exact consumers, without all-group fallback: ' + $path)
        }
        if ($path -ceq 'docs/guide.md') { Assert-Route ($route.groups.Count -eq 1) 'behaviorless document selects core only' }
        Write-Output ('PASS route: ' + $path + ' -> ' + ($route.groups -join ', '))
        Write-Fixture $path "baseline`n"
    }
    # A local feature edit plus a shared edit must retain the shared consumers.
    $aboutPath = 'src/JueMingR.TerrariaHost/About/AboutPage.cs'; $sharedPath = 'src/JueMingR.TerrariaHost/F5/F5Layout.cs'
    Write-Fixture $aboutPath "mixed`n"; Write-Fixture $sharedPath "mixed`n"
    $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
    Assert-Route ($changes.paths.Count -eq 2 -and (($route.groups | Sort-Object) -join ',') -ceq (($exactGroups[$sharedPath] | Sort-Object) -join ',')) 'mixed About/F5 diff retains exact shared consumers'
    Write-Fixture $aboutPath "baseline`n"; Write-Fixture $sharedPath "baseline`n"
    $fishingPath = 'src/JueMingR.TerrariaHost/Fishing/FishingEquipment.cs'
    Write-Fixture $fishingPath "mixed`n"; Write-Fixture $sharedPath "mixed`n"
    $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
    Assert-Route ($changes.paths.Count -eq 2 -and ($route.groups -join ',') -ceq (($exactGroups[$sharedPath] | Sort-Object) -join ',')) 'mixed Fishing/F5 retains all shared consumers'
    Write-Fixture $fishingPath "baseline`n"; Write-Fixture $sharedPath "baseline`n"
    Invoke-WorkloadGit $fixtureRoot @('rm','--quiet',$fishingPath) | Out-Null
    $route = Get-WorkloadRoute (Get-WorkloadChanges $fixtureRoot $baseline).paths
    Assert-Route (($route.groups -join ',') -ceq 'core,fishing-host,information') 'Fishing deletion keeps its own checks'
    Write-Fixture $fishingPath "baseline`n"; Invoke-WorkloadGit $fixtureRoot @('add',$fishingPath) | Out-Null
    $fishingRename = 'src/JueMingR.TerrariaHost/Fishing/FormerInput.cs'
    Invoke-WorkloadGit $fixtureRoot @('mv',$sharedPath,$fishingRename) | Out-Null
    $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
    Assert-Route ($changes.paths.Count -eq 2 -and ($route.groups -join ',') -ceq (($exactGroups[$sharedPath] | Sort-Object) -join ',')) 'rename from shared to Fishing retains deleted provider consumers'
    Invoke-WorkloadGit $fixtureRoot @('mv',$fishingRename,$sharedPath) | Out-Null
    Invoke-WorkloadGit $fixtureRoot @('rm', '--quiet', $aboutPath) | Out-Null
    $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
    Assert-Route ($changes.paths.Count -eq 1 -and ($route.groups -join ',') -ceq 'about-host,core') 'About deletion selects only core and feature checks'
    Write-Fixture $aboutPath "baseline`n"; Invoke-WorkloadGit $fixtureRoot @('add', $aboutPath) | Out-Null
    $renamedPath = 'src/JueMingR.TerrariaHost/About/FormerF5Layout.cs'
    Invoke-WorkloadGit $fixtureRoot @('mv', $sharedPath, $renamedPath) | Out-Null
    $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
    Assert-Route ($changes.paths.Count -eq 2 -and $changes.paths -contains $sharedPath -and $changes.paths -contains $renamedPath -and (($route.groups | Sort-Object) -join ',') -ceq (($exactGroups[$sharedPath] | Sort-Object) -join ',')) 'rename into About retains consumers of deleted shared path'
    Invoke-WorkloadGit $fixtureRoot @('mv', $renamedPath, $sharedPath) | Out-Null
    $notesPath = [string]@($cases.Keys)[0]
    Write-Fixture $notesPath "staged`n"; Invoke-WorkloadGit $fixtureRoot @('add', $notesPath) | Out-Null
    Write-Fixture $notesPath "baseline`n"
    Assert-Route ((Get-WorkloadChanges $fixtureRoot $baseline).paths -contains $notesPath) 'index and worktree cancellation must remain in routing input'
    Invoke-WorkloadGit $fixtureRoot @('add', $notesPath) | Out-Null
    $old = 'src/JueMingR.TerrariaHost/EntityLabels/StyleEditor.cs'; $new = 'src/JueMingR.TerrariaHost/EntityLabels/StyleDraft.cs'
    Invoke-WorkloadGit $fixtureRoot @('mv', $old, $new) | Out-Null
    $changes = Get-WorkloadChanges $fixtureRoot $baseline
    Assert-Route ($changes.paths -contains $old -and $changes.paths -contains $new) 'rename must cover deleted and added paths'
    Invoke-WorkloadGit $fixtureRoot @('-c', 'user.name=Workload fixture', '-c', 'user.email=fixture@example.invalid', '-c', 'commit.gpgSign=false', 'commit', '--quiet', '-m', 'rename') | Out-Null
    Write-Fixture 'docs/guide.md' "second commit`n"; Invoke-WorkloadGit $fixtureRoot @('add', '.') | Out-Null
    Invoke-WorkloadGit $fixtureRoot @('-c', 'user.name=Workload fixture', '-c', 'user.email=fixture@example.invalid', '-c', 'commit.gpgSign=false', 'commit', '--quiet', '-m', 'docs') | Out-Null
    Assert-Route ((Get-WorkloadChanges $fixtureRoot $baseline).paths -contains $old) 'full baseline delta includes earlier commits'
    $identity = Get-WorkloadIdentity $fixtureRoot; Write-Fixture 'unclassified/new.cs' "new`n"
    $changes = Get-WorkloadChanges $fixtureRoot $baseline; $route = Get-WorkloadRoute $changes.paths
    Assert-Route ($route.groups -contains 'core' -and $route.unknown -contains 'unclassified/new.cs') 'unknown untracked input keeps core and blocks unclassified delivery'
    Write-Fixture 'review-materials/aim-dedup-repair-20261014/unexpected.ps1' "exit 0`n"
    $changes=Get-WorkloadChanges $fixtureRoot $baseline;$route=Get-WorkloadRoute $changes.paths
    Assert-Route ($route.unknown -contains 'review-materials/aim-dedup-repair-20261014/unexpected.ps1') 'published evidence boundary never exempts an unregistered executable'
    Assert-Route ($identity.fingerprint -cne (Get-WorkloadIdentity $fixtureRoot).fingerprint) 'untracked bytes belong to build identity'
    Assert-Route ($null -ne (Get-WorkloadChanges $fixtureRoot 'missing-baseline').reason) 'missing baseline is an explicit unresolved risk'
    # Exercise the actual executable plan, not script text or a duplicate dispatcher.
    $catalog = @('FishingChecks|fishing-host','ProcessingChecks|processing-host','HotkeyCoreChecks|hotkeys','OnboardingChecks|about-host','CombatChecks|combat-host','LlmConnections|llm-host')
    foreach($path in @('src/JueMingR.Features/Combat/CombatSettings.cs','src/JueMingR.TerrariaHost/Combat/CombatUse.cs','src/JueMingR.TerrariaHost/F5/CombatIntervalDrag.cs','tests/NativeWorldTextProbe/CombatNetworkFixture.cs')) {
        $local = Get-WorkloadRoute @($path)
        Assert-Route ((@($local.groups) -join ',') -ceq 'combat-host,core') ('combat leaf classification: '+$path)
    }
    $combatPlan=@(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog @('core','combat-host'))
    $workerPlan=@(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog @('legacy-worker'))
    Assert-Route ($combatPlan.name -notcontains 'native-NpcWorkerIntegration' -and $combatPlan.name -notcontains 'native-NpcSessionCapacity') 'ordinary prediction does not hide exact worker suites'
    $capacityPlan=@($workerPlan | Where-Object {$_.name -ceq 'native-NpcSessionCapacity'})
    Assert-Route ($capacityPlan.Count -eq 1 -and $capacityPlan[0].arguments[-1] -ceq 'NpcSessionCapacity') 'independent capacity consumer is present once with its actual probe scope'
    $scopeValidation=@((Get-Command (Join-Path $repositoryRoot 'scripts/test-world-object-text.ps1')).Parameters['Scope'].Attributes | Where-Object {$_ -is [System.Management.Automation.ValidateSetAttribute]})
    foreach($scope in @('NpcSessionCapacity','NpcFailureRecovery','NpcGuardianQuery','NpcModeledImpact','NpcSync','NpcLocalFailure','NpcDisplayIsolation','NpcCloseoutTerrain')) {Assert-Route ($scopeValidation.Count -eq 1 -and $scopeValidation[0].ValidValues -contains $scope) ('native entry accepts '+$scope)}
    foreach($scope in @('NpcSync','NpcLocalFailure','NpcDisplayIsolation','NpcCloseoutTerrain')){Assert-Route (@($combatPlan | Where-Object {$_.name -ceq ('native-'+$scope) -and $_.arguments[-1] -ceq $scope}).Count -eq 1) ('explicit closeout responsibility in formal combat route '+$scope)}
    Assert-Route (@($workerPlan | Where-Object {$_.name -ceq 'native-NpcGuardianQuery' -and $_.arguments[-1] -ceq 'NpcGuardianQuery'}).Count -eq 1) 'guardian continuous query regression belongs to explicit exact comparison coverage'
    Assert-Route (@($workerPlan | Where-Object {$_.name -ceq 'native-NpcModeledImpact' -and $_.arguments[-1] -ceq 'NpcModeledImpact'}).Count -eq 1) 'modeled and unmodeled hit boundaries belong to ordinary combat delivery'
    Assert-Route (@($combatPlan | Where-Object {$_.name -ceq 'native-NpcRollingCpu' -and $_.arguments[-1] -ceq 'NpcRollingCpu'}).Count -eq 1) 'default rolling source must have its own ordinary combat regression'
    Assert-Route ($scopeValidation[0].ValidValues -contains 'NpcRollingCpu') 'native entry accepts the default rolling regression'
    foreach($scope in @('NpcPhasedFlight','NpcAmbientFlight','NpcRelatedMotion','NpcTerrainFlight','NpcUmbrella','NpcPlantera','NpcBigMimic','NpcAquaticActions','NpcInvasionFlight','NpcInvasionGround','NpcEyeBoss','NpcSnowman','NpcSantaTank','NpcKingSlime','NpcSkeletonBoss','NpcInvasionFlightCpu','NpcInvasionFlightLoss','NpcBetsy','NpcTownCritter','NpcInvasionLightning','NpcDiveFlight','NpcAttachedWeapon','NpcDarkMage','NpcBloodNautilus','NpcGolem','NpcQueenBee','NpcBrainSwarm','NpcWallBoss','NpcTreeBoss','NpcCelestialTower','NpcPumpking','NpcIceQueen', 'NpcCultistBoss', 'NpcCultistRitual', 'NpcMoonLord', 'NpcMoonLeech', 'NpcQueenSlime', 'NpcWindyBalloon', 'NpcBird', 'NpcMartianTurret', 'NpcSegmentedWorm', 'NpcSolitaryWorm', 'NpcSolarWorm', 'NpcEmpress', 'NpcDeerclops', 'NpcFishron')) {
        Assert-Route (@($combatPlan | Where-Object {$_.name -ceq ('native-'+$scope) -and $_.arguments[-1] -ceq $scope}).Count -eq 1 -and $scopeValidation[0].ValidValues -contains $scope) ('new motion families retain their real continuous source consumers '+$scope)
    }
    Assert-Route (@($combatPlan | Where-Object {$_.name -ceq 'native-NpcRollingSelectionNegative' -and $_.arguments[-1] -ceq 'NpcRollingSelectionNegative'}).Count -eq 1 -and $scopeValidation[0].ValidValues -contains 'NpcRollingSelectionNegative') 'real selection-negative regression belongs to ordinary delivery'
    foreach($scope in @('NpcSharedGeometry','NpcTargetMarker','NpcFoundationRules','NpcFoundationContinuous','NpcPlayerPolicy')) {
        Assert-Route (@($combatPlan | Where-Object {$_.name -ceq ('native-'+$scope) -and $_.arguments[-1] -ceq $scope}).Count -eq 1 -and $scopeValidation[0].ValidValues -contains $scope) ('shared observation consumer in ordinary delivery '+$scope)
    }
    foreach($expected in @('CombatChecks','native-CombatCpu','native-CombatFacingCpu','native-CombatHitsCpu','native-CombatReportCpu','native-CombatUiCpu','native-ShortFeedbackCpu')) {Assert-Route (@($combatPlan.name) -contains $expected) ('combat consumer '+$expected)}
    $plan = @(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog @('core','pages-host','hotkeys'))
    $names = @($plan | ForEach-Object {$_.name})
    foreach ($expected in @('native-PageCompositionCpu','fixture-focus-input','fixture-hotkeys-popup','HotkeyCoreChecks')) { Assert-Route ($names -contains $expected) ('page actual consumer ' + $expected) }
    foreach ($excluded in @('native-FishingCpu','native-ToolsCpu','native-ProcessingCpu','FishingChecks')) { Assert-Route ($names -notcontains $excluded) ('page excludes unrelated execution ' + $excluded) }
    $all = @(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog (Get-WorkloadRoute @('@full')).groups)
    foreach($consumer in @($stabilityProviders.Values | ForEach-Object {$_} | Sort-Object -Unique)){
        Assert-Route ($all.name -ccontains $consumer) ('Full retains actual provider consumer '+$consumer)
    }
    $llmRoute = Get-WorkloadRoute @('src/JueMingR.Infrastructure/Llm/provider_presets.json','src/JueMingR.Platform/Llm/LlmConfiguration.cs')
    $llmPlan = @(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog $llmRoute.groups)
    Assert-Route ($llmRoute.unknown.Count -eq 0 -and $llmRoute.groups -contains 'llm-host') 'provider data and model contracts select the actual model owner'
    foreach ($name in @('LlmConnections','native-CompanionOrdinaryColdCpu','native-CompanionFishingLineCpu')) {
        Assert-Route ($llmPlan.name -contains $name -and $all.name -contains $name) ('model consumer stays in Related and Full: '+$name)
    }
    Assert-Route ($llmPlan.name -notcontains 'native-CompanionChatUiCpu' -and $all.name -notcontains 'native-CompanionChatUiCpu') `
        'historical chat UI scope is not selected by ordinary LLM changes or Full CPU plan'
    Assert-Route ((Get-WorkloadExpectedNativeLeaf 'native-CompanionChatUiCpu') -ceq 'companions-chat-ui') `
        'explicit historical chat UI scope remains registered and locatable'
    $historicalChatDispatch=Read-WorkloadNativeDispatch
    Assert-Route ($historicalChatDispatch.selectors.Contains('JUEMINGR_COMPANION_AI_UI_CANDIDATE') -and
        $historicalChatDispatch.overrides.Contains('JUEMINGR_COMPANION_AI_UI_CANDIDATE')) `
        'the historical chat UI override is available to specialists and registered for formal runner cleanup'
    Assert-Route ((@(Get-WorkloadPathChecks 'src/JueMingR.TerrariaHost/F5/ChatDraftLayout.cs') -join '|') -ceq 'native-CompanionConfigVisual|native-CompanionFishingLineCpu') `
        'current ChatDraftLayout consumers exclude the historical CPU comparison'
    Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeCompanionChatUiChecks.cs') -join '|') -ceq 'native-CompanionConfigVisual|native-CompanionFishingLineCpu') `
        'chat UI shared fixture retains current visual and task consumers only'
    foreach ($fixture in @('Tasks','ResourceTask','CraftWire','ServiceTask','ShimmerTask','DukeTask','ChatUi')) {
        Assert-Route (@(Get-WorkloadPathChecks "tests/NativeWorldTextProbe/NativeCompanion${fixture}Checks.cs") -contains 'native-CompanionFishingLineCpu') `
            ('companion task fixture reaches the shared native task consumer: '+$fixture)
    }
    $environmentRoute = Get-WorkloadRoute @('src/JueMingR.TerrariaHost/Companions/HostCompanions.Environment.cs','tests/NativeWorldTextProbe/NativeCompanionEnvironmentChecks.cs')
    $environmentPlan = @(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog $environmentRoute.groups)
    Assert-Route ($environmentRoute.unknown.Count -eq 0 -and $environmentPlan.name -contains 'native-CompanionEnvironmentCpu' -and
        (Get-WorkloadExpectedNativeLeaf 'native-CompanionEnvironmentCpu') -ceq 'companions-environment') 'environment changes invoke the actual companion ecology and protocol leaf'
    Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeInformationLocalizationChecks.cs') -join '|') -ceq 'native-InformationCpu') `
        'localization fixture changes require the existing full information consumer'
    Assert-Route ((@(Get-WorkloadPathChecks 'tests/NativeWorldTextProbe/NativeInformationBiomeChecks.cs') -join '|') -ceq 'native-InformationCpu') `
        'information biome fixture changes require the existing full information consumer'
    $packageRoute = Get-WorkloadRoute @('scripts/verify-existing-package.ps1')
    $packagePlan = @(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' $catalog $packageRoute.groups)
    Assert-Route ($packagePlan.Count -eq 1 -and $packagePlan[0].name -ceq 'workload-PackageVerification' -and $packagePlan[0].project -ceq '' -and $packagePlan[0].arguments[-1] -ceq (Join-Path $repositoryRoot 'tests/Phase0S/Invoke-PackageVerificationChecks.ps1')) 'standalone package tool has exactly its actual PowerShell check'
    Assert-Route ($all.name -contains 'workload-PackageVerification') 'Full retains package verifier coverage'
    $mixed = Get-WorkloadRoute @('scripts/verify-existing-package.ps1','src/JueMingR.TerrariaHost/Input/HostInputState.cs')
    Assert-Route ($mixed.groups -contains 'package-tools' -and $mixed.groups -contains 'combat-host' -and $mixed.groups -contains 'shared-host' -and $mixed.groups -contains 'fishing-host') 'package plus shared provider retains all propagation'
    Assert-Route ((Get-WorkloadRoute @('scripts/phase0s/UnknownHelper.ps1')).groups -contains 'shared-host') 'new helper cannot inherit an unproven leaf exemption'
    Assert-Route (@($all.name | Sort-Object -Unique).Count -eq $all.Count) 'shared/domain overlaps dispatch each check only once'
    foreach ($expected in @('native-FishingCpu','native-BackgroundCpu','native-F5AutomationCpu','native-ToolsCpu','native-ToolsCadence','native-ToolsWorkload','native-ToolsExecutionCpu','native-RecoveryCpu','native-ProcessingCpu','native-AboutCpu','native-CoinDepositCpu')) {
        Assert-Route ($all.name -contains $expected) ('full entry retains ' + $expected)
    }
    foreach($entry in @(
        @('tests/NativeWorldTextProbe/NativeDeathInputChecks.cs','native-DeathCpu'),
        @('tests/NativeWorldTextProbe/NativeFootprintChecks.cs','native-FootprintsCpu'),
        @('tests/NativeWorldTextProbe/NativeMapMarkerChecks.cs','native-ExplorationCpu'),
        @('tests/NativeWorldTextProbe/NativeSocialEquipmentChecks.cs','native-SocialEquipmentCpu'),
        @('tests/NativeWorldTextProbe/NativeSocialConsumers.cs','native-SocialEquipmentCpu'),
        @('tests/NativeWorldTextProbe/NativeCombatExperimentChecks.cs','native-CombatExperimentsCpu'))){
        $route=Get-WorkloadRoute @($entry[0])
        $leafPlan=@(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' @() $route.groups)
        Assert-Route ($route.unknown.Count -eq 0 -and $leafPlan.Count -eq 1 -and $leafPlan[0].name -ceq $entry[1]) ('task leaf retains its actual consumer '+$entry[0])
    }
    foreach($fixture in @('NativeQuickItemChecks','NativeHiddenEntryChecks','NativeCombatWorkerAssetChecks','NativeCombatLiveContextChecks')){
        $file='tests/NativeWorldTextProbe/'+$fixture+'.cs'
        $before=[pscustomobject]@{inputs=@($file+':A')};$after=[pscustomobject]@{inputs=@($file+':B')}
        Assert-Route ((Get-WorkloadCheckFingerprint $before 'native-SocialEquipmentCpu') -cne (Get-WorkloadCheckFingerprint $after 'native-SocialEquipmentCpu')) ('equipment fixture binds '+$fixture)
    }
    $hiddenKeys=Get-WorkloadRoute @('tests/NativeWorldTextProbe/NativeCombatExperimentHotkeyChecks.cs')
    $hiddenKeyPlan=@(Get-WorkloadPlan $repositoryRoot (Join-Path $fixtureRoot 'checks') 'architecture.exe' @() $hiddenKeys.groups)
    Assert-Route ($hiddenKeys.unknown.Count -eq 0 -and $hiddenKeyPlan.Count -eq 2 -and $hiddenKeyPlan.name -contains 'native-CombatExperimentsCpu' -and $hiddenKeyPlan.name -contains 'native-SocialEquipmentCpu') 'hidden action registration drives both native leaves'
    Assert-Route ($all.name -contains 'native-SocialEquipmentCpu' -and (Get-WorkloadExpectedNativeLeaf 'native-SocialEquipmentCpu') -ceq 'social-equipment') 'social equipment has exact CPU scope'
    Assert-Route ($all.name -contains 'native-CombatExperimentsCpu' -and (Get-WorkloadExpectedNativeLeaf 'native-CombatExperimentsCpu') -ceq 'combat-experiments' -and (Get-WorkloadAssertionHost 'native-CombatExperimentsCpu') -ceq 'NativeWorldTextProbe.exe') 'hidden combat native leaf retains Full dispatch, exact completion and assertion protocol'
    Assert-Route ((Get-WorkloadAssertionHost 'native-ExplorationCpu') -ceq 'NativeWorldTextProbe.exe') 'map native assertions use the declared existing business failure protocol'
    foreach($path in @('tests/NativeWorldTextProbe/NativeMapVisualChecks.cs','tests/NativeWorldTextProbe/NativeMapSecondaryNavigationChecks.cs')){
        $directRoute=Get-WorkloadRoute @($path)
        Assert-Route ($directRoute.unknown.Count -eq 0 -and $directRoute.groups -contains 'map-host' -and @($directRoute.groups|Where-Object {$_ -like 'check:*MapVisual*'}).Count -eq 0) 'direct map graphics retain map inputs without inventing CPU or Full GPU execution'
    }
    Assert-Route ($all.name -notcontains 'native-MapVisual') 'Full CPU catalogue does not automatically launch the explicit map graphics specialist'
    Write-Output 'PASS: actual Git diff routes, local exclusions, shared consumers, mixed/index/worktree/rename/deletion/cumulative/untracked/missing baseline and executable plan.'
} finally {
    $resolved = [IO.Path]::GetFullPath($fixtureRoot); $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $resolved.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or -not [IO.Path]::GetFileName($resolved).StartsWith('JueMingR-routing-', [StringComparison]::Ordinal)) { throw 'Unsafe route fixture cleanup.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
