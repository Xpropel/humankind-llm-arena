[CmdletBinding()]
param(
    [string]$OutDir = "",
    [switch]$RunSelfTest
)
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $scriptDir 'bin'
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Find-VsDevEnv {
    $candidates = @()
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $installPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null
        if (-not [string]::IsNullOrWhiteSpace($installPath)) {
            $candidates += (Join-Path $installPath 'VC\Auxiliary\Build\vcvars64.bat')
            $candidates += (Join-Path $installPath 'Common7\Tools\VsDevCmd.bat')
        }
    }
    foreach ($root in @(
        'C:\Program Files (x86)\Microsoft Visual Studio\2022',
        'C:\Program Files\Microsoft Visual Studio\2022'
    )) {
        foreach ($edition in @('BuildTools', 'Community', 'Professional', 'Enterprise')) {
            $candidates += (Join-Path $root "$edition\VC\Auxiliary\Build\vcvars64.bat")
            $candidates += (Join-Path $root "$edition\Common7\Tools\VsDevCmd.bat")
        }
    }
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c -PathType Leaf) {
            return $c
        }
    }
    throw 'Could not locate vcvars64.bat or VsDevCmd.bat under VS 2022.'
}

$devEnv = Find-VsDevEnv
$sources = @(
    'native_arena_cli.cpp',
    'sha256.cpp',
    'gzip_inflate.cpp',
    'json_mini.cpp',
    'secret_scan.cpp',
    'run_utf8_env.cpp',
    'cmd_run_utf8.cpp',
    'cmd_verify_parity.cpp',
    'audit_eliminations.cpp',
    'audit_readiness.cpp',
    'audit_extras.cpp',
    'audit_deferred_views.cpp',
    'audit_deferred_settlement.cpp',
    'audit_in_transit.cpp',
    'audit_terminal.cpp',
    'audit_terminal_crosscheck.cpp',
    'audit_consistency.cpp',
    'audit_scoreboard_manifest.cpp',
    'audit_request_proof.cpp',
    'audit_codex.cpp',
    'audit_strict_evidence.cpp',
    'audit_run_helpers.cpp',
    'cmd_audit_run.cpp',
    'cmd_summarize_run.cpp',
    'cmd_agy_local.cpp',
    'cmd_agy_local_spawn.cpp',
    'cmd_self_test_crosscheck.cpp',
    'cmd_self_test_gzip.cpp',
    'cmd_self_test.cpp'
) | ForEach-Object { '"' + (Join-Path $scriptDir $_) + '"' }

$outExe = Join-Path $OutDir 'native_arena_cli.exe'
$objDir = (Join-Path $OutDir 'obj') -replace '\\', '/'
New-Item -ItemType Directory -Force -Path $objDir | Out-Null

$devArgs = if ($devEnv.EndsWith('VsDevCmd.bat', [System.StringComparison]::OrdinalIgnoreCase)) {
    '-arch=x64 -host_arch=x64'
} else {
    ''
}
$clCmd = "cl.exe /nologo /std:c++17 /O2 /EHsc /W4 /WX /utf-8 /Fo`"$objDir/`" /Fe:`"$outExe`" $($sources -join ' ')"
$cmdLine = "call `"$devEnv`" $devArgs >nul && $clCmd"

Write-Host "Using VS dev env: $devEnv"
Write-Host "Compiling: $outExe"
& cmd.exe /d /s /c $cmdLine
if ($LASTEXITCODE -ne 0) {
    throw "cl.exe build failed with exit code $LASTEXITCODE."
}

$hash = (Get-FileHash -LiteralPath $outExe -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "Built $outExe (SHA-256: $hash)"

if ($RunSelfTest) {
    & $outExe self-test
    if ($LASTEXITCODE -ne 0) {
        throw "native_arena_cli.exe self-test failed with exit code $LASTEXITCODE."
    }
}
