#requires -Version 7.5
<#
Private launcher for HUMANKIND LLM Arena. The only environment writes are to
ProcessStartInfo.Environment on a fresh, unstarted task process.
#>
[CmdletBinding(DefaultParameterSetName='Probe')]
param(
    [Parameter(Mandatory,ParameterSetName='Probe')][switch]$SelfTest,
    [Parameter(Mandatory,ParameterSetName='Task')][string]$ScriptPath,
    [Parameter(ParameterSetName='Task')][string[]]$ScriptArguments=@(),
    [Parameter(ParameterSetName='Task')][string]$WorkingDirectory,
    [Parameter(ParameterSetName='Task')][switch]$CheckOnly,
    [Parameter(ParameterSetName='Task')][switch]$ModelSession
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'This launcher is scoped to the Windows project.'}
$project=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot)).TrimEnd('\')
$pwsh=Join-Path $PSHOME 'pwsh.exe'
$comparison=[StringComparison]::OrdinalIgnoreCase
$cliHome=Join-Path $PSScriptRoot '.cli'
$settings=[ordered]@{
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    DOTNET_GENERATE_ASPNET_CERTIFICATE='0'
    DOTNET_CLI_HOME=$cliHome
    DOTNET_CLI_TELEMETRY_OPTOUT='1'
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'
    DOTNET_NOLOGO='1'
    DOTNET_CLI_USE_MSBUILD_SERVER='0'
    MSBUILDDISABLENODEREUSE='1'
}
function Test-ProjectItem([string]$Path,[bool]$Folder){
    $canonical=[IO.Path]::GetFullPath($Path,$PWD.ProviderPath)
    if(!$canonical.StartsWith($project+'\',$comparison) -and $canonical -ine $project){throw 'Outside project.'}
    $f=Get-Item -LiteralPath $canonical -Force
    if($f.PSIsContainer -ne $Folder -or $f.FullName -ine $canonical){throw 'Unexpected task path.'}
    for($it=$f;$null -ne $it;){
        if($it.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Refusing a linked path.'}
        if($it -is [IO.DirectoryInfo]){$it=$it.Parent}else{$it=$it.Directory}
    }
    $f.FullName
}
function Get-ProjectEnvironmentState {
    $user=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment',$false)
    $machine=[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment',$false)
    $state=[Collections.Generic.List[string]]::new()
    $lengths=[Collections.Generic.List[int]]::new()
    $foreign=0
    try{
        foreach($hkey in @($user,$machine)){
            if($null -eq $hkey){throw 'Cannot check the Windows environment.'}
            $names=@($hkey.GetValueNames()|Where-Object {$_ -match '^(?:path|DOTNET_.*)$'}|Sort-Object)
            if($names -notcontains 'Path'){throw 'Cannot check the Windows search path.'}
            foreach($name in $names){
                $raw=[string]$hkey.GetValue($name,'',[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                $state.Add($hkey.Name);$state.Add($name);$state.Add([string]$hkey.GetValueKind($name));$state.Add($raw)
                if($name -ieq 'Path'){
                    $lengths.Add($raw.Length)
                    foreach($part in $raw.Split(';')){
                        $segment=$part.Trim().Trim('"').TrimEnd('\').Replace('/','\')
                        if($segment.StartsWith($project+'\',$comparison) -and $segment -match '(?i)\\\.dotnet\\tools$'){$foreign++}
                    }
                }
            }
        }
    }finally{
        if($null -ne $user){$user.Dispose()}
        if($null -ne $machine){$machine.Dispose()}
    }
    foreach($name in (@('PATH')+@($settings.Keys))){
        $state.Add($name)
        $raw=[Environment]::GetEnvironmentVariable($name,[EnvironmentVariableTarget]::Process)
        $state.Add([string]($null -ne $raw));$state.Add([string]$raw)
    }
    $bytes=[Text.Encoding]::Unicode.GetBytes(($state -join [char]0))
    [pscustomobject]@{
        Signature=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
        UserPathLength=$lengths[0];SystemPathLength=$lengths[1];ProjectTools=$foreign
    }
}
function Test-ProjectSource([string]$FullName){
    if(![IO.Path]::GetExtension($FullName).Equals('.ps1',$comparison)){throw 'Expected a project PowerShell script.'}
    $source=[IO.File]::ReadAllText($FullName)
    $ts=$errors=$null
    [void][Management.Automation.Language.Parser]::ParseInput($source,[ref]$ts,[ref]$errors)
    if($errors.Count){throw 'Script syntax error.'}
    if($source -match '(?i)(?:\bsetx(?:\.exe)?\b|EnvironmentVariableTarget\]?\s*(?:::|\.)\s*(?:User|Machine)\b|SetEnvironmentVariable\s*\([^\r\n]*[\x27\x22](?:Machine|User)[\x27\x22]|HKCU:\\Environment\b|Session Manager\\Environment\b|-UseNewEnvironment\b)'){
        throw 'Unapproved environment operation in task.'
    }
    # Do not guess whether a child that rebuilds its own environment is safe.
    if($source -match '(?i)\bEnvironment(?:Variables)?\s*\.\s*Clear\s*\(|\b(?:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH|DOTNET_GENERATE_ASPNET_CERTIFICATE)\b'){
        throw 'Task manages its own SDK settings. Review an independent safe copy before execution.'
    }
    if($source -match '(?i)(?:Remove-Item|Clear-Item)\s+[\x27\x22]?env:(?:\*|DOTNET_)'){
        throw 'Task may discard inherited SDK protections.'
    }
    return (Get-FileHash -LiteralPath $FullName -Algorithm SHA256).Hash
}
function New-ProjectChild([string]$Folder){
    $psi=[Diagnostics.ProcessStartInfo]::new()
    $psi.UseShellExecute=$false
    $psi.FileName=$pwsh
    $psi.WorkingDirectory=$Folder
    $psi.CreateNoWindow=$true
    foreach($name in $settings.Keys){$psi.Environment[$name]=$settings[$name]}
    if(!$ModelSession){[void]$psi.Environment.Remove('ARENA_XS_API_KEY')}
    foreach($flag in '-NoLogo','-NoProfile','-NonInteractive'){$psi.ArgumentList.Add($flag)}
    return $psi
}
function Assert-ProjectChild([Diagnostics.ProcessStartInfo]$Info){
    foreach($key in $settings.Keys){
        if($Info.Environment[$key] -cne $settings[$key]){throw 'Required private child setting missing.'}
    }
    if($Info.FileName -ine $pwsh -or $Info.UseShellExecute -or
        $Info.Environment['PATH'] -cne [Environment]::GetEnvironmentVariable('PATH',[EnvironmentVariableTarget]::Process)){
        throw 'Unexpected executable or task path change.'
    }
    if(!$ModelSession -and $Info.Environment.ContainsKey('ARENA_XS_API_KEY')){throw 'Unnecessary model credential.'}
}
$null=Test-ProjectItem $PSScriptRoot $true
if(Test-Path -LiteralPath $cliHome){$null=Test-ProjectItem $cliHome $true}
$before=Get-ProjectEnvironmentState
if($before.ProjectTools -gt 0){throw 'Project .dotnet tools entries in persistent PATH. Stop and inspect without editing it.'}
if($SelfTest){
    $file=Test-ProjectItem (Join-Path $PSScriptRoot 'Probe-Child.ps1') $false
    $taskDir=$PSScriptRoot
}else{
    $file=Test-ProjectItem $ScriptPath $false
    $taskDir=if($WorkingDirectory){Test-ProjectItem $WorkingDirectory $true}else{[IO.Path]::GetDirectoryName($file)}
    $expected=Test-ProjectSource $file
}
$start=New-ProjectChild $taskDir
$start.ArgumentList.Add('-File')
$start.ArgumentList.Add($file)
foreach($arg in $ScriptArguments){$start.ArgumentList.Add($arg)}
Assert-ProjectChild $start
if($SelfTest){
    $rejectCount=0
    foreach($key in 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH','DOTNET_GENERATE_ASPNET_CERTIFICATE'){
        foreach($bad in @('1','true','')){
            $invalid=New-ProjectChild $taskDir
            if($bad){$invalid.Environment[$key]=$bad}else{[void]$invalid.Environment.Remove($key)}
            try{Assert-ProjectChild $invalid}catch{$rejectCount++}
        }
    }
    if($rejectCount -ne 6){throw 'Self-test did not block unsafe SDK flags.'}
}
if(!$SelfTest -and $CheckOnly){
    $next=Get-ProjectEnvironmentState
    if($next.Signature -cne $before.Signature){throw 'Environment changed during check.'}
    [pscustomobject]@{Entry=[IO.Path]::GetFileName($file);Checked=$true;Started=$false;PathUnchanged=$true}
    return
}
$task=[Diagnostics.Process]::new()
$task.StartInfo=$start
try{
    if(!$SelfTest -and (Get-FileHash -LiteralPath $file).Hash -cne $expected){throw 'Task changed after inspection.'}
    Assert-ProjectChild $task.StartInfo
    if(!$task.Start()){throw 'Child not started.'}
    $task.WaitForExit()
    $result=$task.ExitCode
}finally{
    $task.Dispose()
    $after=Get-ProjectEnvironmentState
    if($after.Signature -cne $before.Signature -or $after.ProjectTools -ne 0){
        throw 'Windows or parent environment changed. Stop for inspection. No automatic PATH rewrite.'
    }
}
if($result -ne 0){throw "Protected child exited with status $result."}
if($SelfTest){
    [pscustomobject]@{
        PowerShellProbe=$true;UnsafeChildrenRejected=$rejectCount;SdkInvoked=$false
        UserPathLength=$after.UserPathLength;SystemPathLength=$after.SystemPathLength
        ParentAndPersistentValuesUnchanged=$true;ProjectTools=$after.ProjectTools
    }
}
