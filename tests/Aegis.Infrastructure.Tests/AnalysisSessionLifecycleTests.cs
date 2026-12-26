using Aegis.Infrastructure.Data;
using Aegis.Infrastructure.Persistence;
using Aegis.Shared.Architecture.Enums;
using FluentAssertions;
using Xunit;

namespace Aegis.Infrastructure.Tests;

public sealed class AnalysisSessionLifecycleTests
{
    [Fact]
    public void New_report_entity_starts_in_running_state()
    {
        var report = new ReportEntity();
        report.Status.Should().Be(AnalysisSessionStatus.Running);
        report.CompletedAt.Should().BeNull();
        report.FailureMessage.Should().BeNull();
    }

    [Theory]
    [InlineData(AnalysisSessionStatus.Completed)]
    [InlineData(AnalysisSessionStatus.Failed)]
    [InlineData(AnalysisSessionStatus.Cancelled)]
    [InlineData(AnalysisSessionStatus.Interrupted)]
    public void Terminal_statuses_are_reachable_from_running(AnalysisSessionStatus terminalStatus)
    {
        AnalysisSessionStatusRules.IsTerminal(terminalStatus).Should().BeTrue();
        AnalysisSessionStatusRules.CanTransition(AnalysisSessionStatus.Running, terminalStatus).Should().BeTrue();
    }

    [Theory]
    [InlineData(AnalysisSessionStatus.LegacyUnknown)]
    [InlineData(AnalysisSessionStatus.Completed)]
    [InlineData(AnalysisSessionStatus.Failed)]
    [InlineData(AnalysisSessionStatus.Cancelled)]
    [InlineData(AnalysisSessionStatus.Interrupted)]
    public void Terminal_or_legacy_sessions_cannot_transition_again(AnalysisSessionStatus currentStatus)
    {
        AnalysisSessionStatusRules.CanTransition(currentStatus, AnalysisSessionStatus.Failed).Should().BeFalse();
    }

    [Fact]
    public void Running_is_not_terminal()
    {
        AnalysisSessionStatusRules.IsTerminal(AnalysisSessionStatus.Running).Should().BeFalse();
    }
}
