using System;
using System.IO;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

public sealed class AnalysisCancellationAccessibilityTests
{
    [Fact]
    public void ArchitectureToolbar_ExposesAnAccessibleCancelAnalysisCommand()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "MainWindow.xaml");
        var document = XDocument.Load(path);

        var cancelButton = document
            .Descendants()
            .SingleOrDefault(element =>
                element.Name.LocalName == "Button"
                && (string?)element.Attribute("Command") == "{Binding CancelAnalysisCommand}");

        cancelButton.Should().NotBeNull();
        (string?)cancelButton!.Attribute("Content").Should().Be("Cancel analysis");
        (string?)cancelButton.Attribute("IsEnabled").Should().Be("{Binding IsAnalysisRunning}");
        (string?)cancelButton.Attribute("AutomationProperties.Name").Should().Be("Cancel analysis");
        (string?)cancelButton.Attribute("AutomationProperties.HelpText")
            .Should().Be("Request cancellation of the active architecture analysis.");
    }
}
