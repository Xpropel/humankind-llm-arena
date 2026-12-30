#requires -Version 7.5
# No SDK commands. The second PowerShell checks normal inheritance in a grandchild.
[CmdletBinding()]
param([switch]$Second)
$ErrorActionPreference='Stop'
if($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -cne '0' -or
   $env:DOTNET_GENERATE_ASPNET_CERTIFICATE -cne '0' -or
   $env:DOTNET_CLI_HOME -cne (Join-Path $PSScriptRoot '.cli') -or
   $env:ARENA_XS_API_KEY){throw 'Probe failed.'}
if(!$Second){
    & (Join-Path $PSHOME 'pwsh.exe') -NoLogo -NoProfile -NonInteractive -File $PSCommandPath -Second
    if($LASTEXITCODE -ne 0){throw 'Nested child failed.'}
}
