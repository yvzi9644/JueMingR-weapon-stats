[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Mandatory=$true)][string] $Package,
    [Parameter(Mandatory=$true)][switch] $TaskComplete,
    [string] $ReferencesRoot,
    [string] $ArchiveDirectoryName = '归档文件'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 2.0

# Archiving a package the owner still needs is not recoverable by a plain undo,
# so require an explicit statement that the task has fully ended.
if (-not $TaskComplete) {
    throw 'Refusing to archive: pass -TaskComplete only after the task is fully implemented, delivered and accepted.'
}

# Repository root comes from this script's own location; never hardcode a personal path.
$repositoryRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $ReferencesRoot) { $ReferencesRoot=Join-Path $repositoryRoot 'references' }
$referencesRoot=[IO.Path]::GetFullPath($ReferencesRoot)
if (-not (Test-Path -LiteralPath $referencesRoot -PathType Container)) {
    throw "references root not found: $referencesRoot"
}
$archiveRoot=[IO.Path]::GetFullPath((Join-Path $referencesRoot $ArchiveDirectoryName))
if (-not (Test-Path -LiteralPath $archiveRoot -PathType Container)) {
    throw "archive directory not found: $archiveRoot"
}

# Accept a bare package name or a path; both must resolve inside references/.
$candidate = if (Test-Path -LiteralPath $Package) { $Package } else { Join-Path $referencesRoot $Package }
$source=[IO.Path]::GetFullPath($candidate)
if (-not (Test-Path -LiteralPath $source -PathType Container)) {
    throw "package directory not found: $source"
}

# Only direct children of references/ are packages. This also rejects references/ itself,
# the archive directory, and anything already archived.
$parent=[IO.Path]::GetFullPath((Split-Path -Parent $source))
if ($parent -ne $referencesRoot) {
    throw "package must be a direct child of $referencesRoot : $source"
}
if ($source -eq $archiveRoot) {
    throw 'Refusing to archive the archive directory itself.'
}

# A reparse point would move the link target instead of the package directory.
$item=Get-Item -LiteralPath $source -Force
if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw "Refusing to archive a reparse point: $source"
}

$target=Join-Path $archiveRoot (Split-Path -Leaf $source)
# Rule: keep original content and never overwrite a same-named directory.
if (Test-Path -LiteralPath $target) {
    throw "Archive target already exists; refusing to overwrite: $target"
}

Write-Output "plan: $source -> $target"
if ($PSCmdlet.ShouldProcess($source, "move into $target")) {
    Move-Item -LiteralPath $source -Destination $target
    Write-Output "archived: $target"
    Write-Output 'next: repoint the active handoff or delivery entry to the archived path.'
    Write-Output 'note: references/ is git-ignored, so this move needs no commit.'
}
