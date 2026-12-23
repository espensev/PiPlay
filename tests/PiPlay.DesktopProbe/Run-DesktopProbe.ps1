#requires -Version 7
<#
.SYNOPSIS
  Runs the real PiPlay on a hidden desktop and drives it with mouse and key messages.
.DESCRIPTION
  Review aid, never release evidence. Nothing appears on the visible desktop, and the browser is muted.
  Uses the Default channel with a fresh data folder under -Out. See README.md.
#>
param(
    [ValidateSet('profiles', 'panel', 'popout', 'shorts', 'settings', 'controls', 'window', 'race', 'start', 'position', 'watch', 'live', 'live-locked', 'live-young', 'live-back', 'live-back-locked', 'live-back-young', 'live-long', 'live-begin', 'live-far', 'ad', 'begin', 'real-ad', 'real-ad-60', 'picked', 'changed', 'emptied', 'small', 'hide', 'fail', 'view', 'locked-continue', 'locked-retry', 'locked-cancel', 'offline', 'offline-inputs', 'offline-presses', 'offline-jumps', 'offline-speeds', 'offline-loads', 'offline-pauses', 'offline-ads', 'offline-moves', 'offline-streams', 'offline-live', 'offline-edge', 'offline-app', 'offline-popout')] [string] $Scenario = 'popout',
    [string] $Out = (Join-Path ([IO.Path]::GetTempPath()) 'PiPlayDesktopProbe')
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$kit = Join-Path $here 'obj\browser'
$app = Join-Path ${env:ProgramFiles(x86)} 'Microsoft\EdgeWebView\Application'
$runtime = Get-ChildItem $app -Directory | Where-Object Name -Match '^\d+(\.\d+){3}$' | Sort-Object { [version] $_.Name } | Select-Object -Last 1
if (-not $runtime) { throw "The WebView2 runtime was not found under $app." }

# WebView2 always starts its browser on the normal desktop. A folder of links to the installed runtime,
# with a small stand-in for msedgewebview2.exe, starts the same browser on the hidden one.
if (-not (Test-Path (Join-Path $kit 'runtime.txt')) -or (Get-Content (Join-Path $kit 'runtime.txt') -Raw).Trim() -ne $runtime.FullName) {
    if (Test-Path $kit) { Get-ChildItem (Join-Path $kit 'rt') -ErrorAction Ignore | ForEach-Object { $_.Delete() }; Remove-Item $kit -Recurse -Force }
    $rt = (New-Item -ItemType Directory (Join-Path $kit 'rt') -Force).FullName
    foreach ($e in Get-ChildItem -LiteralPath $runtime.FullName) {
        if ($e.Name -eq 'msedgewebview2.exe') { continue }
        New-Item -ItemType ($e.PSIsContainer ? 'Junction' : 'SymbolicLink') -Path (Join-Path $rt $e.Name) -Target $e.FullName | Out-Null
    }
    $vs = & (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe') -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $vs) { throw 'The stand-in needs the Visual C++ build tools.' }
    $n = $runtime.Name -replace '\.', ','
    Set-Content (Join-Path $kit 'stand-in.rc') "1 VERSIONINFO`nFILEVERSION $n`nPRODUCTVERSION $n`nBEGIN`n BLOCK `"StringFileInfo`" BEGIN BLOCK `"040904b0`" BEGIN VALUE `"FileVersion`",`"$($runtime.Name)`" VALUE `"ProductVersion`",`"$($runtime.Name)`" END END`n BLOCK `"VarFileInfo`" BEGIN VALUE `"Translation`",0x409,1200 END`nEND" -Encoding ascii
    Set-Content (Join-Path $kit 'build.cmd') "@call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul`n@cd /d `"$kit`"`n@rc /nologo stand-in.rc && cl /nologo /O1 /MT `"$here\BrowserStandIn\stand-in.c`" stand-in.res /Fe:rt\msedgewebview2.exe /link /SUBSYSTEM:WINDOWS user32.lib" -Encoding ascii
    & $env:ComSpec /c (Join-Path $kit 'build.cmd') | Out-Null
    if (-not (Test-Path (Join-Path $rt 'msedgewebview2.exe'))) { throw 'The stand-in did not build.' }
    Set-Content (Join-Path $kit 'runtime.txt') $runtime.FullName
}

dotnet build (Join-Path $here 'PiPlay.DesktopProbe.csproj') -c Debug -v q --nologo
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$env:PROBE_KIT = $kit
& (Join-Path $here 'bin\Debug\net10.0-windows\PiPlay.DesktopProbe.exe') $Out $Scenario
exit $LASTEXITCODE
