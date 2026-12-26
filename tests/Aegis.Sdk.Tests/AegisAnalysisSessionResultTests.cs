using Aegis.Sdk;
using Aegis.Shared.Architecture.Enums;
using FluentAssertions;
using Xunit;

namespace Aegis.Sdk.Tests;

public sealed class AegisAnalysisSessionResultTests
{
    [Fact]
    public void Cancelled_ShouldBeDistinctFromFailed()
    {
        var result = AegisAnalysisSessionResult.Cancelled();

        result.Success.Should().BeFalse();
        result.Status.Should().Be(AegisAnalysisStatus.Cancelled);
        result.ErrorMessage.Should().Be("Analysis was cancelled.");
        result.HasReport.Should().BeFalse();
    }

    [Fact]
    public void Failed_ShouldExposeFailedStatus()
    {
        var result = AegisAnalysisSessionResult.Failed("Failure");

        result.Success.Should().BeFalse();
        result.Status.Should().Be(AegisAnalysisStatus.Failed);
    }
}
