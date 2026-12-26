
using Aegis.Sdk;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using Aegis.Wpf.ViewModels.Configuration;
using Aegis.Wpf.ViewModels.Security;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Aegis.Wpf.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly RelayCommand _cancelAnalysisCommand;
    private CancellationTokenSource? _analysisCancellation;
    private readonly IServiceScopeFactory _scopeFactory;

    private readonly ArchitectureOverviewViewModel _architectureOverview;
    private readonly ArchitectureGraphViewOptions _architectureGraphOptions = new();
    private readonly DependencyGraphViewModel _dependencyGraph;
    private readonly SystemLandscapeViewModel _systemLandscape;
    private readonly SystemTopologyViewModel _systemTopology;
    private readonly ClassificationIntelligenceViewModel _businessView;
    private readonly ClassificationIntelligenceViewModel _servicesView;
    private readonly RelationshipLedgerViewModel _relationshipLedger;
    private readonly UnprojectedEvidenceViewModel _unprojectedEvidence;
    private readonly SectionDashboardViewModel _sectionDashboard;
    private readonly LayerDashboardViewModel _layerDashboard;
    private readonly RuleDashboardViewModel _ruleDashboard;
    private readonly FindingsLedgerViewModel _findingsLedger;
    private readonly ReportVisualizationViewModel _reportVisualization;
    private readonly SecurityWorkspaceViewModel _securityWorkspace;
    private readonly ConfigurationWorkspaceViewModel _configurationWorkspace;
    private readonly ArchitectureWorkspaceViewModel _architectureWorkspace;

    private AegisArchitectureReport? _currentReport;
    private ProjectArchitectureContext? _currentContext;

    private string _repositoryPath = string.Empty;
    private double _analysisProgress;
    private string _analysisStage = "Idle";
    private object? _activeWorkspaceViewModel;
    private string? _selectedWorkspace;
    private string _selectedExportFormat = "pdf";
    private bool _isArchitectureNavigationExpanded = true;
    private bool _isSecurityNavigationExpanded = true;
    private bool _isAnalysisRunning;
    private bool _isAnalysisCancelling;

    public MainViewModel(
        IServiceScopeFactory scopeFactory,
        ArchitectureOverviewViewModel architectureOverview,
        SectionDashboardViewModel sectionDashboard,
        LayerDashboardViewModel layerDashboard,
        RuleDashboardViewModel ruleDashboard,
        ReportVisualizationViewModel reportVisualization,
        SecurityWorkspaceViewModel securityWorkspace,
        ConfigurationWorkspaceViewModel configurationWorkspace)
    {
        _scopeFactory = scopeFactory;
        _cancelAnalysisCommand = new RelayCommand(
            ExecuteCancelAnalysis,
            () => IsAnalysisRunning && !IsAnalysisCancelling);

        _dependencyGraph = new DependencyGraphViewModel(_architectureGraphOptions);
        _systemLandscape = new SystemLandscapeViewModel(_architectureGraphOptions);
        _systemTopology = new SystemTopologyViewModel(_systemLandscape);
        var classificationProjectionBuilder = new ClassificationIntelligenceProjectionBuilder();
        _businessView = new ClassificationIntelligenceViewModel(classificationProjectionBuilder, businessView: true);
        _servicesView = new ClassificationIntelligenceViewModel(classificationProjectionBuilder, businessView: false);
        _relationshipLedger = new RelationshipLedgerViewModel(_architectureGraphOptions);
        _unprojectedEvidence = new UnprojectedEvidenceViewModel();
        _architectureOverview = architectureOverview;
        _sectionDashboard = sectionDashboard;
        _layerDashboard = layerDashboard;
        _ruleDashboard = ruleDashboard;
        _findingsLedger = new FindingsLedgerViewModel();
        _reportVisualization = reportVisualization;
        _securityWorkspace = securityWorkspace;
        _configurationWorkspace = configurationWorkspace;

        _architectureWorkspace = new ArchitectureWorkspaceViewModel(
            new SystemOverviewViewModel(_systemLandscape),
            _systemTopology,
            _architectureOverview,
            _dependencyGraph,
            _relationshipLedger,
            _unprojectedEvidence,
            _businessView,
            _servicesView,
            _sectionDashboard,
            _layerDashboard,
            _ruleDashboard,
            _findingsLedger,
            _reportVisualization);
        _architectureWorkspace.PropertyChanged += HandleArchitectureWorkspacePropertyChanged;
        _securityWorkspace.PropertyChanged += HandleSecurityWorkspacePropertyChanged;

        SelectRepositoryCommand =
            new RelayCommand(ExecuteSelectRepository);

        RunAnalysisCommand =
            new AsyncRelayCommand(ExecuteRunAnalysisAsync);

        ExportResultsCommand =
            new AsyncRelayCommand(ExecuteExportAsync);

        ClearLogsCommand =
            new RelayCommand(ClearLogs);

        ShowArchitectureWorkspaceCommand =
            new RelayCommand(ShowArchitectureWorkspace);

        ShowSecurityWorkspaceCommand =
            new RelayCommand(ShowSecurityWorkspace);

        ShowConfigurationWorkspaceCommand =
            new RelayCommand(() =>
                ShowWorkspace(_configurationWorkspace, "Configuration"));

        // Retained for compatibility with existing bindings.
        ShowSectionWorkspaceCommand =
            new RelayCommand(() => ShowArchitectureTab("Sections"));

        ShowLayerWorkspaceCommand =
            new RelayCommand(() => ShowArchitectureTab("Layers"));

        ShowRuleWorkspaceCommand =
            new RelayCommand(() => ShowArchitectureTab("Rules"));

        ShowReportVisualizationCommand =
            new RelayCommand(() => ShowArchitectureTab("Reports"));

        using (var scope = _scopeFactory.CreateScope())
        {
            var runner = scope.ServiceProvider
                .GetRequiredService<AegisArchitectureAnalysisRunner>();

            foreach (var format in runner.AvailableExportFormats)
            {
                ExportFormats.Add(format);
            }
        }

        // Start in the Architecture workspace.
        ShowArchitectureWorkspace();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string RepositoryPath
    {
        get => _repositoryPath;
        set => SetField(ref _repositoryPath, value);
    }

    public double AnalysisProgress
    {
        get => _analysisProgress;
        set => SetField(ref _analysisProgress, value);
    }

    public string AnalysisStage
    {
        get => _analysisStage;
        set => SetField(ref _analysisStage, value);
    }

    public bool IsAnalysisRunning
    {
        get => _isAnalysisRunning;
        private set
        {
            if (SetField(ref _isAnalysisRunning, value))
            {
                _cancelAnalysisCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsAnalysisCancelling
    {
        get => _isAnalysisCancelling;
        private set
        {
            if (SetField(ref _isAnalysisCancelling, value))
            {
                _cancelAnalysisCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public object? ActiveWorkspaceViewModel
    {
        get => _activeWorkspaceViewModel;
        set => SetField(ref _activeWorkspaceViewModel, value);
    }

    public string? SelectedWorkspace
    {
        get => _selectedWorkspace;
        set => SetField(ref _selectedWorkspace, value);
    }

    public ObservableCollection<ArchitectureTab> ArchitectureTabs => _architectureWorkspace.Tabs;

    public ArchitectureTab? SelectedArchitectureTab
    {
        get => _architectureWorkspace.SelectedTab;
        set
        {
            if (value is null || ReferenceEquals(_architectureWorkspace.SelectedTab, value))
            {
                return;
            }

            if (_architectureWorkspace.SelectTabByIdentity(value))
            {
                ShowArchitectureWorkspace();
            }
        }
    }

    public bool IsArchitectureNavigationExpanded
    {
        get => _isArchitectureNavigationExpanded;
        set => SetField(ref _isArchitectureNavigationExpanded, value);
    }

    public ObservableCollection<SecurityTab> SecurityTabs => _securityWorkspace.Tabs;

    public SecurityTab? SelectedSecurityTab
    {
        get => _securityWorkspace.SelectedTab;
        set
        {
            if (value is null || ReferenceEquals(_securityWorkspace.SelectedTab, value))
            {
                return;
            }

            if (!_securityWorkspace.Tabs.Contains(value))
            {
                return;
            }

            _securityWorkspace.SelectedTab = value;
            ShowSecurityWorkspace();
        }
    }

    public bool IsSecurityNavigationExpanded
    {
        get => _isSecurityNavigationExpanded;
        set => SetField(ref _isSecurityNavigationExpanded, value);
    }

    public string SelectedExportFormat
    {
        get => _selectedExportFormat;
        set => SetField(ref _selectedExportFormat, value);
    }

    public ObservableCollection<string> Logs { get; } = new();

    public ObservableCollection<string> ExportFormats { get; } = new();

    public ICommand ShowArchitectureWorkspaceCommand { get; }

    public ICommand ShowSecurityWorkspaceCommand { get; }

    public ICommand ShowConfigurationWorkspaceCommand { get; }

    public ICommand SelectRepositoryCommand { get; }

    public ICommand RunAnalysisCommand { get; }

    public ICommand CancelAnalysisCommand => _cancelAnalysisCommand;

    public ICommand ExportResultsCommand { get; }

    public ICommand ClearLogsCommand { get; }

    // Compatibility commands: these now open Architecture and select a tab.
    public ICommand ShowSectionWorkspaceCommand { get; }

    public ICommand ShowLayerWorkspaceCommand { get; }

    public ICommand ShowRuleWorkspaceCommand { get; }

    public ICommand ShowReportVisualizationCommand { get; }

    private void HandleArchitectureWorkspacePropertyChanged(
        object? sender,
        PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ArchitectureWorkspaceViewModel.SelectedTab))
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(SelectedArchitectureTab)));
        }
    }

    private void HandleSecurityWorkspacePropertyChanged(
        object? sender,
        PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(SecurityWorkspaceViewModel.SelectedTab))
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(SelectedSecurityTab)));
        }
    }

    private void ShowArchitectureWorkspace()
    {
        ShowWorkspace(_architectureWorkspace, "Architecture");
    }

    private void ShowSecurityWorkspace()
    {
        ShowWorkspace(_securityWorkspace, "Security");
    }

    private void ShowArchitectureTab(string tabName)
    {
        _architectureWorkspace.SelectTab(tabName);
        ShowArchitectureWorkspace();
    }

    private void ShowWorkspace(object workspace, string name)
    {
        ActiveWorkspaceViewModel = workspace;
        SelectedWorkspace = name;
    }

    private void ExecuteSelectRepository()
    {
        var userProfile = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile);

        var defaultRepos = Path.Combine(
            userProfile,
            "Source",
            "Repos");

        var dialog = new OpenFolderDialog
        {
            Title = "Select Architecture Repository Root",
            InitialDirectory = Directory.Exists(defaultRepos)
                ? defaultRepos
                : userProfile
        };

        if (dialog.ShowDialog() != true)
            return;

        RepositoryPath = dialog.FolderName;

        Logs.Add($"[INFO] Repository selected: {RepositoryPath}");
    }

    private async Task ExecuteRunAnalysisAsync()
    {
        if (string.IsNullOrWhiteSpace(RepositoryPath) ||
            !Directory.Exists(RepositoryPath))
        {
            Logs.Add("[WARN] Select an existing repository directory first.");
            return;
        }

        if (!await _syncLock.WaitAsync(0))
        {
            Logs.Add("[WARN] Analysis already running.");
            return;
        }

        var cancellationSource = new CancellationTokenSource();
        _analysisCancellation = cancellationSource;
        IsAnalysisRunning = true;
        IsAnalysisCancelling = false;

        try
        {
            Logs.Add("[EXEC] Starting Aegis architecture analysis...");

            AnalysisProgress = 0;
            AnalysisStage = "Preparing analysis";

            // Progress<T> captures the WPF synchronization context, allowing the
            // runner to report real pipeline progress without cross-thread UI updates.
            var progress = new Progress<AnalysisProgressInfo>(update =>
            {
                AnalysisProgress = Math.Clamp(update.Percent, 0d, 100d);
                AnalysisStage = string.IsNullOrWhiteSpace(update.Detail)
                    ? update.Stage
                    : $"{update.Stage}: {update.Detail}";
            });

            await using var scope = _scopeFactory.CreateAsyncScope();
            var runner = scope.ServiceProvider
                .GetRequiredService<AegisArchitectureAnalysisRunner>();

            // Context discovery contains synchronous filesystem work. Start the runner
            // away from the WPF dispatcher so the Cancel command remains responsive.
            // Progress<T> retains the dispatcher captured above for safe UI updates.
            var result = await Task.Run(
                () => runner.RunSessionAsync(
                    RepositoryPath,
                    policyPath: null,
                    token: cancellationSource.Token,
                    progress: progress),
                CancellationToken.None);

            if (result.Status == Aegis.Shared.Architecture.Enums.AegisAnalysisStatus.Cancelled)
            {
                AnalysisStage = "Cancelled";
                Logs.Add("[INFO] Analysis cancelled by user.");
                return;
            }

            if (!result.Success)
            {
                AnalysisStage = "Failed";
                Logs.Add($"[ERROR] Analysis failed: {result.ErrorMessage}");
                return;
            }

            _currentReport = result.Report;
            _currentContext = result.Context;

            RefreshDashboards(_currentReport, _currentContext);

            AnalysisProgress = 100;
            AnalysisStage = "Complete";

            Logs.Add("[SUCCESS] Analysis completed.");
        }
        catch (Exception ex)
        {
            AnalysisStage = "Failed";
            Logs.Add($"[FATAL] {ex.Message}");
        }
        finally
        {
            _analysisCancellation = null;
            cancellationSource.Dispose();
            IsAnalysisCancelling = false;
            IsAnalysisRunning = false;
            _syncLock.Release();
        }
    }

    private void ExecuteCancelAnalysis()
    {
        var cancellationSource = _analysisCancellation;

        if (!IsAnalysisRunning || IsAnalysisCancelling || cancellationSource is null)
        {
            return;
        }

        IsAnalysisCancelling = true;
        AnalysisStage = "Cancelling analysis...";
        Logs.Add("[INFO] Cancellation requested; waiting for analysis workers to stop.");
        cancellationSource.Cancel();
    }

    private void RefreshDashboards(
        AegisArchitectureReport report,
        ProjectArchitectureContext context)
    {
        _architectureOverview.Update(report, context);
        _systemLandscape.Update(context);
        _systemTopology.RefreshProjection();
        _dependencyGraph.Update(context);
        _relationshipLedger.Update(context);
        _unprojectedEvidence.Update(context);
        _businessView.Update(context);
        _servicesView.Update(context);
        _layerDashboard.Update(report);
        _sectionDashboard.Update(report);
        _ruleDashboard.Update(report);
        _findingsLedger.Update(report);
        _reportVisualization.Update(report, context);
    }

    private async Task ExecuteExportAsync()
    {
        if (_currentReport is null || _currentContext is null)
        {
            Logs.Add("[WARN] No report available.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export Aegis Report",
            FileName =
                $"AegisReport_{_currentReport.ProjectName}_{DateTime.UtcNow:yyyyMMdd_HHmmss}",
            Filter =
                $"{SelectedExportFormat.ToUpperInvariant()} file|*.{SelectedExportFormat}"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            Logs.Add($"[EXEC] Exporting report -> {dialog.FileName}");

            await using var scope = _scopeFactory.CreateAsyncScope();
            var runner = scope.ServiceProvider
                .GetRequiredService<AegisArchitectureAnalysisRunner>();

            await runner.ExportReportAsync(
                _currentReport,
                _currentContext,
                SelectedExportFormat,
                dialog.FileName);

            Logs.Add("[SUCCESS] Export completed.");
        }
        catch (Exception ex)
        {
            Logs.Add($"[EXPORT ERROR] {ex.Message}");
        }
    }

    private void ClearLogs()
    {
        Logs.Clear();
    }

    private bool SetField<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;

        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));

        return true;
    }
}
