[CmdletBinding()]
param([switch] $TestMode)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:AllGateNames = @('non_wpf', 'wpf', 'java', 'kotlin', 'python', 'performance')

function Enable-FullValidation {
    param([Parameter(Mandatory)][System.Collections.IDictionary] $Impact)
    foreach ($key in $script:AllGateNames) { $Impact[$key] = $true }
}

function Enable-SemanticWorkerImpact {
    param(
        [Parameter(Mandatory)][System.Collections.IDictionary] $Impact,
        [Parameter(Mandatory)][string] $FileName
    )
    if ($FileName -match '^(JavaSemantic|JavaWorker|JavaSemanticFramework|IJavaWorker)' -or $FileName -match 'KotlinJavaInterop') { $Impact.java = $true }
    if ($FileName -match '^Kotlin|KotlinJavaInterop|^IKotlinWorker') { $Impact.kotlin = $true }
    if ($FileName -match '^Python|^IPythonWorker') { $Impact.python = $true }
    if ($FileName -match '^(Android|AarArtifactExtractor|LocalJvmClasspathResolver|IJvmClasspathResolver|Jvm|Gradle)') {
        $Impact.java = $true; $Impact.kotlin = $true
    }
    if ($FileName -match '^(ISemanticAnalysis|SemanticAnalysisCoordinator|SemanticAnalysisExecutionContext|SemanticAnalysisPipeline)') {
        $Impact.java = $true; $Impact.kotlin = $true; $Impact.python = $true
    }
}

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
        Enable-FullValidation -Impact $impact
        $impact.summary = if ($ForceFull) { 'Full validation requested by event policy.' } else { 'Changed paths unavailable; conservative full validation selected.' }
        return $impact
    }

    $unknown = [System.Collections.Generic.List[string]]::new()
    foreach ($rawPath in $ChangedFiles) {
        $path = $rawPath.Replace([char]92, [char]47)
        if ($path.StartsWith('./', [System.StringComparison]::Ordinal)) { $path = $path.Substring(2) }
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        $fileName = [System.IO.Path]::GetFileName($path)

        if ($path.StartsWith('.github/actions/package-java-worker/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.java = $true; $impact.kotlin = $true; $impact.wpf = $true
            continue
        }
        if ($path.StartsWith('.github/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path -in @('global.json', 'NuGet.Config', 'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props')) {
            Enable-FullValidation -Impact $impact
            continue
        }
        if ($path.StartsWith('docs/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path -in @('README.md', 'CHANGELOG.md', 'LICENSE')) { continue }

        if ($path.StartsWith('tools/java-worker-prototype/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.java = $true; $impact.wpf = $true
            continue
        }
        if ($path.StartsWith('tools/kotlin-worker-prototype/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.kotlin = $true; $impact.wpf = $true
            continue
        }
        if ($path.StartsWith('tools/python-worker-prototype/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('tools/python-worker-harness/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.python = $true
            continue
        }
        if ($path.StartsWith('benchmarks/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.performance = $true
            continue
        }
        if ($path.StartsWith('sources/Aegis.App.WPF/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('tests/Aegis.Wpf.Tests/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.wpf = $true
            continue
        }

        if ($path.StartsWith('sources/Aegis.Architecture/Analysis/Semantics/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            Enable-SemanticWorkerImpact -Impact $impact -FileName $fileName
            continue
        }
        if ($path.StartsWith('sources/Aegis.Architecture/Analysis/Detectors/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            if ($fileName -match 'Java|Maven|Gradle|Android') { $impact.java = $true }
            if ($fileName -match 'Kotlin|Gradle|Android') { $impact.kotlin = $true }
            continue
        }
        if ($path.StartsWith('sources/Aegis.Architecture/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            if ($fileName -in @('ProjectArchitectureContextDetector.cs', 'FileDiscoveryService.cs', 'UnifiedArchitectureGraphProjector.cs', 'ArchitectureGraphRollup.cs')) { $impact.performance = $true }
            continue
        }
        if ($path.StartsWith('sources/Aegis.Shared/Architecture/Models/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            if ($fileName -match '^(Semantic|ArchitectureComponentContext|ProjectArchitectureContext|ProjectModuleContext|ProjectSourceRoot)') {
                $impact.java = $true; $impact.kotlin = $true; $impact.python = $true
            }
            if ($fileName -match '^Gradle') { $impact.java = $true; $impact.kotlin = $true }
            if ($fileName -match '^Maven') { $impact.java = $true }
            if ($fileName -match '^KotlinMultiplatform') { $impact.kotlin = $true }
            continue
        }
        if ($path.StartsWith('sources/Aegis.Shared/Architecture/Enums/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            if ($fileName -match '^Semantic') { $impact.java = $true; $impact.kotlin = $true; $impact.python = $true }
            continue
        }

        if ($path.StartsWith('sources/Aegis.Cli/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('sources/Aegis.Infrastructure/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('sources/Aegis.Sdk/', [System.StringComparison]::OrdinalIgnoreCase) -or
            $path.StartsWith('sources/Aegis.Security/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            continue
        }
        if ($path.StartsWith('sources/Aegis.Installer/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true
            continue
        }
        if ($path.StartsWith('sources/Aegis.Shared/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true; $impact.wpf = $true
            continue
        }

        if ($path.StartsWith('tests/Aegis.Architecture.Tests/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true
            Enable-SemanticWorkerImpact -Impact $impact -FileName $fileName
            continue
        }
        if ($path.StartsWith('tests/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $impact.non_wpf = $true
            continue
        }
        if ($path -match '(^|/)[^/]+\.(sln|slnx|csproj|props|targets|config)$') {
            Enable-FullValidation -Impact $impact
            continue
        }
        $unknown.Add($path)
    }

    if ($unknown.Count -gt 0) {
        Enable-FullValidation -Impact $impact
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
