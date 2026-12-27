#Requires -Version 7.4
# Shared by release publication and the Git-free installer. Read and validate the
# same bytes that will be uploaded or extracted. No file is taken from a source ZIP.
Set-StrictMode -Version Latest

function Get-StableAsset {
    param($Release)
    if ($Release.draft -isnot [bool] -or $Release.draft -or $Release.prerelease -isnot [bool] -or
        $Release.prerelease -or $Release.tag_name -cnotmatch '^stable-v\d+\.\d+\.\d+-b[1-9]\d*$') {
        throw 'Expected a published Stable release.'
    }
    $assets = @($Release.assets | Where-Object { $_.name -like 'PiPlay-*-stable.zip' })
    if ($assets.Count -ne 1 -or $assets[0].name -cnotmatch '^PiPlay-[a-zA-Z0-9_.-]+-stable\.zip$' -or
        $assets[0].state -cne 'uploaded' -or [long]$assets[0].size -lt 1 -or [long]$assets[0].size -gt 512MB) {
        throw 'Expected exactly one uploaded PiPlay-*-stable.zip.'
    }
    $assets[0]
}

function Assert-PayloadPath {
    param([string]$Name)
    # ZIP paths are relative to an empty directory. Reject alternate streams,
    # Windows aliases (including trailing dots/spaces), traversal and device names.
    if ($Name -match '^PiPlayData(/|$)' -or $Name -match '[\\:*?"<>|\x00-\x1f]') {
        throw "Unsafe payload path '$Name'."
    }
    foreach ($part in $Name.Split('/')) {
        if (!$part -or $part -match '[. ]$|^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)') {
            throw "Unsafe payload path '$Name'."
        }
    }
}

function Read-StableArchive {
    param(
        [Parameter(Mandatory)][byte[]]$Bytes,
        [Parameter(Mandatory)][string]$Tag,
        [string]$Digest,
        [string]$Commit,
        [string]$OutputDirectory
    )
    $hash = 'sha256:' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
    if ($Digest -and $Digest -ne $hash) { throw 'GitHub asset digest mismatch.' }
    $zip = $null
    $stream = [IO.MemoryStream]::new($Bytes, $false)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
        $files = @{}
        $total = 0L
        foreach ($item in $zip.Entries) {
            $name = $item.FullName
            Assert-PayloadPath $name.TrimEnd('/')
            if ($name.EndsWith('/')) { continue }
            $total += $item.Length
            if ($total -gt 512MB -or $files.ContainsKey($name)) { throw 'Oversized payload or duplicate archive path.' }
            $files[$name] = $item
        }
        if (!$files['PiPlay.exe'] -or !$files['build-info.json']) { throw 'Missing root executable or manifest.' }
        if ($files['build-info.json'].Length -gt 4MB) { throw 'Oversized manifest.' }
        $reader = [IO.StreamReader]::new($files['build-info.json'].Open())
        try { $info = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        if ($Tag -cnotmatch '^stable-v\d+\.\d+\.\d+-b[1-9]\d*$' -or
            $Tag -cne "stable-v$($info.version)-b$($info.buildNumber)" -or
            $info.project -cne 'PiPlay' -or $info.channel -cne 'Stable' -or
            $info.configuration -cne 'Release' -or
            $info.releaseEvidence -isnot [bool] -or !$info.releaseEvidence -or
            $info.sourceDirty -isnot [bool] -or $info.sourceDirty -or
            $info.sourceCommit -notmatch '^[a-f0-9]{40}$' -or ($Commit -and $Commit -ne $info.sourceCommit)) {
            throw 'Not a clean Stable payload for the requested tag and commit.'
        }
        $seen = @{}
        foreach ($entry in $info.artifactHashes) {
            $name = [string]$entry.path
            Assert-PayloadPath $name
            if ($seen[$name] -or !$files[$name] -or $name -in 'build-info.json','VERSION_TABLE.json' -or
                $files[$name].Length -ne [long]$entry.size) { throw "Invalid artifact '$name'." }
            $inputStream = $files[$name].Open()
            try { $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputStream)) }
            finally { $inputStream.Dispose() }
            if ($actual -ne $entry.sha256) { throw "Artifact hash mismatch for '$name'." }
            $seen[$name] = $true
        }
        if (!$seen['PiPlay.exe'] -or $seen.Count -ne $info.artifactCount) { throw 'Incomplete manifest.' }
        foreach ($name in $files.Keys) {
            if (!$seen[$name] -and $name -notin 'build-info.json','VERSION_TABLE.json') {
                throw "Unlisted payload file '$name'."
            }
        }
        if ($OutputDirectory) {
            if (Test-Path -LiteralPath $OutputDirectory) { throw 'Staging directory must be new.' }
            [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip, $OutputDirectory)
        }
        [pscustomobject]@{ Digest = $hash; Manifest = $info }
    }
    finally {
        if ($zip) { $zip.Dispose() }
        $stream.Dispose()
    }
}

function Invoke-PiPlayApi {
    param([string]$Path, [string]$Method = 'Get', $Body, [switch]$Download, [switch]$AllowMissing)
    $headers = @{ Accept = 'application/vnd.github+json' }
    if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }
    $hostName = if ($Body -is [byte[]]) { 'uploads.github.com' } else { 'api.github.com' }
    $request = @{
        Uri = "https://$hostName/repos/espensev/PiPlay/$Path"
        Method = $Method
        Headers = $headers
        ErrorAction = 'Stop'
    }
    if ($Download) {
        $headers.Accept = 'application/octet-stream'
        $response = Invoke-WebRequest @request
        return ,$response.Content
    }
    if ($Body -is [byte[]]) {
        $request.Body = $Body
        $request.ContentType = 'application/zip'
    } elseif ($Body) {
        $request.Body = $Body | ConvertTo-Json -Compress
        $request.ContentType = 'application/json'
    }
    try { Invoke-RestMethod @request }
    catch [Microsoft.PowerShell.Commands.HttpResponseException] {
        if (!$AllowMissing -or [int]$_.Exception.Response.StatusCode -ne 404) { throw }
    }
}
