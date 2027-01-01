# These ordinary mixed scopes really construct ProbeGraphics. Keep resource
# admission in this separately bound owner, not in a pure plan projection.
function Get-WorkloadNativeContentScopes {
    return @('CompanionFontVisual','CompanionConfigVisual','CompanionExitVisual','CompanionResourceBarsVisual','CompanionCreationInputVisual','CompanionShowcaseVisual','CompanionVisual','BlueprintInput','NpcInvasionFlight','NpcInvasionFlightLoss','NpcBetsy','NpcDarkMage','NpcBloodNautilus','NpcTreeBoss','NpcReviewedParticle')
}
function Get-WorkloadNativeContentFiles {
    param([string]$Scope)
    if($Scope -cnotin @(Get-WorkloadNativeContentScopes)){return @()}
    $files=@('Fonts/Mouse_Text.xnb','Fonts/Item_Stack.xnb','Fonts/Combat_Text.xnb','Fonts/Combat_Crit.xnb','Images/Item_8.xnb','Images/Inventory_Back.xnb','Images/MagicPixel.xnb')
    if($Scope -ceq 'CompanionResourceBarsVisual'){
        foreach($name in @('HP_Fill','HP_Fill_Honey','MP_Fill','Panel_Left','HP_Panel_Middle','HP_Panel_Right','MP_Panel_Middle','MP_Panel_Right')){$files+='Images/UI/PlayerResourceSets/HorizontalBars/'+$name+'.xnb'}
        foreach($name in @('Heart_Left','Heart_Middle','Heart_Right','Heart_Right_Fancy','Heart_Fill','Heart_Fill_B','Heart_Single_Fancy','Star_A','Star_B','Star_C','Star_Single','Star_Fill')){$files+='Images/UI/PlayerResourceSets/FancyClassic/'+$name+'.xnb'}
        return $files
    }
    if($Scope -cin @('CompanionVisual','CompanionShowcaseVisual','CompanionCreationInputVisual','CompanionConfigVisual','CompanionExitVisual','CompanionFontVisual')){
        # Bind resources actually requested by the original player initializer,
        # six resource sets and the finite native creation/profile fixture.
        $files+=@('PixelShader.xnb','Images/Heart.xnb','Images/Heart2.xnb','Images/Mana.xnb')
        if($Scope -ceq 'CompanionExitVisual'){
            $files+=@('ScreenShader.xnb','Images/Misc/noise.xnb','Images/DSTNoise.xnb','Images/NoirNoise.xnb','Images/Item_188.xnb','Images/Item_3508.xnb','Images/Item_9.xnb')
            $files+=@(0..41 | ForEach-Object {'Images/Cloud_'+$_+'.xnb'})
        }
        $files+=@(0,3507,3509,3506 | ForEach-Object {'Images/Item_'+$_+'.xnb'})
        $files+='Images/Item_271.xnb'
        if($Scope -ceq 'CompanionConfigVisual'){
            $files+=@(2,39,1007,1553,3508,5358,5360 | ForEach-Object {'Images/Item_'+$_+'.xnb'})
            $files+='Images/Inventory_Back10.xnb','Images/Inventory_Back13.xnb','Images/UI/Cursor_0.xnb'
            $files+=@(310..315 | ForEach-Object {'Images/Extra_'+$_+'.xnb'})
            # Actual .8 catalog icons observed by the compact supply popup.
            $supplyIcons=@(5,28,29,109,110,126,188,189,227,288,289,290,291,292,293,294,295,296,297,298,299,300,301,302,303,304,305,357,499,500,1134,1291,1340,1353,1354,1355,1356,1357,1358,1359,1912,2209,2314,2322,2323,2324,2325,2326,2327,2328,2329,2344,2345,2346,2347,2348,2349,2354,2355,2356,2359,3001,3335,3544,4477,4478,4479,5043,5211,5289,5326,5337,5338,5339,5340,5341,5342,5496,5573)
            $files+=@($supplyIcons | ForEach-Object {'Images/Item_'+$_+'.xnb'})
        }
        if($Scope -ceq 'CompanionVisual'){$files+=@('Images/Item_90.xnb','Images/Item_1007.xnb','Images/Armor_Head_2.xnb')}
        if($Scope -cin @('CompanionVisual','CompanionShowcaseVisual')){
            $files+=@(10..13 | ForEach-Object {'Images/Acc_Face_'+$_+'.xnb'})
        }
        if($Scope -ceq 'CompanionShowcaseVisual'){$files+='Images/Item_193.xnb'}
        $files+=@('Images/Item_603.xnb','Images/Item_2420.xnb','Images/Projectile_111.xnb','Images/Projectile_380.xnb')
        $files+=@('Images/Extra_54.xnb','Fonts/Death_Text.xnb','Images/ColorBar.xnb','Images/ColorBlip.xnb','Images/ColorSlider.xnb','Images/UI/Slider_Highlight.xnb')
        if($Scope -ceq 'CompanionVisual'){$files+=@('Images/Armor_Head_3.xnb','Images/Armor/Armor_3.xnb','Images/Armor_Legs_3.xnb')}
        $files+=@(5660,91,239,237 | ForEach-Object {'Images/Item_'+$_+'.xnb'})
        foreach($name in @('CategoryPanel','CategoryPanelHighlight','CategoryPanelBorder','SmallPanel','SmallPanelBorder','PanelGrayscale','Copy','Paste','Randomize','Voice','ColorHair','ColorEye','ColorEyeBack','ColorSkin','ColorShirt','ColorUndershirt','ColorPants','ColorShoes','ColorCharacter','HairStyle_Hair','HairStyle_Arrow','ClothStyleMale','ClothStyleFemale','CharInfo')){$files+='Images/UI/CharCreation/'+$name+'.xnb'}
        foreach($name in @('PanelBorder','PanelBackground','Scrollbar','ScrollbarInner','PlayerBackground','TexturePackButtons','TexturePackButtonsOutline','VK_Shift','VK_Backspace')){$files+='Images/UI/'+$name+'.xnb'}
        $files+=@('Images/UI/PVP_1.xnb','Images/UI/PVP_2.xnb')
        # The same isolated graphics initialization opens the real human Journey
        # menu before the public-runtime AI death scenario. No full Journey UI
        # matrix or installed-game claim is acquired by this finite consumer.
        if($Scope -ceq 'CompanionVisual'){
            foreach($back in 2..25){$files+='Images/Inventory_Back'+$back+'.xnb'}
            foreach($coin in 0..3){$files+='Images/Coin_'+$coin+'.xnb'}
            foreach($name in @('Journey_Toggle','Journey_Toggle_MouseOver','Infinite_Powers','Infinite_Tabs_B','Infinite_Tabs_B_2','Research_Spark','Research_Slots','Research_FramedPistons','Research_GearA','Research_GearB','Research_GearC')){$files+='Images/UI/Creative/'+$name+'.xnb'}
            foreach($name in @('Master','Expert','Normal','Creative')){$files+='Images/UI/WorldCreation/IconDifficulty'+$name+'.xnb'}
        }
        foreach($hair in 1..228){$files+=@(('Images/Player_Hair_'+$hair+'.xnb'),('Images/Player_HairAlt_'+$hair+'.xnb'))}
        $variants=@{
            0=@(0..13)+@(15);1=@(4,6,8,11,12,13);2=@(4,6,8,11,12,13);3=@(4,6,8,11,12,13,14);
            4=@(3..13);5=@(4,6,8,11,12,13);6=@(4,6,8,11,12,13);7=@(4,6,8,11,12,13,14);
            8=@(4,6,8,11,12,13,14);9=@(4,6,8,11,12,13);10=@(0,2,3,5,7,9,10);11=@(3,5,7,9,10)
        }
        foreach($variant in $variants.Keys){foreach($piece in $variants[$variant]){$files+='Images/Player_'+$variant+'_'+$piece+'.xnb'}}
        foreach($name in @('Heart_Left','Heart_Middle','Heart_Right','Heart_Right_Fancy','Heart_Fill','Heart_Fill_B','Heart_Single_Fancy','Star_A','Star_B','Star_C','Star_Single','Star_Fill')){$files+='Images/UI/PlayerResourceSets/FancyClassic/'+$name+'.xnb'}
        foreach($name in @('HP_Fill','HP_Fill_Honey','MP_Fill','Panel_Left','HP_Panel_Middle','HP_Panel_Right','MP_Panel_Middle','MP_Panel_Right')){$files+='Images/UI/PlayerResourceSets/HorizontalBars/'+$name+'.xnb'}
    }
    if($Scope -ceq 'NpcReviewedParticle'){$files+=@('Images/Projectile_228.xnb','Images/NPC_48.xnb')}
    if($Scope -ceq 'BlueprintInput'){
        $files+='Images/Tiles_314.xnb'
        # Host70 selects the first seventy distinct consumable wall identities
        # from the fixed .8 native catalog. Bind the actual icon bytes loaded by
        # that real popup consumer; unrelated CPU or NPC scopes do not use them.
        $wallItems=@(26,30,93,130,132,135,138,140,142,144,146,330,392,417,418,419,420,421,479,587,592,595,605,606,608,610,615,616,617,618,622,623,624,663,720,721,722,745,746,747,750,752,764,768,769,770,825,884,927,1102,1126,1267,1268,1269,1270,1271,1272,1378,1379,1380,1381,1382,1383,1447,1448,1590,1592,1594,1723,1726)
        $files+=@($wallItems|ForEach-Object {'Images/Item_'+$_+'.xnb'})
    }
    if($Scope -cin @('NpcInvasionFlight','NpcInvasionFlightLoss','NpcBetsy','NpcDarkMage')){$files+=@('ScreenShader.xnb','Images/Misc/noise.xnb')}
    return $files
}
function Read-WorkloadNativeContent {
    param([string]$Root,[string]$RequiredScope='')
    $state=[ordered]@{directory='';gameHash='unavailable';files=@{};reason=''}
    try {
        $baselinePath=Join-Path $Root 'eng/TerrariaReferences.baseline.json'
        $receiptPath=Join-Path $Root 'external/TerrariaRefs/.juemingr-reference-set.json'
        $baseline=Read-WorkloadJson $baselinePath;$receipt=Read-WorkloadJson $receiptPath
        if($null -eq $baseline -or $null -eq $receipt -or !$receipt.sourceHashesUnchanged -or
            $receipt.profileId -cne $baseline.profileId){throw 'Matching original reference preparation receipt required for native Content.'}
        $game=@($baseline.files | Where-Object {$_.logicalName -ceq 'Terraria.exe'})
        $preparedGame=@($receipt.files | Where-Object {$_.logicalName -ceq 'Terraria.exe'})
        # Preparation may predate a baseline report/checkout-byte edit. The
        # actual source EXE, fixed reference and prepared EXE identity must all
        # match the current baseline; an old whole-JSON hash is not that proof.
        if($game.Count -ne 1 -or $preparedGame.Count -ne 1 -or $preparedGame[0].sha256 -cne $game[0].sha256 -or [string]::IsNullOrWhiteSpace($receipt.source.terrariaInstallDirectory)){throw 'Original Terraria source identity unavailable.'}
        $source=[IO.Path]::GetFullPath($receipt.source.terrariaInstallDirectory)
        $sourceGame=Join-Path $source 'Terraria.exe'
        if((Get-WorkloadFileHash $sourceGame).Hash -cne $game[0].sha256 -or
            (Get-WorkloadFileHash (Join-Path $Root 'external/TerrariaRefs/Terraria.exe')).Hash -cne $game[0].sha256){throw 'Native Content source game does not match the fixed original Terraria identity.'}
        $state.directory=[IO.Path]::GetFullPath((Join-Path $source 'Content'))
        $state.gameHash=$game[0].sha256
        foreach($relative in @(Get-WorkloadNativeContentScopes | ForEach-Object {Get-WorkloadNativeContentFiles $_} | Sort-Object -Unique)){
            $path=Join-Path $state.directory $relative
            $state.files[$relative]=if([IO.File]::Exists($path)){(Get-WorkloadFileHash $path).Hash}else{'missing'}
        }
    } catch {$state.reason=$_.Exception.Message}
    if($RequiredScope){
        if($RequiredScope -cnotin @(Get-WorkloadNativeContentScopes)){throw 'Unregistered native Content consumer.'}
        if($state.reason){throw $state.reason}
        foreach($relative in @(Get-WorkloadNativeContentFiles $RequiredScope)){
            if(!$state.files.ContainsKey($relative) -or $state.files[$relative] -ceq 'missing'){throw ('Required original native Content asset missing: '+$relative)}
        }
    }
    return $state
}
function Get-WorkloadNativeContentRows {
    param([string]$Root)
    # Absence does not block an unrelated CPU-only project. A selected actual
    # consumer must pass RequiredScope admission before its plan can launch.
    $state=Read-WorkloadNativeContent $Root
    $rows=@(('native-content/root:'+(Get-WorkloadHash @($state.directory))), ('native-content/game:'+$state.gameHash))
    if($state.reason){$rows+='native-content/unavailable:'+(Get-WorkloadHash @($state.reason))}
    foreach($relative in @($state.files.Keys | Sort-Object)){$rows+='native-content/file/'+$relative+':'+$state.files[$relative]}
    return $rows
}
function Test-WorkloadNativeContentRow {
    param([string]$Path,[string]$Name)
    if(!$Name.StartsWith('native-',[StringComparison]::Ordinal)){return $false}
    $scope=$Name.Substring(7)
    if($scope -cnotin @(Get-WorkloadNativeContentScopes)){return $false}
    if($Path.StartsWith('native-content/file/',[StringComparison]::Ordinal)){
        return $Path.Substring(20) -cin @(Get-WorkloadNativeContentFiles $scope)
    }
    # Root, source game, unavailable and unknown future resource metadata stay
    # bound to every actual Content consumer. Unknown executable helpers never
    # acquire an exemption through this data-row classification.
    return $true
}
function Get-WorkloadNativeContentArgument {
    param([string]$Root,[string]$Scope)
    if($Scope -cnotin @(Get-WorkloadNativeContentScopes)){return '--cpu'}
    return (Read-WorkloadNativeContent $Root $Scope).directory
}
