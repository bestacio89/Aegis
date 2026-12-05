Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../.github/scripts/Resolve-CiImpact.ps1') -TestMode

function Assert-GateSet {
    param([string] $Name, [string[]] $Files, [string[]] $Expected)
    $impact = Get-CiImpact -ChangedFiles $Files -ForceFull:$false
    $actual = @($impact.Keys | Where-Object { $_ -ne 'summary' -and $impact[$_] } | Sort-Object)
    $expectedSorted = @($Expected | Sort-Object)
    if (($actual -join ',') -ne ($expectedSorted -join ',')) {
        throw "$Name expected [$($expectedSorted -join ',')] but received [$($actual -join ',')]."
    }
}

Assert-GateSet 'Classification implementation' @('sources/Aegis.Architecture/Analysis/Classification/ArchitecturalComponentClassifier.cs') @('non_wpf','wpf')
Assert-GateSet 'Classification taxonomy' @('sources/Aegis.Architecture/Analysis/Classification/ArchitecturalRoleTaxonomy.cs') @('non_wpf','wpf')
Assert-GateSet 'Architecture evaluator implementation' @('sources/Aegis.Architecture/Evaluators/Naming/NamingEvaluator.cs') @('non_wpf','wpf')
Assert-GateSet 'Generic architecture semantics' @('sources/Aegis.Architecture/Analysis/Semantics/CSharpSemanticAnalysisAdapter.cs') @('non_wpf','wpf')
Assert-GateSet 'Java semantic adapter' @('sources/Aegis.Architecture/Analysis/Semantics/JavaSemanticAnalysisAdapter.cs') @('java','non_wpf','wpf')
Assert-GateSet 'JavaScript adapter is not Java worker' @('sources/Aegis.Architecture/Analysis/Semantics/JavaScriptSemanticAnalysisAdapter.cs') @('non_wpf','wpf')
Assert-GateSet 'Kotlin semantic adapter' @('sources/Aegis.Architecture/Analysis/Semantics/KotlinSemanticAnalysisAdapter.cs') @('kotlin','non_wpf','wpf')
Assert-GateSet 'Python semantic adapter' @('sources/Aegis.Architecture/Analysis/Semantics/PythonSemanticAnalysisAdapter.cs') @('non_wpf','python','wpf')
Assert-GateSet 'Shared semantic contract' @('sources/Aegis.Shared/Architecture/Models/SemanticAnalysisRequest.cs') @('java','kotlin','non_wpf','python','wpf')
Assert-GateSet 'Classification shared model' @('sources/Aegis.Shared/Architecture/Models/ArchitecturalClassificationEvidenceRegistry.cs') @('non_wpf','wpf')
Assert-GateSet 'Shared semantic enum' @('sources/Aegis.Shared/Architecture/Enums/SemanticAnalysisStatus.cs') @('java','kotlin','non_wpf','python','wpf')
Assert-GateSet 'Gradle detector affects both JVM workers' @('sources/Aegis.Architecture/Analysis/Detectors/GradleBuildModelResolver.cs') @('java','kotlin','non_wpf','wpf')
Assert-GateSet 'Maven detector affects Java worker' @('sources/Aegis.Architecture/Analysis/Detectors/MavenProjectModelResolver.cs') @('java','non_wpf','wpf')
Assert-GateSet 'Generic semantic coordinator affects all workers' @('sources/Aegis.Architecture/Analysis/Semantics/SemanticAnalysisCoordinator.cs') @('java','kotlin','non_wpf','python','wpf')
Assert-GateSet 'Java semantic test' @('tests/Aegis.Architecture.Tests/JavaSemanticAnalysisEndToEndTests.cs') @('java','non_wpf')
Assert-GateSet 'Kotlin semantic test' @('tests/Aegis.Architecture.Tests/KotlinSemanticAnalysisEndToEndTests.cs') @('kotlin','non_wpf')
Assert-GateSet 'Python worker test' @('tests/Aegis.Architecture.Tests/PythonWorkerClientTests.cs') @('non_wpf','python')
Assert-GateSet 'Generic architecture test' @('tests/Aegis.Architecture.Tests/ArchitecturalRoleTaxonomyTests.cs') @('non_wpf')
Assert-GateSet 'Shared project test' @('tests/Aegis.Shared.Tests/ContractTests.cs') @('non_wpf')
Assert-GateSet 'Java worker-only' @('tools/java-worker-prototype/src/Worker.java') @('java','wpf')
Assert-GateSet 'Kotlin worker-only' @('tools/kotlin-worker-prototype/src/Worker.kt') @('kotlin','wpf')
Assert-GateSet 'Python worker-only' @('tools/python-worker-prototype/worker.py') @('python')
Assert-GateSet 'Python lifecycle harness' @('tools/python-worker-harness/Program.cs') @('python')
Assert-GateSet 'WPF-only' @('sources/Aegis.App.WPF/View.xaml') @('wpf')
Assert-GateSet 'Installer-only' @('sources/Aegis.Installer/Installer.cs') @('non_wpf')
Assert-GateSet 'Shared JVM packaging' @('.github/actions/package-java-worker/action.yml') @('java','kotlin','wpf')
Assert-GateSet 'Benchmark project' @('benchmarks/Aegis.Architecture.Benchmarks/Program.cs') @('non_wpf','performance')
Assert-GateSet 'Projection hot path' @('sources/Aegis.Architecture/Analysis/Projection/UnifiedArchitectureGraphProjector.cs') @('non_wpf','performance','wpf')
Assert-GateSet 'Discovery hot path' @('sources/Aegis.Architecture/Analysis/ProjectArchitectureContextDetector.cs') @('non_wpf','performance','wpf')
Assert-GateSet 'Documentation-only' @('docs/architecture/CI-TOPOLOGY-AND-CHANGE-IMPACT.md') @()
Assert-GateSet 'Unknown-path fallback' @('new-root-folder/file.xyz') @('java','kotlin','non_wpf','performance','python','wpf')
Assert-GateSet 'Workflow change fallback' @('.github/workflows/aegis-ci.yml') @('java','kotlin','non_wpf','performance','python','wpf')

$empty = Get-CiImpact -ChangedFiles @() -ForceFull:$false
if (@($empty.Keys | Where-Object { $_ -ne 'summary' -and -not $empty[$_] }).Count -ne 0) {
    throw 'Empty diff did not select full validation.'
}
$full = Get-CiImpact -ChangedFiles @('docs/readme.md') -ForceFull:$true
if (@($full.Keys | Where-Object { $_ -ne 'summary' -and -not $full[$_] }).Count -ne 0) {
    throw 'Full validation did not select every gate.'
}
Write-Host 'All CI change-impact resolver tests passed.'
