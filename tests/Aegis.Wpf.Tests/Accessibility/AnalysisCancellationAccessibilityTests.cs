using System;
using System.IO;
using System.Linq;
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
        ((string?)cancelButton!.Attribute("IsEnabled")).Should().Be("{Binding IsAnalysisRunning}");
        ((string?)cancelButton.Attribute("AutomationProperties.Name")).Should().Be("Cancel analysis");
        ((string?)cancelButton.Attribute("AutomationProperties.HelpText"))
            .Should().Be("Request cancellation of the active architecture analysis.");

        var style = cancelButton.Elements()
            .Single(element => element.Name.LocalName == "Button.Style")
            .Elements()
            .Single(element => element.Name.LocalName == "Style");

        style.Elements().Should().Contain(element =>
            element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "Content"
            && (string?)element.Attribute("Value") == "Cancel analysis");
        style.Elements().Should().Contain(element =>
            element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "Visibility"
            && (string?)element.Attribute("Value") == "Collapsed");

        style.Descendants().Should().Contain(element =>
            element.Name.LocalName == "DataTrigger"
            && (string?)element.Attribute("Binding") == "{Binding IsAnalysisRunning}"
            && element.Elements().Any(setter =>
                setter.Name.LocalName == "Setter"
                && (string?)setter.Attribute("Property") == "Visibility"
                && (string?)setter.Attribute("Value") == "Visible"));
        style.Descendants().Should().Contain(element =>
            element.Name.LocalName == "DataTrigger"
            && (string?)element.Attribute("Binding") == "{Binding IsAnalysisCancelling}"
            && element.Elements().Any(setter =>
                setter.Name.LocalName == "Setter"
                && (string?)setter.Attribute("Property") == "Content"
                && (string?)setter.Attribute("Value") == "Cancelling..."));
    }
}
