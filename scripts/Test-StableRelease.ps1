#Requires -Version 7.4
<#
.SYNOPSIS
Run release and archive checks against a simulated API and synthetic files only.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Publish-Release.ps1')
. (Join-Path $PSScriptRoot 'Install-PiPlay.ps1')

function Assert-Condition($Value, $Message) { if (!$Value) { throw $Message } }
function Assert-Rejected([scriptblock]$Action, [string]$Pattern) {
    try { $null = & $Action } catch {
        if ($_.Exception.Message -notmatch $Pattern) { throw }
        return
    }
    throw "Expected rejection matching '$Pattern'."
}
function New-Fixture([string]$Extra = '', [switch]$Broken, [switch]$Dirty, [switch]$Diagnostic, [int]$Build = 1) {
    $buffer = [IO.MemoryStream]::new()
    $archive = [IO.Compression.ZipArchive]::new($buffer, 'Create', $true)
    $exe = [Text.Encoding]::UTF8.GetBytes("fixture-$Build")
    $sha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($exe))
    $meta = @{
        project = 'PiPlay'; channel = 'Stable'; configuration = 'Release'; version = '1.0.0'; buildNumber = $Build
        sourceCommit = $commitId; sourceDirty = [bool]$Dirty; releaseEvidence = $true; artifactCount = 1
        publishLabel = 'fixture'; archive = $assetName
        artifactHashes = @(@{ path = 'PiPlay.exe'; size = $exe.Length; sha256 = $sha })
    }
    if ($Broken) { $exe[0] = 0 }
    if ($Diagnostic) { $meta.releaseEvidence = $false }
    $files = @{ 'PiPlay.exe' = $exe; 'build-info.json' = [Text.Encoding]::UTF8.GetBytes(($meta | ConvertTo-Json -Depth 5)) }
    if ($Extra) { $files[$Extra] = $exe }
    foreach ($f in $files.Keys) {
        $file = $archive.CreateEntry($f).Open()
        $file.Write($files[$f])
        $file.Dispose()
    }
    $archive.Dispose()
    $buffer.Dispose()
    return ,$buffer.ToArray()
}

# Shadow the transport. Unexpected requests must never reach a network.
function Invoke-PiPlayApi {
    param($Path, $Method = 'Get', $Body, [switch]$Download, [switch]$AllowMissing)
    switch -Regex ($Path) {
        '^git/ref/' { return @{ object = @{ type = 'commit'; sha = $remoteCommit } } }
        '^releases/tags/' { if ($record -and !$record.draft) { return $record }; return }
        '^releases\?' { if ($record) { return $record }; return }
        '^releases$' {
            $script:creates++
            $script:record = @{ id = 7; draft = $Body.draft; prerelease = $false; tag_name = $Body.tag_name
                assets = @(); html_url = 'https://example.invalid/release' }
            return $record
        }
        '^releases/7/assets\?' {
            $script:uploads++
            if ($failUpload) { throw 'Synthetic upload failed.' }
            $digest = 'sha256:' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Body))
            $record.assets = @(@{ id = 8; state = 'uploaded'; digest = $digest; name = $assetName; size = $Body.Length })
            return
        }
        '^releases/7$' { if ($Method -eq 'Patch') { $record.draft = $Body.draft }; return $record }
        '^releases/latest$' { if (!$record) { throw '404 release not found' }; return $record }
        '^releases/assets/8$' { if ($Download) { return ,$fixture } }
        default { throw "Unexpected fixture API call $Method $Path." }
    }
}

$commitId = 'a' * 40
$remoteCommit = $commitId
$assetName = 'PiPlay-fixture-stable.zip'
$tagName = 'stable-v1.0.0-b1'
$fixture = New-Fixture
$good = Read-StableArchive $fixture $tagName -Commit $commitId
foreach ($extra in '../outside', 'dir/../../bad', 'C:/outside', 'foo:bar', 'PiPlayData/settings.json', 'con', 'sub/aux.txt') {
    Assert-Rejected { Read-StableArchive (New-Fixture -Extra $extra) $tagName } 'Unsafe payload'
}
Assert-Rejected { Read-StableArchive (New-Fixture -Extra 'unlisted.dll') $tagName } 'Unlisted'
Assert-Rejected { Read-StableArchive (New-Fixture -Broken) $tagName } 'hash mismatch'
Assert-Rejected { Read-StableArchive (New-Fixture -Dirty) $tagName } 'clean Stable'
Assert-Rejected { Read-StableArchive (New-Fixture -Diagnostic) $tagName } 'clean Stable'
Assert-Rejected { Read-StableArchive $fixture 'stable-v1.0.0-b2' } 'clean Stable'
Assert-Rejected { Read-StableArchive $fixture $tagName -Digest 'sha256:bad' } 'digest mismatch'
Assert-Rejected { Read-StableArchive $fixture $tagName -Commit ('b' * 40) } 'clean Stable'
$record = $null
$creates = $uploads = 0
$failUpload = $true
function Send-Fixture { Send-StableArchive $fixture $assetName $tagName $commitId $good.Digest }
Assert-Rejected { Send-Fixture } 'Synthetic upload'
Assert-Condition ($record.draft -and $creates -eq 1) 'Failed upload went public.'
Assert-Rejected { Get-StableAsset $record } 'published Stable'
$failUpload = $false
$success = Send-Fixture
Assert-Condition (!$record.draft -and $success.Digest -eq $good.Digest) 'Draft retry failed.'
$null = Send-Fixture
Assert-Condition ($creates -eq 1 -and $uploads -eq 2) 'Matching asset was published twice.'
$oneAsset = $record.assets
$record.assets = @()
Assert-Rejected { Get-StableAsset $record } 'exactly one'
$record.assets = $oneAsset + $oneAsset
Assert-Rejected { Get-StableAsset $record } 'exactly one'
$record.assets = $oneAsset
$record.prerelease = $true
Assert-Rejected { Get-StableAsset $record } 'published Stable'
$record.prerelease = $false
$record.assets[0].digest = 'sha256:other'
Assert-Rejected { Send-Fixture } 'Conflicting'
$record.assets[0].digest = $good.Digest
$remoteCommit = 'b' * 40
Assert-Rejected { Send-Fixture } 'Remote tag'
Assert-Condition ($uploads -eq 2) 'Conflict uploaded new bytes.'
Write-Output 'PASS archive integrity, unsafe paths, release identity, interrupted upload, retry, no-op and conflicts.'

# Never enumerate or stop real processes in the fixture run.
function Stop-PiPlayTarget([string]$Root) { $script:stops++ }
$stops = 0
$sandbox = [IO.Directory]::CreateTempSubdirectory('PiPlay-release-').FullName
try {
    $target = Join-Path $sandbox 'Stable'
    $app = Join-Path $target 'PiPlay.exe'
    $data = Join-Path $target 'PiPlayData'
    $settings = Join-Path $data 'settings.json'
    $null = Invoke-PiPlayInstall $target Check
    $null = Invoke-PiPlayInstall $target Apply -WhatIf
    Assert-Condition (!(Test-Path $target) -and !$stops) 'Preview wrote an installation.'
    $null = Invoke-PiPlayInstall $target Apply
    Assert-Condition ([IO.File]::ReadAllText($app) -eq 'fixture-1') 'First install failed.'
    [void][IO.Directory]::CreateDirectory($data)
    [IO.File]::WriteAllText($settings, 'keep')
    $savedRecord = $record
    $record = $null
    Assert-Rejected { Invoke-PiPlayInstall $target Apply } '404'
    $record = $savedRecord
    $record.assets[0].digest = 'sha256:bad'
    Assert-Rejected { Invoke-PiPlayInstall $target Apply } 'digest mismatch'
    $fixture = New-Fixture -Broken
    $record.assets[0].size = $fixture.Length
    $record.assets[0].digest = $null
    Assert-Rejected { Invoke-PiPlayInstall $target Apply } 'hash mismatch'
    Assert-Condition ($stops -eq 1 -and [IO.File]::ReadAllText($app) -eq 'fixture-1') 'Failed check touched installation.'
    $fixture = New-Fixture -Build 2
    $record.assets[0].size = $fixture.Length
    $record.tag_name = 'stable-v1.0.0-b2'
    $null = Invoke-PiPlayInstall $target Apply
    Assert-Condition ([IO.File]::ReadAllText($app) -eq 'fixture-2') 'Update failed.'
    $before = $stops
    $null = Invoke-PiPlayInstall $target Apply
    Assert-Condition ($stops -eq $before) 'A matching installation stopped the player.'
    Assert-Condition ([IO.File]::ReadAllText($settings) -eq 'keep') 'Data lost during update.'
    $saved = [IO.File]::ReadAllBytes("$target.piplay-before/PiPlay.exe")
    [IO.File]::WriteAllText("$target.piplay-before/PiPlay.exe", 'damaged')
    Assert-Rejected { Invoke-PiPlayInstall $target Rollback } 'failed verification'
    Assert-Condition ($stops -eq $before) 'A damaged backup stopped the player.'
    [IO.File]::WriteAllBytes("$target.piplay-before/PiPlay.exe", $saved)
    Invoke-PiPlayInstall $target Rollback
    Assert-Condition ([IO.File]::ReadAllText($app) -eq 'fixture-1') 'Rollback failed.'
    [IO.Directory]::Move("$target.piplay-before", "$target.piplay-next")
    [IO.Directory]::Move($target, "$target.piplay-before")
    [IO.Directory]::Move("$target.piplay-before/PiPlayData", "$target.piplay-next/PiPlayData")
    Invoke-PiPlayInstall $target Recover
    Assert-Condition ([IO.File]::ReadAllText($settings) -eq 'keep' -and [IO.File]::ReadAllText($app) -eq 'fixture-1') 'Recovery failed.'
    [IO.Directory]::Move($target, "$target.piplay-next")
    Invoke-PiPlayInstall $target Recover
    Assert-Condition ([IO.File]::ReadAllText($settings) -eq 'keep' -and [IO.File]::ReadAllText($app) -eq 'fixture-1') 'First install recovery failed.'
    Write-Output 'PASS check-only, preview, empty install, missing release, corrupt asset, update, data, rollback and interrupted swap.'
}
finally {
    $resolved = (Resolve-Path -LiteralPath $sandbox).Path
    if ([IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
        [IO.Path]::GetFileName($resolved) -notlike 'PiPlay-release-*') { throw 'Unexpected fixture location.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
