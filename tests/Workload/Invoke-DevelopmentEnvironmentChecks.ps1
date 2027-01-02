[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $root 'scripts/workload/Workload.Support.ps1')

function Assert-DevelopmentCheck([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw ('Development environment: ' + $Message) }
}

# Exercise actual child inheritance and restoration without running an SDK
# against the account. A nonzero native exit belongs to the caller.
$original = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
try {
    foreach ($prior in @($null, 'true', 'false')) {
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $prior
        $lines = @(Invoke-JmrDevelopmentCommand -Action {
            Invoke-JmrDevelopmentCommand -Action {
                & $env:ComSpec /d /c 'echo %DOTNET_ADD_GLOBAL_TOOLS_TO_PATH%&exit /b 19'
            }
            Assert-DevelopmentCheck ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'false') 'nested restoration'
        })
        Assert-DevelopmentCheck ($LASTEXITCODE -eq 19 -and $lines.Count -eq 1 -and $lines[0] -ceq 'false') 'child output or exit changed'
        Assert-DevelopmentCheck ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq $prior) 'process setting leaked'
        $rows = @(Get-WorkloadCompilationEnvironmentRows $root @())
        Assert-DevelopmentCheck ($rows -contains ('environment:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH:' + (Get-WorkloadHash @('false')))) 'compiler identity used the unguarded parent'
    }

    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'true'
    # Replace only the first SDK receiver. Both real entry points must reach
    # it guarded, with their actual argv, then propagate its injected failure.
    & {
        function Get-Command {
            [CmdletBinding()]param([string] $Name)
            if ($Name -eq 'dotnet.exe') { return [pscustomobject]@{Source='dotnet.exe'} }
            return Microsoft.PowerShell.Core\Get-Command $Name -ErrorAction Stop
        }
        function dotnet.exe {
            Assert-DevelopmentCheck ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'false') 'unguarded entry'
            if ($args[0] -eq 'msbuild') {
                Assert-DevelopmentCheck ($args -contains '-p:Platform=x86' -and $args -contains '-p:JueMingRBuildRoot=path with spaces') 'MSBuild arguments changed'
            }
            throw ('intercepted ' + $args[0])
        }
        . (Join-Path $root 'scripts/phase0s/ManualTestBuild.Support.ps1')
        foreach ($first in @('--version','msbuild')) {
            $failure = ''
            try {
                if ($first -eq '--version') { & (Join-Path $root 'scripts/build.ps1') }
                else { Get-ManualTestProjectInputs $root 'test' 'path with spaces' @('isolated.csproj') @() }
            } catch { $failure = $_.Exception.Message }
            Assert-DevelopmentCheck ($failure -ceq ('intercepted ' + $first)) ('first call failed: ' + $first)
            Assert-DevelopmentCheck ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'true') 'exception leaked the process setting'
        }
    }

    # Only replace the read boundary. Never write the real registry to test
    # detection, even when modeling a concurrent edit during a failed command.
    & {
        function Get-JmrUserPathSnapshot { return $snapshots.Dequeue() }
        foreach ($after in @(
            @{Kind='ExpandString';Raw='%Private%\tool'},
            @{Kind='String';Raw='%Private%\Tool'},
            @{Kind='Missing';Raw=$null}
        )) {
            $snapshots = New-Object Collections.Queue
            $snapshots.Enqueue(@{Kind='ExpandString';Raw='%Private%\Tool'})
            $snapshots.Enqueue($after)
            $failure = ''
            try {
                Invoke-JmrDevelopmentCommand -Action { if ($after.Kind -eq 'String') { throw 'failed action' } }
            } catch { $failure = $_.Exception.Message }
            Assert-DevelopmentCheck ($failure -like '*user PATH changed*' -and $failure -notlike '*Private*') 'drift missed or raw PATH disclosed'
            Assert-DevelopmentCheck ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'true') 'drift leaked the process setting'
        }
    }
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $original
}

# Both admission owners normally return false to request a rebuild. Simulate
# the registry observation, leaving the actual guard and admission catches in
# place. The mock receiver records whether a second launch would be reached.
& {
    function Get-WorkloadIdentity { return @{} }
    function Get-JmrUserPathSnapshot {
        if ($scenario -eq 'unreadable') { Stop-JmrDevelopmentEnvironment 'unreadable' }
        return @{Kind='String'; Raw=[string]$calls.launches}
    }
    function Get-WorkloadEvidenceInput {
        if ($scenario -eq 'ordinary') { throw 'missing compile input' }
        Invoke-JmrDevelopmentCommand -Action { $calls.launches++ }
    }
    $record = [pscustomobject]@{schemaVersion=4;configuration='Release';sdk='10.0.203';clean=$true}
    foreach ($entry in 'Test-WorkloadDelivery','Test-AimStageDevelopmentBuild') {
        foreach ($scenario in 'ordinary','unreadable','drift') {
            $calls = @{launches=0}
            $failure = $null
            try {
                if (-not (& $entry $root $record '')) { $calls.launches++ }
            } catch { $failure = $_.Exception }
            if ($scenario -eq 'ordinary') {
                Assert-DevelopmentCheck ($null -eq $failure -and $calls.launches -eq 1) 'ordinary cache miss no longer permits rebuild'
            } else {
                Assert-DevelopmentCheck ($null -ne $failure -and $failure.Data['WorkloadFailureKind'] -ceq 'DevelopmentEnvironment' -and
                    $calls.launches -eq [int]($scenario -eq 'drift')) ('guard failure retried by ' + $entry)
            }
        }
    }
}

# Execute only the real fatal recovery handler. No compiler, checkpoint or
# filesystem write may run after the guard failed.
& {
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'scripts/test-workload-regressions.ps1'), [ref]$null, [ref]$null)
    $handler = @($ast.FindAll({param($node) $node -is [Management.Automation.Language.CatchClauseAst] -and $node.Extent.Text.Contains('$aggregateWritten')}, $true))
    Assert-DevelopmentCheck ($handler.Count -eq 1) 'runner recovery is ambiguous'
    $recover = [scriptblock]::Create('try { if ($primary) { Stop-JmrDevelopmentEnvironment "first" }; throw "ordinary" } ' + $handler[0].Extent.Text)
    function Assert-StableInputs { $calls.checks++; Stop-JmrDevelopmentEnvironment 'second' }
    function Write-WorkloadJson { $calls.writes++ }
    $aggregateWritten=$false; $attempt=$null; $results=[Collections.Generic.List[object]]::new()
    $identity=@{commit='test';fingerprint='test'}; $inputIdentity=$identity; $required=@(); $Mode='Related'
    $applicability=$null; $currentCheck='test'; $recordPath='unused'
    foreach ($primary in $true,$false) {
        $calls=@{checks=0;writes=0}; $record=@{workload=$null}; $failure=$null
        try { & $recover } catch { $failure=$_.Exception }
        $expected=if($primary){'first'}else{'second'}
        Assert-DevelopmentCheck ($calls.checks -eq [int](!$primary) -and $calls.writes -eq 1 -and $record.workload.status -ceq 'FAILED' -and
            $record.workload.reason -ceq $expected -and $failure.Data['WorkloadFailureKind'] -ceq 'DevelopmentEnvironment') 'runner rechecked unsafe inputs or swallowed a guard failure'
    }
}

# A helper change affects compiler preparation and historical launch evidence.
$helper = 'scripts/workload/DevelopmentEnvironment.ps1'
$bound = [pscustomobject]@{inputs=@($helper + ':' + (Get-FileHash (Join-Path $root $helper)).Hash)}
$missing = [pscustomobject]@{inputs=@()}
Assert-DevelopmentCheck ((Get-WorkloadCompileFingerprint $bound) -cne (Get-WorkloadCompileFingerprint $missing)) 'compiler omitted the guard'
Assert-DevelopmentCheck (Test-WorkloadBehaviorRecipes $root $bound $bound 'native-FishingCpu') 'identical guard rejected'
Assert-DevelopmentCheck (-not (Test-WorkloadBehaviorRecipes $root $missing $bound 'native-FishingCpu')) 'missing historical guard accepted'
foreach ($tool in 'scripts/Get-JmrDevelopmentInventory.ps1','scripts/Invoke-JmrExperiment.ps1',$helper) {
    $route = Get-WorkloadRoute @($tool)
    $expected = if ($tool -ceq $helper) { 'core,package-tools,workload-tools' } else { 'core,package-tools' }
    Assert-DevelopmentCheck (!$route.unknown.Count -and ($route.groups -join ',') -ceq $expected) ('bad tool route: ' + $tool)
    $before = [pscustomobject]@{inputs=@($tool + ':A')}
    $after = [pscustomobject]@{inputs=@($tool + ':B')}
    Assert-DevelopmentCheck ((Get-WorkloadCheckFingerprint $before 'workload-PackageVerification') -cne
        (Get-WorkloadCheckFingerprint $after 'workload-PackageVerification')) ('missing package consumer: ' + $tool)
}
Assert-DevelopmentCheck ((Get-WorkloadRoute @('scripts/Invoke-JmrExperiment-unknown.ps1')).unknown.Count -eq 1) 'unknown scripts were admitted'

# Check direct PowerShell launches and the resolved executable forms used by
# build and diagnostics. The tiny recipe also executes two extracted commands.
$paths = @(git -C $root ls-files --cached --others --exclude-standard -- 'scripts/*.ps1' 'tests/*.ps1')
if ($LASTEXITCODE -ne 0 -or !$paths.Count) { throw 'Cannot enumerate PowerShell entries.' }
$checked = 0
$extracted = 0
foreach ($relative in $paths) {
    $path = Join-Path $root $relative
    if (-not [IO.File]::Exists($path)) { continue }
    $text = [IO.File]::ReadAllText($path)
    if ($text -notmatch 'dotnet') { continue }
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseInput($text, [ref]$null, [ref]$errors)
    if ($errors.Count) { throw ('Unparseable PowerShell entry: ' + $relative) }
    foreach ($command in $ast.FindAll({param($node) $node -is [Management.Automation.Language.CommandAst]}, $true)) {
        $target = $command.CommandElements[0].Extent.Text
        if ($command.GetCommandName() -eq 'Invoke-JmrDevelopmentCommand' -and $command.Extent.Text.Contains('$compileCall.Extent.Text')) { $extracted++ }
        if ($command.GetCommandName() -notmatch '(^|[\\/])dotnet(\.exe)?$' -and $target -notin @('$dotnetCommand.Source','$dotnet')) { continue }
        $owner = $command.Parent
        while ($null -ne $owner -and $owner -isnot [Management.Automation.Language.CommandAst]) { $owner = $owner.Parent }
        Assert-DevelopmentCheck ($null -ne $owner -and $owner.GetCommandName() -eq 'Invoke-JmrDevelopmentCommand') ('unprotected launch in ' + $relative)
        $checked++
    }
}
Assert-DevelopmentCheck ($checked -gt 0 -and $extracted -eq 2) 'SDK launches or extracted recipes missing'
Write-Output ('PASS: development environment, entry interception and ' + $checked + ' guarded PowerShell SDK calls.')
