#Requires -Version 7.4
<#
.SYNOPSIS
    Dispatches a committed PiPlay revision (or checks status) through a configured local Windows CI guest runner.
.DESCRIPTION
    Locates an installed workstation guest CI dispatcher (Invoke-GuestContracts.ps1)
    via -GuestRunnerPath, DEVHOME_GUEST_RUNNER, the active installed runtime pointer
    under MACHINE_TOOLS_ROOT, or the MACHINE_CODE_ROOT fallback.
    In Run mode it targets this checkout or linked worktree automatically so
    committed changes can be verified in an isolated Windows guest directly from
    the PiPlay repository.
.PARAMETER Revision
    Committed Git revision to test. Default: HEAD. Uncommitted edits stay local.
.PARAMETER TimeoutMinutes
    Guest run timeout in minutes (1..40, default 40).
.PARAMETER WaitSlot
    Wait up to -SlotTimeoutMinutes if the guest slot is transiently busy.
.PARAMETER SlotTimeoutMinutes
    Maximum minutes to wait for a busy guest slot when -WaitSlot is set (1..60, default 15).
.PARAMETER Check
    Run a read-only availability snapshot on the guest without reserving a slot.
.PARAMETER Status
    Read a guest job's state and verdict. Exit 0 passed, 3 running, 1 failed/unreadable.
.PARAMETER Job
    32-character hex job ID to inspect with -Status (defaults to the latest job).
.PARAMETER Log
    With -Status, print the complete job log.
.PARAMETER Wait
    Poll until the guest job finishes.
.PARAMETER GuestRunnerPath
    Optional explicit path to the local guest CI dispatcher script.
.EXAMPLE
    pwsh -NoProfile -File .\scripts\Invoke-GuestCI.ps1 -Check
.EXAMPLE
    pwsh -NoProfile -File .\scripts\Invoke-GuestCI.ps1 -WaitSlot -Wait
.EXAMPLE
    pwsh -NoProfile -File .\scripts\Invoke-GuestCI.ps1 -Status -Log
#>
[CmdletBinding(DefaultParameterSetName = 'Run')]
param(
    [Parameter(ParameterSetName = 'Run')][string]$Revision = 'HEAD',
    [Parameter(ParameterSetName = 'Run')][ValidateRange(1, 40)][int]$TimeoutMinutes = 40,
    [Parameter(ParameterSetName = 'Run')][switch]$WaitSlot,
    [Parameter(ParameterSetName = 'Run')][ValidateRange(1, 60)][int]$SlotTimeoutMinutes = 15,
    [Parameter(ParameterSetName = 'Check', Mandatory)][switch]$Check,
    [Parameter(ParameterSetName = 'Status', Mandatory)][switch]$Status,
    [Parameter(ParameterSetName = 'Status')][ValidatePattern('^[0-9a-f]{32}$')][string]$Job,
    [Parameter(ParameterSetName = 'Status')][switch]$Log,
    [Parameter(ParameterSetName = 'Run')][Parameter(ParameterSetName = 'Status')][switch]$Wait,
    [string]$GuestRunnerPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-GuestRunnerOrdinaryFile {
    param([Parameter(Mandatory)][string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.Path]::IsPathRooted($Path)) {
        return $false
    }
    $full = [IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        return $false
    }
    $candidate = $full
    while ($candidate) {
        $item = Get-Item -LiteralPath $candidate -Force -ErrorAction SilentlyContinue
        if ($null -ne $item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing reparse point along guest runner path: '$candidate'."
        }
        $parent = Split-Path -Parent $candidate
        if (-not $parent -or $parent -eq $candidate) { break }
        $candidate = $parent
    }
    return $true
}

function Resolve-GuestContractsRunner {
    param([AllowEmptyString()][string]$ExplicitPath)

    $override = if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        $ExplicitPath
    }
    elseif (-not [string]::IsNullOrWhiteSpace($env:DEVHOME_GUEST_RUNNER)) {
        $env:DEVHOME_GUEST_RUNNER
    }
    else {
        ''
    }

    if ($override) {
        $fullOverride = [IO.Path]::GetFullPath($override)
        if (-not (Test-GuestRunnerOrdinaryFile -Path $fullOverride)) {
            throw "Configured guest runner was not found: '$fullOverride'."
        }
        return $fullOverride
    }

    if (-not [string]::IsNullOrWhiteSpace($env:MACHINE_TOOLS_ROOT)) {
        $toolsRoot = $null
        try {
            $toolsRoot = [IO.Path]::GetFullPath($env:MACHINE_TOOLS_ROOT)
        }
        catch {
            $toolsRoot = $null
        }
        if (-not [string]::IsNullOrWhiteSpace($toolsRoot)) {
            $pointerPath = Join-Path $toolsRoot 'SevLocal\Data\DevHome\active-runtime.json'
            if (Test-GuestRunnerOrdinaryFile -Path $pointerPath) {
                $candidateReleaseRoot = $null
                try {
                    $pointer = Get-Content -LiteralPath $pointerPath -Raw | ConvertFrom-Json -NoEnumerate
                    if ($pointer -is [pscustomobject]) {
                        $artifactProp = $pointer.PSObject.Properties['artifact']
                        $releaseRootProp = $pointer.PSObject.Properties['releaseRoot']
                        if ($null -ne $artifactProp -and
                            [string]$artifactProp.Value -ceq 'devhome-shell-active-runtime' -and
                            $null -ne $releaseRootProp -and
                            -not [string]::IsNullOrWhiteSpace([string]$releaseRootProp.Value)) {
                            $runtimeRoot = [IO.Path]::GetFullPath((Join-Path $toolsRoot 'SevLocal\Apps\DevHome\runtime')).TrimEnd('\', '/') + '\'
                            $resolvedReleaseRoot = [IO.Path]::GetFullPath([string]$releaseRootProp.Value)
                            if ($resolvedReleaseRoot.StartsWith($runtimeRoot, [StringComparison]::OrdinalIgnoreCase)) {
                                $candidateReleaseRoot = $resolvedReleaseRoot
                            }
                        }
                    }
                }
                catch {
                    $candidateReleaseRoot = $null
                }
                if (-not [string]::IsNullOrWhiteSpace($candidateReleaseRoot)) {
                    $installedRunner = Join-Path $candidateReleaseRoot 'shell\tests\Invoke-GuestContracts.ps1'
                    if (Test-GuestRunnerOrdinaryFile -Path $installedRunner) {
                        return $installedRunner
                    }
                }
            }
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($env:MACHINE_CODE_ROOT)) {
        $checkoutRunner = [IO.Path]::GetFullPath((Join-Path $env:MACHINE_CODE_ROOT 'DevHome\shell\tests\Invoke-GuestContracts.ps1'))
        if (Test-GuestRunnerOrdinaryFile -Path $checkoutRunner) {
            return $checkoutRunner
        }
    }

    throw 'Local Windows CI guest runner Invoke-GuestContracts.ps1 is not configured on this workstation. Set -GuestRunnerPath, DEVHOME_GUEST_RUNNER, MACHINE_TOOLS_ROOT, or MACHINE_CODE_ROOT, or run .\scripts\Test-LocalCI.ps1 locally.'
}

$runner = Resolve-GuestContractsRunner -ExplicitPath $GuestRunnerPath
$repoRoot = Split-Path -Parent $PSScriptRoot
$global:LASTEXITCODE = 0

if ($Check) {
    & $runner -Check
}
elseif ($Status) {
    $statusArgs = @{ Status = $true }
    if ($Job) { $statusArgs['Job'] = $Job }
    if ($Log) { $statusArgs['Log'] = $true }
    if ($Wait) { $statusArgs['Wait'] = $true }
    & $runner @statusArgs
}
else {
    $runArgs = @{
        Repo               = $repoRoot
        Revision           = $Revision
        TimeoutMinutes     = $TimeoutMinutes
        SlotTimeoutMinutes = $SlotTimeoutMinutes
    }
    if ($WaitSlot) { $runArgs['WaitSlot'] = $true }
    if ($Wait) { $runArgs['Wait'] = $true }
    & $runner @runArgs
}

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
