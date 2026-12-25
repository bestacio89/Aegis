using System.IO;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

public sealed class ArchitectureNavigationAccessibilityTests
{
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void MainWindow_ExposesArchitectureViewsAsExpandablePrimaryNavigation()
    {
        var document = LoadApplicationXaml("MainWindow.xaml");

        var architectureButton = FindNamedElement(document, "ArchitectureWorkspaceButton");
        architectureButton.Name.LocalName.Should().Be("Button");
        ((string?)architectureButton.Attribute("Command")).Should()
            .Be("{Binding ShowArchitectureWorkspaceCommand}");

        var expansionToggle = FindNamedElement(document, "ArchitectureNavigationToggle");
        expansionToggle.Name.LocalName.Should().Be("ToggleButton");
        ((string?)expansionToggle.Attribute("IsChecked")).Should()
            .Be("{Binding IsArchitectureNavigationExpanded, Mode=TwoWay}");
        GetAttribute(expansionToggle, "AutomationProperties.Name").Should()
            .Be("Toggle Architecture destinations");
        GetAttribute(expansionToggle, "AutomationProperties.HelpText").Should()
            .NotBeNullOrWhiteSpace();

        var destinations = FindNamedElement(document, "ArchitectureDestinations");
        destinations.Name.LocalName.Should().Be("ListBox");
        ((string?)destinations.Attribute("ItemsSource")).Should().Be("{Binding ArchitectureTabs}");
        ((string?)destinations.Attribute("SelectedItem")).Should()
            .Be("{Binding SelectedArchitectureTab, Mode=TwoWay}");
        ((string?)destinations.Attribute("ItemContainerStyle")).Should()
            .Be("{StaticResource ArchitectureDestinationItemStyle}");
        GetAttribute(destinations, "AutomationProperties.Name").Should()
            .Be("Architecture destinations");
        GetAttribute(destinations, "AutomationProperties.HelpText").Should()
            .NotBeNullOrWhiteSpace();
        ((string?)destinations.Attribute(XamlNamespace + "Name")).Should()
            .Be("ArchitectureDestinations");

        var itemTemplate = destinations.Elements()
            .Single(element => element.Name.LocalName == "ListBox.ItemTemplate")
            .Descendants()
            .Single(element => element.Name.LocalName == "DataTemplate");

        itemTemplate.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock")
            .Select(element => (string?)element.Attribute("Text"))
            .Should()
            .Contain(new[] { "{Binding Glyph}", "{Binding Name}" });

        var navigationResources = LoadApplicationXaml("Themes/Navigation.xaml");
        var itemStyle = navigationResources.Descendants()
            .Single(element => element.Name.LocalName == "Style"
                && (string?)element.Attribute(XamlNamespace + "Key") == "ArchitectureDestinationItemStyle");

        itemStyle.Descendants()
            .Where(element => element.Name.LocalName == "Trigger")
            .Select(element => (string?)element.Attribute("Property"))
            .Should()
            .Contain(new[] { "IsSelected", "IsMouseOver", "IsKeyboardFocusWithin", "IsEnabled" });

        var applicationButtons = document.Descendants()
            .Where(element => element.Name.LocalName == "Button")
            .Select(element => (string?)element.Attribute("Content"))
            .ToArray();

        applicationButtons.Should().Contain(new[] { "Security", "Configuration" });
    }

    [Fact]
    public void ArchitectureWorkspaceView_ContainsNoDuplicateNavigationControls()
    {
        var document = LoadApplicationXaml("Views/Architecture/ArchitectureWorkspaceView.xaml");

        document.Descendants()
            .Where(element => element.Name.LocalName is "ListBox" or "ComboBox")
            .Should()
            .BeEmpty("architecture destinations are owned by the application sidebar");

        document.Descendants()
            .Single(element => element.Name.LocalName == "TextBlock"
                && (string?)element.Attribute("Text") == "{Binding SelectedTab.Name}")
            .Should()
            .NotBeNull();

        document.Descendants()
            .Single(element => element.Name.LocalName == "ContentControl"
                && (string?)element.Attribute("Content") == "{Binding ActiveContent}")
            .Should()
            .NotBeNull();
    }

    private static XElement FindNamedElement(XDocument document, string name) =>
        document.Descendants()
            .Single(element => (string?)element.Attribute(XamlNamespace + "Name") == name);

    private static string? GetAttribute(XElement element, string localName) =>
        element.Attributes()
            .FirstOrDefault(attribute => attribute.Name.LocalName == localName)?
            .Value;

    private static XDocument LoadApplicationXaml(string relativePath) =>
        XDocument.Load(Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            relativePath));
}
