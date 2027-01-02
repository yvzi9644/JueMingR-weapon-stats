# Admission and failed-check recovery can otherwise interpret a guard failure
# as a cache miss and immediately launch the SDK again.
function Stop-JmrDevelopmentEnvironment([string] $Message) {
    $failure = [InvalidOperationException]::new($Message)
    $failure.Data['WorkloadFailureKind'] = 'DevelopmentEnvironment'
    throw $failure
}

# Raw REG_EXPAND_SZ text must be compared without expanding the caller's
# environment. Keep its contents out of the output and diagnostics.
function Get-JmrUserPathSnapshot {
    $key = $null
    try {
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $false)
        if ($null -eq $key -or $key.GetValueNames() -notcontains 'Path') {
            return [pscustomobject]@{ Kind = 'Missing'; Raw = $null }
        }
        $kind = $key.GetValueKind('Path')
        $raw = $key.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        if ($kind -notin @('String', 'ExpandString') -or $raw -isnot [string]) {
            throw 'Unsupported user PATH value.'
        }
        return [pscustomobject]@{ Kind = $kind.ToString(); Raw = $raw }
    }
    catch { Stop-JmrDevelopmentEnvironment 'Cannot verify the persistent user PATH. No automatic repair attempted.' }
    finally { if ($null -ne $key) { $key.Dispose() } }
}

function Invoke-JmrDevelopmentCommand {
    param([Parameter(Mandatory=$true)][scriptblock] $Action)

    # The SDK can append tools under a temporary DOTNET_CLI_HOME on its very
    # first invocation, including --version. Override even an inherited true.
    # Each synchronous nested call restores its own process value. The action
    # owns native argument binding, redirection and exit-code handling.
    $jmrPathBefore = Get-JmrUserPathSnapshot
    $jmrPriorToolsSetting = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
    try {
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
        & $Action
    }
    finally {
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $jmrPriorToolsSetting
        # Another process may own the change. Never overwrite its edit, even
        # when the command failed or the new value looks like a tools path.
        $jmrPathAfter = Get-JmrUserPathSnapshot
        if ($jmrPathBefore.Kind -cne $jmrPathAfter.Kind -or
            -not [string]::Equals($jmrPathBefore.Raw, $jmrPathAfter.Raw, [StringComparison]::Ordinal)) {
            Stop-JmrDevelopmentEnvironment 'Persistent user PATH changed during the development command. Inspect it manually. No automatic repair attempted.'
        }
    }
}
