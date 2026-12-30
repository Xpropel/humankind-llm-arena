#requires -Version 7.5
[CmdletBinding()]
param(
    [ValidateSet('Orchestrator','TransferAudit','Bridge')][string]$Component='Orchestrator',
    [string]$GameDirectory
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'Use the Windows protected entry point.' }
# The same child-only preflight used by the project launcher. No SDK before this check.
& (Join-Path $PSScriptRoot 'Probe-Child.ps1') -Second
$root = Split-Path -Parent $PSScriptRoot
$projects = @{
    Orchestrator='src\HumankindArena.Orchestrator\HumankindArena.Orchestrator.csproj'
    TransferAudit='tools\TransferAudit\TransferAudit.csproj'
    Bridge='src\HumankindLLMBridge\HumankindLLMBridge.csproj'
}
$exe = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'dotnet\dotnet.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'The standard .NET SDK installation was not found.' }
$build = @('build', (Join-Path $root $projects[$Component]), '-c', 'Release', '--disable-build-servers', '-m:1', '-p:UseSharedCompilation=false')
if ($Component -eq 'Bridge') {
    if (!$GameDirectory -or ![IO.Path]::IsPathFullyQualified($GameDirectory) -or $GameDirectory -match '[;,"%\r\n]') {
        throw 'Supply one absolute path to the private game installation.'
    }
    $game = [IO.Path]::GetFullPath($GameDirectory).TrimEnd('\')
    foreach ($required in 'Humankind_Data\Managed\Assembly-CSharp.dll','BepInEx\core\BepInEx.dll','BepInEx\core\0Harmony.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $game $required) -PathType Leaf)) { throw "Missing local reference $required" }
    }
    $stage = Join-Path $root 'artifacts\bridge'
    foreach ($dir in (Join-Path $root 'artifacts'), $stage) {
        if ((Test-Path -LiteralPath $dir) -and ((Get-Item -Force -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Linked staging directory refused.'
        }
    }
    if ($stage.StartsWith($game+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Keep the checkout outside the game directory.' }
    $build += @("-p:HumankindGameDir=$game", "-p:BepInExPluginsDir=$stage")
} elseif ($GameDirectory) {
    throw 'GameDirectory is for the bridge target only.'
}
& $exe @build
if ($LASTEXITCODE -ne 0) { throw "Build exited with code $LASTEXITCODE." }
