#Requires -Version 7.4
<#
.SYNOPSIS
  Preview, export or test one reviewed PiPlay commit on Windows.
.DESCRIPTION
  With no arguments, show the local HEAD without building. Use the full reviewed
  commit ID to run the gate in a new folder or export a Git ZIP for another PC.
  On that PC use a trusted copy of this script and the digest from the exporter.
  These checks identify the source. They do not sandbox untrusted code. The gate
  runs as your account and can use its GitHub login.
  The result is local evidence. It does not satisfy a required check on GitHub.
.PARAMETER Commit
  Full Git commit ID. Required for -Run and -Export.
.PARAMETER Base
  Full commit ID of main at this moment. Required for -Run and -Export. The commit
  must contain it, or the merge would be something nobody tested. A run from
  -Archive only records it, because the export has checked it.
.PARAMETER Export
  Write the source archive and return its path, commit, base and SHA-256.
.PARAMETER Run
  Execute the local gate and save the log and result under the results root.
.PARAMETER Archive
  Run from an exported ZIP instead of the local Git repository. Requires -Sha256.
.PARAMETER Sha256
  Expected SHA-256 from the trusted export.
.PARAMETER ResultsRoot
  Parent directory for new run folders. Defaults to MACHINE_WORKLOAD_ROOT\PiPlay\ci.
.EXAMPLE
  .\scripts\Invoke-CommitCI.ps1
.EXAMPLE
  .\scripts\Invoke-CommitCI.ps1 -Commit $reviewedCommit -Base $currentMain -Run
.EXAMPLE
  $package = .\scripts\Invoke-CommitCI.ps1 -Commit $reviewedCommit -Base $currentMain -Export
  .\scripts\Invoke-CommitCI.ps1 -Commit $package.commit -Base $package.base -Run -Archive $package.archive -Sha256 $package.sha256
#>
[CmdletBinding()]
param(
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Commit,
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Base,
    [switch]$Export,
    [switch]$Run,
    [string]$Archive,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$Sha256,
    [string]$ResultsRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if ($Run -and $Export) { throw 'Choose either -Run or -Export.' }
if (($Archive -or $Sha256) -and !($Run -and $Archive -and $Sha256)) {
    throw 'Supply -Archive and -Sha256 together with -Run.'
}
if (!$Archive) {
    $ref = if ($Commit) { $Commit } else { 'HEAD' }
    $id = git --no-replace-objects -C $repo rev-parse --verify "$ref^{commit}"
    if ($LASTEXITCODE -ne 0 -or !$id -or ($Commit -and $id -ne $Commit)) {
        throw "Cannot verify PiPlay commit $ref in this checkout."
    }
    if (!$Run -and !$Export) {
        git --no-replace-objects -C $repo show -s --format='%H %s' $id
        Write-Host 'Review the commit, then pass -Commit <full SHA> with -Run or -Export.'
        return
    }
}
if (!$Commit) { throw 'Pass -Commit with the full reviewed SHA. Run without arguments to preview HEAD.' }
if (!$Base) { throw 'Pass -Base with the full SHA of main at this moment.' }
$Base = $Base.ToLowerInvariant()
if (!$Archive) {
    git --no-replace-objects -C $repo merge-base --is-ancestor $Base $Commit
    if ($LASTEXITCODE -ne 0) { throw "Commit $Commit does not contain main $Base. Merge main into the branch first." }
}
if (!$ResultsRoot) {
    if (!$env:MACHINE_WORKLOAD_ROOT -or !(Test-Path -LiteralPath $env:MACHINE_WORKLOAD_ROOT -PathType Container)) {
        throw 'MACHINE_WORKLOAD_ROOT is missing or invalid. Specify -ResultsRoot for a standalone run.'
    }
    $ResultsRoot = Join-Path $env:MACHINE_WORKLOAD_ROOT 'PiPlay\ci'
}
$Commit = $Commit.ToLowerInvariant()
$folder = Join-Path $ResultsRoot ($Commit.Substring(0, 12) + '-' + [guid]::NewGuid().ToString('N'))
$folder = (New-Item -ItemType Directory -Path $folder).FullName
if (!$Archive) {
    $Archive = Join-Path $folder 'source.zip'
    git --no-replace-objects -C $repo archive --format=zip --output=$Archive $Commit
    if ($LASTEXITCODE -ne 0) { throw "Git could not export $Commit." }
    $Sha256 = (Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash
    if ($Export) {
        return [pscustomobject]@{ commit = $Commit; base = $Base; sha256 = $Sha256; archive = $Archive }
    }
}

$source = Join-Path $folder 'source'
$log = Join-Path $folder 'gate.log'
$result = [ordered]@{
    commit = $Commit
    base = $Base
    sha256 = $Sha256
    startedUtc = [datetime]::UtcNow
    passed = $false
    exitCode = $null
    tests = [ordered]@{ passed = 0; failed = 0; skipped = 0 }
    stage = 'verify'
}
Write-Host "PiPlay CI results in $folder"
try {
    # Keep the same read handle from verification through extraction.
    $file = [IO.File]::OpenRead((Get-Item -LiteralPath $Archive).FullName)
    try {
        if ((Get-FileHash -InputStream $file -Algorithm SHA256).Hash -ne $Sha256) {
            throw 'Source archive SHA-256 mismatch.'
        }
        $file.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($file, [IO.Compression.ZipArchiveMode]::Read)
        try {
            if ($zip.Comment -cne $Commit) { throw 'Git archive commit mismatch.' }
            $result.stage = 'extract'
            [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip, $source)
        } finally { $zip.Dispose() }
    } finally { $file.Dispose() }

    $result.stage = 'gate'
    Push-Location -LiteralPath $source
    try {
        $gate = Join-Path $source 'scripts\Test-LocalCI.ps1'
        if (!(Test-Path -LiteralPath $gate -PathType Leaf)) { throw 'PiPlay local gate missing.' }
        & pwsh -NoProfile -NonInteractive -File $gate 2>&1 | Tee-Object -FilePath $log | Out-Host
        $result.exitCode = $LASTEXITCODE
        if ($result.exitCode -ne 0 -or (Get-Content -LiteralPath $log -Tail 1) -cne 'LOCAL CI: PASS') {
            throw "PiPlay gate did not pass. See $log."
        }
        # The final message alone would also pass a gate that tested nothing. Each test project adds one line.
        foreach ($line in Select-String -LiteralPath $log -Pattern '^\w+!\s+- Failed:\s+(\d+), Passed:\s+(\d+), Skipped:\s+(\d+),') {
            $failed, $passed, $skipped = $line.Matches[0].Groups[1..3].Value
            $result.tests.failed += [int]$failed
            $result.tests.passed += [int]$passed
            $result.tests.skipped += [int]$skipped
        }
        if ($result.tests.passed -eq 0 -or $result.tests.failed -ne 0 -or $result.tests.skipped -ne 0) {
            throw "PiPlay gate reports $($result.tests.passed) passed, $($result.tests.failed) failed and $($result.tests.skipped) skipped tests. See $log."
        }
        $result.stage = 'complete'
        $result.passed = $true
    } finally { Pop-Location }
} finally {
    $result.finishedUtc = [datetime]::UtcNow
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $folder 'result.json')
    if ((Test-Path -LiteralPath $source) -and
        (Resolve-Path -LiteralPath $source).Path -eq (Join-Path $folder 'source')) {
        Remove-Item -LiteralPath $source -Recurse -Force
    }
}
