#Requires -Version 7.4
<#
.SYNOPSIS
Check the published Stable ZIP. Use -Apply to install it or -Rollback to restore the previous copy.
.DESCRIPTION
Run outside the installation directory. Without a switch, only fetch and validate.
An interrupted swap can be reversed offline with -Recover. The target defaults to
the containing Stable installation, PIPLAY_STABLE_ROOT, or LocalApplicationData/PiPlay-Stable.
.EXAMPLE
./Install-PiPlay.ps1 -InstallRoot $env:PIPLAY_STABLE_ROOT -Apply -WhatIf
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName='Check', PositionalBinding=$false)]
param(
    [string]$InstallRoot,
    [Parameter(ParameterSetName='Check')][switch]$CheckOnly,
    [Parameter(ParameterSetName='Apply',Mandatory)][switch]$Apply,
    [Parameter(ParameterSetName='Rollback',Mandatory)][switch]$Rollback,
    [Parameter(ParameterSetName='Recover',Mandatory)][switch]$Recover
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'StableArchive.ps1')
. (Join-Path $PSScriptRoot 'PublishLock.ps1')

function Assert-PiPlayDirectory([string]$Root, [switch]$AllowEmpty) {
    if (!(Test-Path -LiteralPath $Root)) {
        if ($AllowEmpty) { return }
        throw "Missing installation at $Root."
    }
    if ((Get-Item -LiteralPath $Root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing linked directory $Root."
    }
    if ($AllowEmpty -and !(Get-ChildItem -LiteralPath $Root -Force)) { return }
    $manifest = Join-Path $Root 'build-info.json'
    if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { throw "Not a PiPlay installation at $Root." }
    $info = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    if ($info.project -cne 'PiPlay' -or $info.channel -cne 'Stable') { throw "Not a Stable installation at $Root." }
}

function Assert-StagedPiPlay([string]$Root) {
    Assert-PiPlayDirectory $Root
    $info = Get-Content -LiteralPath (Join-Path $Root 'build-info.json') -Raw | ConvertFrom-Json
    $checked = @{}
    foreach ($artifact in $info.artifactHashes) {
        Assert-PayloadPath $artifact.path
        $file = Join-Path $Root $artifact.path
        if ($checked[$artifact.path] -or (Get-Item -LiteralPath $file).Length -ne $artifact.size -or
            (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $artifact.sha256) {
            throw "Staged file failed verification: $($artifact.path)."
        }
        $checked[$artifact.path] = $true
    }
    if (!$checked['PiPlay.exe'] -or $checked.Count -ne $info.artifactCount) { throw 'Incomplete staged installation.' }
}

function Stop-PiPlayTarget([string]$Root) {
    $target = Join-Path $Root 'PiPlay.exe'
    foreach ($process in @(Get-Process -Name PiPlay -ErrorAction SilentlyContinue)) {
        if ($process.Path -ieq $target) {
            $process | Stop-Process -Force -ErrorAction Stop
            if (!$process.WaitForExit(5000)) { throw "Could not stop the target at $target." }
        }
    }
}

function Restore-InterruptedInstall([string]$Root) {
    $next = "$Root.piplay-next"
    $previous = "$Root.piplay-before"
    Assert-PiPlayDirectory $next
    if (![IO.Directory]::Exists($Root)) {
        if (![IO.Directory]::Exists($previous)) {
            Assert-StagedPiPlay $next
            [IO.Directory]::Move($next, $Root)
            return
        }
        Assert-PiPlayDirectory $previous -AllowEmpty
        $data = Join-Path $next 'PiPlayData'
        if ([IO.Directory]::Exists($data)) {
            [IO.Directory]::Move($data, (Join-Path $previous 'PiPlayData'))
        }
        [IO.Directory]::Move($previous, $Root)
    }
    # Nothing queued for this install is ever silently deleted.
    [IO.Directory]::Move($next, "$Root.piplay-interrupted-$([guid]::NewGuid())")
}

function Switch-PiPlayInstall([string]$Root, [string]$Stage, [switch]$Undo) {
    $previous = "$Root.piplay-before"
    $next = "$Root.piplay-next"
    if (Test-Path -LiteralPath $next) { throw 'Interrupted install found. Run -Recover first.' }
    Assert-PiPlayDirectory $Root -AllowEmpty
    Assert-StagedPiPlay $Stage
    if (Test-Path -LiteralPath (Join-Path $Stage 'PiPlayData')) { throw 'The staged copy must not contain user data.' }
    if (Test-Path -LiteralPath $previous) { Assert-PiPlayDirectory $previous -AllowEmpty }
    Stop-PiPlayTarget $Root
    if (!$Undo -and [IO.Directory]::Exists($previous)) {
        [IO.Directory]::Move($previous, "$previous-$([guid]::NewGuid())")
    }
    [IO.Directory]::Move($Stage, $next)
    try {
        if ([IO.Directory]::Exists($Root)) {
            [IO.Directory]::Move($Root, $previous)
            $data = Join-Path $previous 'PiPlayData'
            if ([IO.Directory]::Exists($data)) {
                [IO.Directory]::Move($data, (Join-Path $next 'PiPlayData'))
            }
        }
        [IO.Directory]::Move($next, $Root)
    } catch {
        Restore-InterruptedInstall $Root
        throw
    }
}

function Invoke-PiPlayInstall {
    [CmdletBinding(SupportsShouldProcess)]
    param([string]$Root, [ValidateSet('Check','Apply','Rollback','Recover')][string]$Action)
    if (![IO.Path]::IsPathFullyQualified($Root)) { throw 'Use an absolute -InstallRoot.' }
    $Root = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root))
    if ($Root -eq [IO.Path]::GetPathRoot($Root)) { throw 'Choose a dedicated directory, not a volume root.' }
    if ($Action -in 'Apply','Check') {
        $release = Invoke-PiPlayApi 'releases/latest'
        $asset = Get-StableAsset $release
        $bytes = Invoke-PiPlayApi "releases/assets/$([long]$asset.id)" -Download
        if ($bytes.Length -ne $asset.size) { throw 'Truncated release asset.' }
        $digest = if ($asset.PSObject.Properties.Name -contains 'digest' -or
            ($asset -is [Collections.IDictionary] -and $asset.Contains('digest'))) { $asset.digest }
        $checked = Read-StableArchive -Bytes $bytes -Tag $release.tag_name -Digest $digest
        [pscustomobject]@{ Tag = $release.tag_name; Digest = $checked.Digest; Target = $Root }
        if ($Action -eq 'Check') { return }
    }
    if (!$PSCmdlet.ShouldProcess($Root, "$Action PiPlay Stable")) { return }
    try {
        New-PublishLock -Key "deploy|$Root" -What $Root | Out-Null
        if ($Action -eq 'Recover') { Restore-InterruptedInstall $Root; return }
        if ($Action -eq 'Rollback') {
            Switch-PiPlayInstall $Root "$Root.piplay-before" -Undo
            return
        }
        if (Test-Path -LiteralPath "$Root.piplay-next") { throw 'Interrupted install found. Run -Recover first.' }
        Assert-PiPlayDirectory $Root -AllowEmpty
        $installed = Join-Path $Root 'build-info.json'
        if (Test-Path -LiteralPath $installed -PathType Leaf) {
            $local = Get-Content -Raw -LiteralPath $installed | ConvertFrom-Json
            if (($local | ConvertTo-Json -Depth 32 -Compress) -ceq ($checked.Manifest | ConvertTo-Json -Depth 32 -Compress)) {
                try { Assert-StagedPiPlay $Root; return }
                catch { Write-Warning 'The installed files differ from the manifest. Restoring the verified copy.' }
            }
        }
        $stage = "$Root.piplay-stage-$([guid]::NewGuid())"
        $null = Read-StableArchive -Bytes $bytes -Tag $release.tag_name -Digest $checked.Digest -OutputDirectory $stage
        Switch-PiPlayInstall $Root $stage
    }
    finally { Close-PublishLocks }
}

if ($MyInvocation.InvocationName -eq '.') { return }
if (!$InstallRoot) {
    $parent = Split-Path $PSScriptRoot
    $InstallRoot = if (Test-Path -LiteralPath (Join-Path $parent 'build-info.json')) { $parent }
        elseif ($env:PIPLAY_STABLE_ROOT) { $env:PIPLAY_STABLE_ROOT }
        else { Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'PiPlay-Stable' }
}
Invoke-PiPlayInstall -Root $InstallRoot -Action $PSCmdlet.ParameterSetName
