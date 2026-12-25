using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

public sealed class NavigationConsistencyAccessibilityTests
{
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void ApplicationResources_LoadThemeBeforeSharedNavigationStyles()
    {
        var document = LoadApplicationXaml("App.xaml");

        document.Descendants()
            .Where(element => element.Name.LocalName == "ResourceDictionary")
            .Select(element => (string?)element.Attribute("Source"))
            .Where(source => source is not null)
            .Should()
            .ContainInOrder("/Themes/AegisTheme.xaml", "/Themes/Navigation.xaml");
    }

    [Fact]
    public void SharedNavigationStyles_ExposeSelectionFocusAndAutomationMetadata()
    {
        var document = LoadApplicationXaml("Themes/Navigation.xaml");

        var workspaceButtonStyle = FindStyle(document, "NavigationButtonStyle");
        workspaceButtonStyle.Descendants()
            .Where(element => element.Name.LocalName == "Trigger")
            .Select(element => (string?)element.Attribute("Property"))
            .Should()
            .Contain(new[] { "IsMouseOver", "IsPressed", "IsKeyboardFocused", "IsEnabled" });

        foreach (var styleKey in new[]
        {
            "ArchitectureDestinationItemStyle",
            "SecurityDestinationItemStyle",
            "Configuration.DocumentItem"
        })
        {
            var style = FindStyle(document, styleKey);
            style.Descendants()
                .Where(element => element.Name.LocalName == "Setter")
                .Select(element => (string?)element.Attribute("Property"))
                .Should()
                .Contain(new[] { "AutomationProperties.Name", "AutomationProperties.HelpText" });

            if (styleKey == "SecurityDestinationItemStyle")
            {
                ((string?)style.Attribute("BasedOn"))
                    .Should().Be("{StaticResource ArchitectureDestinationItemStyle}");
                continue;
            }

            style.Descendants()
                .Where(element => element.Name.LocalName is "Trigger" or "DataTrigger")
                .Select(element => (string?)element.Attribute("Property"))
                .Should()
                .Contain("IsSelected", $"the {styleKey} style must expose a distinct selected state");

            style.Descendants()
                .Where(element => element.Name.LocalName == "Trigger")
                .Select(element => (string?)element.Attribute("Property"))
                .Should()
                .Contain("IsKeyboardFocusWithin", $"the {styleKey} style must expose keyboard focus");
        }
    }

    [Fact]
    public void ApplicationWorkspaceNavigation_ExposesAccessibleNamesAndFocusStyle()
    {
        var document = LoadApplicationXaml("MainWindow.xaml");

        foreach (var workspace in new[] { "Architecture", "Security", "Configuration" })
        {
            var button = document.Descendants()
                .Single(element => element.Name.LocalName == "Button"
                    && (string?)element.Attribute("Content") == workspace);

            GetAttribute(button, "AutomationProperties.Name")
                .Should().Be($"{workspace} workspace");
            GetAttribute(button, "AutomationProperties.HelpText")
                .Should().NotBeNullOrWhiteSpace();
            ((string?)button.Attribute("Style"))
                .Should().Be($"{{StaticResource NavigationButton.{workspace}}}");
        }
    }

    [Fact]
    public void SecurityWorkspace_UsesSelectedContentWithoutDuplicateDestinationNavigation()
    {
        var document = LoadApplicationXaml("Views/Security/SecurityWorkspaceView.xaml");

        document.Descendants()
            .Where(element => element.Name.LocalName is "TabControl" or "ListBox")
            .Should()
            .BeEmpty("Security destinations are owned by the application sidebar");

        var content = document.Descendants()
            .Single(element => element.Name.LocalName == "ContentControl"
                && (string?)element.Attribute("Content") == "{Binding ActiveContent}");

        GetAttribute(content, "AutomationProperties.Name")
            .Should().Be("Selected Security assessment content");
        GetAttribute(content, "AutomationProperties.HelpText")
            .Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void ConfigurationNavigation_RetainsDocumentSelectionAndAddsAccessibleContext()
    {
        var document = LoadApplicationXaml("Views/Configuration/ConfigurationWorkspaceView.xaml");
        var listBox = document.Descendants()
            .Single(element => element.Name.LocalName == "ListBox");

        ((string?)listBox.Attribute("ItemsSource")).Should().Be("{Binding Documents}");
        ((string?)listBox.Attribute("SelectedItem")).Should().Be("{Binding SelectedDocument, Mode=TwoWay}");
        ((string?)listBox.Attribute("ItemContainerStyle"))
            .Should().Be("{StaticResource Configuration.DocumentItem}");
        GetAttribute(listBox, "AutomationProperties.Name")
            .Should().Be("Configuration policy documents");
        GetAttribute(listBox, "AutomationProperties.HelpText")
            .Should().NotBeNullOrWhiteSpace();
    }

    private static XElement FindStyle(XDocument document, string key) =>
        document.Descendants()
            .Single(element => element.Name.LocalName == "Style"
                && (string?)element.Attribute(XamlNamespace + "Key") == key);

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
