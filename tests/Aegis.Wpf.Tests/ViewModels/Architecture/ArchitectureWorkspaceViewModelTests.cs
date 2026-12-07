using System.Runtime.ExceptionServices;
using Aegis.Architecture.Analysis.Projection;
using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Wpf.Tests.ViewModels.Architecture;

[Collection("WPF STA")]
public sealed class ArchitectureWorkspaceViewModelTests
{
    [Fact]
    public void SelectTabByIdentity_SelectsTheOwningSectionAndActivatesTheRequestedView()
    {
        RunOnSta(() =>
        {
            var workspace = CreateWorkspace();
            var requestedTab = workspace.Tabs.Single(tab => tab.Name == "Unprojected Evidence");

            workspace.SelectTabByIdentity(requestedTab).Should().BeTrue();

            workspace.SelectedSection!.Name.Should().Be("Dependencies");
            workspace.SelectedTab.Should().BeSameAs(requestedTab);
            workspace.ActiveContent.Should().BeSameAs(requestedTab.ViewModel);
        });
    }

    [Fact]
    public void SelectTabByIdentity_PreservesTheLastSelectedViewForEachSection()
    {
        RunOnSta(() =>
        {
            var workspace = CreateWorkspace();
            var dependencies = workspace.Sections.Single(section => section.Name == "Dependencies");
            var relationshipLedger = dependencies.Tabs.Single(tab => tab.Name == "Relationship Ledger");
            var findings = workspace.Tabs.Single(tab => tab.Name == "Findings");

            workspace.SelectTabByIdentity(relationshipLedger).Should().BeTrue();
            workspace.SelectTabByIdentity(findings).Should().BeTrue();

            workspace.SelectedSection = dependencies;

            workspace.SelectedTab.Should().BeSameAs(relationshipLedger);
            workspace.ActiveContent.Should().BeSameAs(relationshipLedger.ViewModel);
        });
    }

    [Fact]
    public void SelectTabByIdentity_RejectsViewsOutsideTheWorkspaceWithoutChangingSelection()
    {
        RunOnSta(() =>
        {
            var workspace = CreateWorkspace();
            var selectedSection = workspace.SelectedSection;
            var selectedTab = workspace.SelectedTab;
            var unknownTab = new ArchitectureTab("Unknown", "?", new object());

            workspace.SelectTabByIdentity(unknownTab).Should().BeFalse();

            workspace.SelectedSection.Should().BeSameAs(selectedSection);
            workspace.SelectedTab.Should().BeSameAs(selectedTab);
        });
    }

    [Fact]
    public void NavigationInventory_ContainsThirteenUniqueDestinationsAcrossSixSections()
    {
        RunOnSta(() =>
        {
            var workspace = CreateWorkspace();

            workspace.Sections.Should().HaveCount(6);
            workspace.Tabs.Should().HaveCount(13);
            workspace.Tabs.Select(tab => tab.Name).Should().OnlyHaveUniqueItems();
            workspace.Sections.Single(section => section.Name == "System").Tabs
                .Select(tab => tab.Name).Should().Equal("System Overview", "System Topology");
        });
    }

    [Fact]
    public void ClassificationSection_ExposesBusinessAndServicesAsDistinctDestinations()
    {
        RunOnSta(() =>
        {
            var workspace = CreateWorkspace();
            var classification = workspace.Sections.Single(section => section.Name == "Classification");

            classification.Tabs.Select(tab => tab.Name)
                .Should().Equal("Business View", "Services View");
            classification.Tabs[0].ViewModel.Should().BeOfType<ClassificationIntelligenceViewModel>();
            classification.Tabs[1].ViewModel.Should().BeOfType<ClassificationIntelligenceViewModel>();
            classification.Tabs[0].ViewModel.Should().NotBeSameAs(classification.Tabs[1].ViewModel);
        });
    }

    [Fact]
    public void SelectTabByIdentity_RejectsNullTabReferences()
    {
        var workspace = CreateWorkspace();

        Action act = () => workspace.SelectTabByIdentity(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    private static ArchitectureWorkspaceViewModel CreateWorkspace()
    {
        var graphOptions = new ArchitectureGraphViewOptions();

        var systemProjection = new SystemLandscapeViewModel(graphOptions);

        return new ArchitectureWorkspaceViewModel(
            new SystemOverviewViewModel(systemProjection),
            new SystemTopologyViewModel(systemProjection),
            new ArchitectureOverviewViewModel(),
            new DependencyGraphViewModel(graphOptions),
            new RelationshipLedgerViewModel(graphOptions),
            new UnprojectedEvidenceViewModel(),
            new ClassificationIntelligenceViewModel(new ClassificationIntelligenceProjectionBuilder(), businessView: true),
            new ClassificationIntelligenceViewModel(new ClassificationIntelligenceProjectionBuilder(), businessView: false),
            new SectionDashboardViewModel(),
            new LayerDashboardViewModel(NullLogger<LayerDashboardViewModel>.Instance),
            new RuleDashboardViewModel(NullLogger<RuleDashboardViewModel>.Instance),
            new FindingsLedgerViewModel(),
            new ReportVisualizationViewModel());
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
