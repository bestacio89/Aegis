using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

public sealed class SecurityNavigationAccessibilityTests
{
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void MainWindow_ExposesSecurityAsExpandablePrimaryNavigation()
    {
        var document = LoadApplicationXaml("MainWindow.xaml");

        var workspaceButton = FindNamedElement(document, "SecurityWorkspaceButton");
        ((string?)workspaceButton.Attribute("Command"))
            .Should().Be("{Binding ShowSecurityWorkspaceCommand}");
        GetAttribute(workspaceButton, "AutomationProperties.Name")
            .Should().Be("Security workspace");

        var toggle = FindNamedElement(document, "SecurityNavigationToggle");
        ((string?)toggle.Attribute("IsChecked"))
            .Should().Be("{Binding IsSecurityNavigationExpanded, Mode=TwoWay}");
        GetAttribute(toggle, "AutomationProperties.Name")
            .Should().Be("Toggle Security destinations");
        GetAttribute(toggle, "AutomationProperties.HelpText")
            .Should().NotBeNullOrWhiteSpace();

        var destinations = FindNamedElement(document, "SecurityDestinations");
        ((string?)destinations.Attribute("ItemsSource")).Should().Be("{Binding SecurityTabs}");
        ((string?)destinations.Attribute("SelectedItem")).Should().Be("{Binding SelectedSecurityTab, Mode=TwoWay}");
        ((string?)destinations.Attribute("ItemContainerStyle"))
            .Should().Be("{StaticResource SecurityDestinationItemStyle}");
        GetAttribute(destinations, "AutomationProperties.Name")
            .Should().Be("Security destinations");
        GetAttribute(destinations, "AutomationProperties.HelpText")
            .Should().NotBeNullOrWhiteSpace();

        var templateBindings = destinations.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock")
            .Select(element => (string?)element.Attribute("Text"));
        templateBindings.Should().Contain(new[] { "{Binding Glyph}", "{Binding Name}" });

        var styles = LoadApplicationXaml("Themes/Navigation.xaml");
        var securityStyle = styles.Descendants()
            .Single(element => element.Name.LocalName == "Style"
                && (string?)element.Attribute(XamlNamespace + "Key") == "SecurityDestinationItemStyle");
        securityStyle.Descendants()
            .Where(element => element.Name.LocalName == "Setter")
            .Select(element => (string?)element.Attribute("Property"))
            .Should().Contain(new[] { "AutomationProperties.Name", "AutomationProperties.HelpText" });
    }

    [Fact]
    public void SecurityWorkspace_RetainsFourDestinationsAndSelectedContentOwnership()
    {
        var viewModel = LoadApplicationXaml("Views/Security/SecurityWorkspaceView.xaml");

        viewModel.Descendants()
            .Where(element => element.Name.LocalName is "TabControl" or "ListBox")
            .Should().BeEmpty();

        viewModel.Descendants()
            .Single(element => element.Name.LocalName == "ContentControl"
                && (string?)element.Attribute("Content") == "{Binding ActiveContent}")
            .Should().NotBeNull();

        var mainViewModel = File.ReadAllText(FindSourcePath("ViewModels/MainViewModel.cs"));
        mainViewModel.Should().Contain("public ObservableCollection<SecurityTab> SecurityTabs => _securityWorkspace.Tabs;");
        mainViewModel.Should().Contain("get => _securityWorkspace.SelectedTab;");
        mainViewModel.Should().Contain("_securityWorkspace.SelectedTab = value;");
        mainViewModel.Should().Contain("nameof(SecurityWorkspaceViewModel.SelectedTab)");
        mainViewModel.Should().Contain("ShowSecurityWorkspace();");

        var securityViewModel = File.ReadAllText(FindSourcePath("ViewModels/Security/SecurityWorkspaceViewModel.cs"));
        securityViewModel.Should().Contain("new SecurityTab(\"Overview\"");
        securityViewModel.Should().Contain("new SecurityTab(\"Domains\"");
        securityViewModel.Should().Contain("new SecurityTab(\"Findings\"");
        securityViewModel.Should().Contain("new SecurityTab(\"Live probing\"");
        securityViewModel.Should().Contain("SelectedTab = _findingsTab;");
        securityViewModel.Should().Contain("SelectedTab = Tabs[0];");
        securityViewModel.Should().Contain("public object? ActiveContent => SelectedTab?.ViewModel;");
    }

    [Fact]
    public void SecuritySidebarExpansion_IsIndependentFromArchitectureExpansion()
    {
        var mainViewModel = File.ReadAllText(FindSourcePath("ViewModels/MainViewModel.cs"));

        mainViewModel.Should().Contain("private bool _isArchitectureNavigationExpanded = true;");
        mainViewModel.Should().Contain("private bool _isSecurityNavigationExpanded = true;");
        mainViewModel.Should().Contain("public bool IsArchitectureNavigationExpanded");
        mainViewModel.Should().Contain("public bool IsSecurityNavigationExpanded");
    }

    private static XElement FindNamedElement(XDocument document, string name) =>
        document.Descendants()
            .Single(element => (string?)element.Attribute(XamlNamespace + "Name") == name);

    private static string? GetAttribute(XElement element, string localName) =>
        element.Attributes()
            .FirstOrDefault(attribute => attribute.Name.LocalName == localName)?
            .Value;

    private static XDocument LoadApplicationXaml(string relativePath) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ApplicationXaml", relativePath));

    private static string FindSourcePath(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "sources")))
            directory = directory.Parent;

        directory.Should().NotBeNull("the test repository root must be discoverable");
        return Path.Combine(directory!.FullName, "sources", "Aegis.App.WPF", relativePath);
    }
}