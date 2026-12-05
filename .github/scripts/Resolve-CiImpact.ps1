[CmdletBinding()]
param([switch] $TestMode)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-CiImpact {
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $ChangedFiles,
        [Parameter(Mandatory)][bool] $ForceFull
    )

    $impact = [ordered]@{
        non_wpf = $false
        wpf = $false
        java = $false
        kotlin = $false
        python = $false
        performance = $false
        summary = ''
    }

    if ($ForceFull -or $ChangedFiles.Count -eq 0) {
        foreach ($key in @('non_wpf', 'wpf', 'java', 'kotlin', 'python', 'performance')) { $impact[$key] = $true }
        $impact.summary = if ($ForceFull) { 'Full validation requested by event policy.' } else { 'Changed paths unavailable; conservative full validation selected.' }
        return $impact
    }

    $unknown = [System.Collections.Generic.List[string]]::new()
    foreach ($rawPath in $ChangedFiles) {
        $path = $rawPath.Replace([char]92, [char]47)
        if ($path.StartsWith('./', [System.StringComparison]::Ordinal)) { $path = $path.Substring(2) }
        if ([string]::IsNullOrWhiteSpace($path)) { continue }

        if ($path.StartsWith('.github/actions/package-java-worker/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.java = $true; $impact.kotlin = $true; $impact.non_wpf = $true; $impact.wpf = $true
            continue
        }
        if ($path.StartsWith('.github/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path -in @('global.json', 'NuGet.Config', 'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props')) {
            foreach ($key in @('non_wpf', 'wpf', 'java', 'kotlin', 'python', 'performance')) { $impact[$key] = $true }
            continue
        }
        if ($path.StartsWith('docs/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path -in @('README.md', 'CHANGELOG.md', 'LICENSE')) { continue }
        if ($path.StartsWith('tools/java-worker-prototype/', [System.StringComparison]::OrdinalIgnoreCase)) { $impact.java = $true; continue }
        if ($path.StartsWith('tools/kotlin-worker-prototype/', [System.StringComparison]::OrdinalIgnoreCase)) { $impact.kotlin = $true; continue }
        if ($path.StartsWith('tools/python-worker-prototype/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('tools/python-worker-harness/', [System.StringComparison]::OrdinalIgnoreCase)) { $impact.python = $true; continue }
        if ($path.StartsWith('benchmarks/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.performance = $true
            continue
        }
        if ($path.StartsWith('sources/Aegis.App.WPF/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('tests/Aegis.Wpf.Tests/', [System.StringComparison]::OrdinalIgnoreCase)) { $impact.wpf = $true; continue }
        if ($path.StartsWith('sources/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            if ($path.StartsWith('sources/Aegis.Architecture/', [System.StringComparison]::OrdinalIgnoreCase)) {
                $impact.python = $true; $impact.performance = $true
                if ($path -match '^sources/Aegis\.Architecture/Analysis/(Detectors|Semantics)/' -or
                    $path -match '^sources/Aegis\.Architecture/Bootstrap/DependencyInjection\.cs$') {
                    $impact.java = $true; $impact.kotlin = $true
                }
            }
            if ($path.StartsWith('sources/Aegis.Shared/Architecture/Models/', [System.StringComparison]::OrdinalIgnoreCase)) {
                $impact.java = $true; $impact.kotlin = $true
            }
            continue
        }
        if ($path.StartsWith('tests/Aegis.Architecture.Tests/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.java = $true; $impact.kotlin = $true; $impact.python = $true
            continue
        }
        if ($path.StartsWith('tests/', [System.StringComparison]::OrdinalIgnoreCase)) { $impact.non_wpf = $true; continue }
        if ($path -match '(^|/)[^/]+\.(sln|slnx|csproj|props|targets|config)$') {
            foreach ($key in @('non_wpf', 'wpf', 'java', 'kotlin', 'python', 'performance')) { $impact[$key] = $true }
            continue
        }
        $unknown.Add($path)
    }

    if ($unknown.Count -gt 0) {
        foreach ($key in @('non_wpf', 'wpf', 'java', 'kotlin', 'python', 'performance')) { $impact[$key] = $true }
        $impact.summary = "Unknown paths forced full validation: $($unknown -join ', ')"
    }
    else {
        $selected = @($impact.Keys | Where-Object { $_ -ne 'summary' -and $impact[$_] })
        $impact.summary = if ($selected.Count -eq 0) { 'Documentation-only change; no code-validation gates selected.' } else { "Selected gates: $($selected -join ', ')." }
    }
    return $impact
}

function Write-GitHubOutput {
    param([Parameter(Mandatory)][System.Collections.IDictionary] $Impact)
    foreach ($key in $Impact.Keys) {
        $value = if ($Impact[$key] -is [bool]) { $Impact[$key].ToString().ToLowerInvariant() } else { [string]$Impact[$key] }
        "$key=$value" | Out-File -FilePath $env:GITHUB_OUTPUT -Encoding utf8 -Append
    }
}

if ($TestMode) { return }

$forceFull = $false
$baseSha = $null
$headSha = $env:CURRENT_SHA
switch ($env:EVENT_NAME) {
    'pull_request' { $baseSha = $env:PR_BASE_SHA; $headSha = $env:PR_HEAD_SHA }
    'push' { $forceFull = $true }
    'workflow_dispatch' {
        if ($env:DISPATCH_SCOPE -ne 'changed') { $forceFull = $true }
        else { $baseSha = git rev-parse "$headSha^"; if ($LASTEXITCODE -ne 0) { $forceFull = $true } }
    }
    default { $forceFull = $true }
}

$changedFiles = @()
if (-not $forceFull) {
    if ([string]::IsNullOrWhiteSpace($baseSha) -or [string]::IsNullOrWhiteSpace($headSha)) { $forceFull = $true }
    else {
        git cat-file -e "$baseSha^{commit}"
        if ($LASTEXITCODE -ne 0) { git fetch --no-tags origin $baseSha; if ($LASTEXITCODE -ne 0) { $forceFull = $true } }
        git cat-file -e "$headSha^{commit}"
        if ($LASTEXITCODE -ne 0) { git fetch --no-tags origin $headSha; if ($LASTEXITCODE -ne 0) { $forceFull = $true } }
        if (-not $forceFull) {
            $changedFiles = @(git diff --name-only --no-renames "$baseSha...$headSha")
            if ($LASTEXITCODE -ne 0) { $forceFull = $true }
        }
    }
}
$impact = Get-CiImpact -ChangedFiles $changedFiles -ForceFull $forceFull
Write-Host $impact.summary
Write-GitHubOutput -Impact $impact
