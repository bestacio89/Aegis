Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../.github/scripts/Resolve-CiImpact.ps1') -TestMode

function Assert-GateSet {
    param([string] $Name, [string[]] $Files, [string[]] $Expected)
    $impact = Get-CiImpact -ChangedFiles $Files -ForceFull:$false
    $actual = @($impact.Keys | Where-Object { $_ -ne 'summary' -and $impact[$_] } | Sort-Object)
    $expectedSorted = @($Expected | Sort-Object)
    if (($actual -join ',') -ne ($expectedSorted -join ',')) { throw "$Name expected [$($expectedSorted -join ',')] but received [$($actual -join ',')]." }
}
Assert-GateSet 'Java worker-only' @('tools/java-worker-prototype/src/Worker.java') @('java')
Assert-GateSet 'Kotlin worker-only' @('tools/kotlin-worker-prototype/src/Worker.kt') @('kotlin')
Assert-GateSet 'Python worker-only' @('tools/python-worker-prototype/worker.py') @('python')
Assert-GateSet 'WPF-only' @('sources/Aegis.App.WPF/View.xaml') @('wpf')
Assert-GateSet 'Shared semantic contract' @('sources/Aegis.Shared/Architecture/Models/SemanticAnalysisRequest.cs') @('java','kotlin','non_wpf','wpf')
Assert-GateSet 'Architecture semantic implementation' @('sources/Aegis.Architecture/Analysis/Semantics/Adapter.cs') @('java','kotlin','non_wpf','performance','python','wpf')
Assert-GateSet 'Architecture test changes' @('tests/Aegis.Architecture.Tests/AdapterTests.cs') @('java','kotlin','non_wpf','python')
Assert-GateSet 'Shared JVM packaging' @('.github/actions/package-java-worker/action.yml') @('java','kotlin','non_wpf','wpf')
Assert-GateSet 'Benchmark changes' @('benchmarks/Aegis.Architecture.Benchmarks/Program.cs') @('non_wpf','performance')
Assert-GateSet 'Documentation-only' @('docs/architecture/CI-TOPOLOGY-AND-CHANGE-IMPACT.md') @()
Assert-GateSet 'Unknown-path fallback' @('new-root-folder/file.xyz') @('java','kotlin','non_wpf','performance','python','wpf')
$empty = Get-CiImpact -ChangedFiles @() -ForceFull:$false
if (@($empty.Keys | Where-Object { $_ -ne 'summary' -and -not $empty[$_] }).Count -ne 0) { throw 'Empty diff did not select full validation.' }
$full = Get-CiImpact -ChangedFiles @('docs/readme.md') -ForceFull:$true
if (@($full.Keys | Where-Object { $_ -ne 'summary' -and -not $full[$_] }).Count -ne 0) { throw 'Full validation did not select every gate.' }
Write-Host 'All CI change-impact resolver tests passed.'
