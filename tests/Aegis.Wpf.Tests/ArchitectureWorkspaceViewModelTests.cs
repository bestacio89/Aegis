using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class ArchitectureWorkspaceViewModelTests
{
    [Fact]
    public void Constructor_GroupsEveryViewIntoSixPrimarySections()
    {
        var workspace = CreateWorkspace();

        workspace.Sections.Should().HaveCount(6);
        workspace.Sections.Select(section => section.Name)
            .Should().Equal("System", "Assessment", "Classification", "Dependencies", "Governance", "Reports");

        workspace.Tabs.Select(tab => tab.Name)
            .Should().Equal(
                "System Overview",
                "System Topology",
                "Overview",
                "Business View",
                "Services View",
                "Dependency Graph",
                "Relationship Ledger",
                "Unprojected Evidence",
                "Sections",
                "Layers",
                "Rules & Metrics",
                "Findings",
                "Reports");

        workspace.Sections.Sum(section => section.Tabs.Count)
            .Should().Be(workspace.Tabs.Count);
    }

    [Fact]
    public void SystemOverviewAndTopology_ShareOneProjectionInstance()
    {
        var workspace = CreateWorkspace();
        var overview = workspace.Tabs.Single(tab => tab.Name == "System Overview")
            .ViewModel.Should().BeOfType<SystemOverviewViewModel>().Subject;
        var topology = workspace.Tabs.Single(tab => tab.Name == "System Topology")
            .ViewModel.Should().BeOfType<SystemTopologyViewModel>().Subject;

        overview.Landscape.Should().BeSameAs(topology.Landscape);
    }

    [Fact]
    public void Constructor_SelectsSystemOverviewAsTheInitialDestination()
    {
        var workspace = CreateWorkspace();

        workspace.SelectedSection.Should().BeSameAs(workspace.Sections[0]);
        workspace.SelectedTab.Should().BeSameAs(workspace.Sections[0].Tabs[0]);
        workspace.ActiveContent.Should().BeSameAs(workspace.SelectedTab!.ViewModel);
        workspace.SectionViewCount.Should().Be(2);
    }

    [Theory]
    [InlineData("System Overview", "System")]
    [InlineData("System Topology", "System")]
    [InlineData("Business View", "Classification")]
    [InlineData("Services View", "Classification")]
    [InlineData("Relationship Ledger", "Dependencies")]
    [InlineData("Unprojected Evidence", "Dependencies")]
    public void SelectTab_SelectsOwningSectionAndUpdatesActiveContent(string tabName, string sectionName)
    {
        var workspace = CreateWorkspace();

        workspace.SelectTab(tabName);

        workspace.SelectedSection!.Name.Should().Be(sectionName);
        workspace.SelectedTab!.Name.Should().Be(tabName);
        workspace.ActiveContent.Should().BeSameAs(workspace.SelectedTab.ViewModel);
    }

    [Fact]
    public void SelectTab_PreservesEachSectionsLastSelectedView()
    {
        var workspace = CreateWorkspace();

        workspace.SelectTab("Relationship Ledger");
        workspace.SelectTab("Findings");
        workspace.SelectedTab!.Name.Should().Be("Findings");

        workspace.SelectedSection = workspace.Sections.Single(section => section.Name == "Dependencies");
        workspace.SelectedTab!.Name.Should().Be("Relationship Ledger");
    }

    [Theory]
    [InlineData("System Landscape", "System Overview", "System")]
    [InlineData("Rules", "Rules & Metrics", "Governance")]
    [InlineData("Rules & Findings", "Rules & Metrics", "Governance")]
    [InlineData("rules & metrics", "Rules & Metrics", "Governance")]
    public void SelectTab_ResolvesHistoricalAliases(
        string requestedName,
        string expectedName,
        string expectedSection)
    {
        var workspace = CreateWorkspace();
        workspace.SelectTab(requestedName);
        workspace.SelectedTab!.Name.Should().Be(expectedName);
        workspace.SelectedSection!.Name.Should().Be(expectedSection);
    }

    [Fact]
    public void SelectTab_IgnoresUnknownOrBlankNamesWithoutChangingSelection()
    {
        var workspace = CreateWorkspace();
        var initialSection = workspace.SelectedSection;
        var initialTab = workspace.SelectedTab;
        var initialContent = workspace.ActiveContent;

        workspace.SelectTab("does not exist");
        workspace.SelectTab(" ");
        workspace.SelectTab(null!);

        workspace.SelectedSection.Should().BeSameAs(initialSection);
        workspace.SelectedTab.Should().BeSameAs(initialTab);
        workspace.ActiveContent.Should().BeSameAs(initialContent);
    }

    [Fact]
    public void SelectedTab_RejectsViewsOutsideTheSelectedSection()
    {
        var workspace = CreateWorkspace();
        var currentTab = workspace.SelectedTab;
        workspace.SelectedTab = workspace.Tabs.Single(tab => tab.Name == "Reports");
        workspace.SelectedTab.Should().BeSameAs(currentTab);
        workspace.ActiveContent.Should().BeSameAs(currentTab!.ViewModel);
    }

    [Fact]
    public void SelectedSection_RejectsSectionsNotOwnedByTheWorkspace()
    {
        var workspace = CreateWorkspace();
        var currentSection = workspace.SelectedSection;
        var foreignSection = new ArchitectureWorkspaceSection(
            "Foreign", "!", "Not part of this workspace.",
            [new ArchitectureTab("Foreign View", "!", new object())]);

        workspace.SelectedSection = foreignSection;
        workspace.SelectedSection.Should().BeSameAs(currentSection);
    }

    private static ArchitectureWorkspaceViewModel CreateWorkspace()
    {
        var builder = new ClassificationIntelligenceProjectionBuilder();
        var systemProjection = new SystemLandscapeViewModel();
        return new ArchitectureWorkspaceViewModel(
            new SystemOverviewViewModel(systemProjection),
            new SystemTopologyViewModel(systemProjection),
            new ArchitectureOverviewViewModel(),
            new DependencyGraphViewModel(),
            new RelationshipLedgerViewModel(),
            new UnprojectedEvidenceViewModel(),
            new ClassificationIntelligenceViewModel(builder, true),
            new ClassificationIntelligenceViewModel(builder, false),
            new SectionDashboardViewModel(),
            new LayerDashboardViewModel(NullLogger<LayerDashboardViewModel>.Instance),
            new RuleDashboardViewModel(NullLogger<RuleDashboardViewModel>.Instance),
            new FindingsLedgerViewModel(),
            new ReportVisualizationViewModel());
    }
}
