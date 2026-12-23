#Requires -Version 7.4
<#
.SYNOPSIS
Verify an existing Stable deployment and its exact ZIP. Add -Publish for authorized publication.
.DESCRIPTION
Run after Stable promotion and publication of the verified tag. Uses GH_TOKEN with
repository contents write access only for -Publish. Retry the same command after upload failure.
#>
[CmdletBinding(SupportsShouldProcess)]
param([string]$DeployRoot = $env:PIPLAY_STABLE_ROOT, [string]$Archive, [switch]$Publish)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'StableArchive.ps1')

function Send-StableArchive {
    param([byte[]]$Bytes, [string]$Name, [string]$Tag, [string]$Commit, [string]$Digest)
    $ref = (Invoke-PiPlayApi "git/ref/tags/$Tag").object
    if ($ref.type -eq 'tag') { $ref = (Invoke-PiPlayApi "git/tags/$($ref.sha)").object }
    if ($ref.type -ne 'commit' -or $ref.sha -ne $Commit) { throw 'Remote tag does not identify the verified commit.' }

    $release = Invoke-PiPlayApi "releases/tags/$Tag" -AllowMissing
    if (!$release) {
        # A draft may be visible only in the authenticated release list.
        $page = 1
        do {
            $batch = @(Invoke-PiPlayApi "releases?per_page=100&page=$page" | ForEach-Object { $_ })
            $release = $batch | Where-Object tag_name -CEQ $Tag
            $page++
        } while (!$release -and $batch.Count -eq 100)
    }
    if (!$release) {
        $release = Invoke-PiPlayApi releases Post @{ tag_name = $Tag; name = $Tag; draft = $true; prerelease = $false }
    }
    if (@($release).Count -ne 1 -or $release.tag_name -cne $Tag -or $release.prerelease) {
        throw 'Ambiguous or incompatible existing release.'
    }
    $id = [long]$release.id
    $matching = @($release.assets | Where-Object { $_.name -like 'PiPlay-*-stable.zip' })
    if (!$matching.Count) {
        $escaped = [uri]::EscapeDataString($Name)
        $null = Invoke-PiPlayApi "releases/$id/assets?name=$escaped" Post $Bytes
        $release = Invoke-PiPlayApi "releases/$id"
        $matching = @($release.assets | Where-Object { $_.name -like 'PiPlay-*-stable.zip' })
    }
    if ($matching.Count -ne 1 -or $matching[0].name -cne $Name -or
        $matching[0].state -ne 'uploaded' -or $matching[0].digest -ne $Digest) {
        throw 'Conflicting or incomplete upload. No existing asset was replaced.'
    }
    if ($release.draft) { $release = Invoke-PiPlayApi "releases/$id" Patch @{ draft = $false } }
    $asset = Get-StableAsset $release
    if ($asset.digest -ne $Digest -or $release.tag_name -cne $Tag) { throw 'Published release verification failed.' }
    [pscustomobject]@{ Release = $release.html_url; Asset = $asset.name; Digest = $asset.digest }
}

if ($MyInvocation.InvocationName -eq '.') { return }
if (!$DeployRoot) { throw 'Specify -DeployRoot or set PIPLAY_STABLE_ROOT. See Get-Help Publish-Release.ps1.' }
& (Join-Path $PSScriptRoot 'Verify-StableDeploy.ps1') -DeployRoot $DeployRoot
if ($LASTEXITCODE -ne 0) { throw 'Stable deployment verification failed.' }
$manifestPath = Join-Path $DeployRoot 'build-info.json'
$info = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
$tag = "stable-v$($info.version)-b$($info.buildNumber)"
$name = [string]$info.archive
if ($name -cnotmatch '^PiPlay-[a-zA-Z0-9_.-]+-stable\.zip$') { throw 'Invalid archive name.' }
if (!$Archive) { $Archive = Join-Path (Split-Path $PSScriptRoot) 'bin/publish/archive' $name }
if ([IO.Path]::GetFileName($Archive) -cne $name) { throw 'Archive name does not match the deployment.' }
$bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Archive).Path)
$verified = Read-StableArchive -Bytes $bytes -Tag $tag -Commit $info.sourceCommit
if (($verified.Manifest | ConvertTo-Json -Depth 32 -Compress) -cne ($info | ConvertTo-Json -Depth 32 -Compress)) {
    throw 'The ZIP manifest differs from the verified deployment.'
}
if (!$Publish -or !$PSCmdlet.ShouldProcess($tag, 'Publish the verified Stable archive to GitHub')) {
    return $verified.Digest
}
if (!$env:GH_TOKEN) { throw 'Set GH_TOKEN for authorized GitHub publication.' }
try { Send-StableArchive $bytes $name $tag $info.sourceCommit $verified.Digest }
catch { throw "Deployment retained. Retry publication with the same archive. $($_.Exception.Message)" }
