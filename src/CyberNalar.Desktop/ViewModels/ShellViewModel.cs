using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Pages;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Item sidebar. Modul yang belum dibangun ditandai "Fase berikutnya" dan tidak dapat diklik.</summary>
public sealed partial class NavItemViewModel(string key, string label, string icon, Type? pageType) : ViewModelBase
{
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string? _count;

    public string Key { get; } = key;
    public string Label { get; } = label;
    public string Icon { get; } = icon;
    public Type? PageType { get; } = pageType;
    public bool IsPlanned => PageType is null;
    public string? ToolTip => IsPlanned ? "Modul ini dibangun pada fase berikutnya." : null;
}

public sealed partial class ShellViewModel : ViewModelBase
{
    private readonly NavigationService _navigation;
    private readonly IWorkspaceManager _workspaces;
    private readonly IEngineHost _engine;
    private readonly IDataChangeNotifier _changes;
    private readonly IFindingQueries _findings;
    private readonly IProjectRepository _projects;
    private readonly ThemeService _theme;
    private readonly MainWindowViewModel _root;

    public ShellViewModel(NavigationService navigation, IWorkspaceManager workspaces, IEngineHost engine, IDataChangeNotifier changes, IFindingQueries findings, IProjectRepository projects,
        ThemeService theme, DialogService dialogs, DrawerService drawer, NotificationService notifications, SearchViewModel search, MainWindowViewModel root)
    {
        _navigation = navigation;
        _workspaces = workspaces;
        _engine = engine;
        _changes = changes;
        _findings = findings;
        _projects = projects;
        _theme = theme;
        _root = root;
        Dialogs = dialogs;
        Drawer = drawer;
        Notifications = notifications;
        Search = search;
        NavItems =
        [
            new("dashboard", "Ikhtisar", "grid", typeof(DashboardViewModel)),
            new("projects", "Proyek", "folder", typeof(ProjectListViewModel)),
            new("assessments", "Asesmen", "layers", typeof(AssessmentHistoryViewModel)),
            new("findings", "Temuan", "list", typeof(FindingsViewModel)),
            new("evidence", "Bukti", "file-text", typeof(EvidenceViewModel)),
            new("ai", "Analis AI", "sparkle", typeof(AiAnalystViewModel)),
            new("knowledge", "Basis Pengetahuan", "book", typeof(KnowledgeBaseViewModel)),
            new("remediation", "Remediasi", "wrench", typeof(RemediationBoardViewModel)),
            new("reports", "Laporan", "file", typeof(ReportBuilderViewModel)),
            new("settings", "Pengaturan", "sliders", typeof(PreferencesViewModel)),
        ];
        _navigation.Navigated += (_, page) => OnNavigated(page);
        _navigation.Loaded += (_, page) => OnLoaded(page);
        _engine.StateChanged += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshEngineStatus);
        _changes.Changed += (_, change) => { if (change.EntityType is "finding") { _ = RefreshCountsAsync(); } };
        _theme.Changed += (_, _) => OnPropertyChanged(nameof(ThemeToggleLabel));
    }

    public ObservableCollection<NavItemViewModel> NavItems { get; }

    public DialogService Dialogs { get; }

    public DrawerService Drawer { get; }

    public NotificationService Notifications { get; }

    public SearchViewModel Search { get; }

    [ObservableProperty]
    private PageViewModel? _currentPage;

    [ObservableProperty]
    private string _workspaceName = string.Empty;

    [ObservableProperty]
    private string _offlineLabel = "Luring";

    [ObservableProperty]
    private string _engineStatus = string.Empty;

    [ObservableProperty]
    private string _engineDetail = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EngineRunning), nameof(EngineIcon))]
    private string _engineTone = "neutral";

    public bool EngineRunning => EngineTone == "success";

    public string EngineIcon => EngineTone switch { "success" => "check-circle", "error" => "alert-triangle", _ => "cpu" };

    /// <summary>Proyek yang terakhir dibuka; ditampilkan di pengalih proyek dan breadcrumb.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveProjectLabel), nameof(Crumb))]
    private ProjectFilterOption? _activeProject;

    public ObservableCollection<ProjectFilterOption> ProjectChoices { get; } = [];

    public string ActiveProjectLabel => ActiveProject?.Name ?? "Belum dipilih";

    public string Crumb => CurrentPage is ProjectDetailViewModel ? "Proyek" : ActiveProject?.Name ?? $"Workspace {WorkspaceName}";

    public string Breadcrumb => CurrentPage?.Title ?? string.Empty;

    public bool CanGoBack => _navigation.CanGoBack;

    public string ThemeToggleLabel => _theme.IsDarkActive ? "Beralih ke tema terang" : "Beralih ke tema gelap";

    public async Task ActivateAsync()
    {
        ActiveProject = null;
        WorkspaceName = _workspaces.Current?.Name ?? string.Empty;
        OfflineLabel = _workspaces.Current?.OfflineMode == false ? "Daring" : "Luring";
        RefreshEngineStatus();
        await RefreshCountsAsync().ConfigureAwait(true);
        _navigation.Reset();
        await _navigation.NavigateAsync<DashboardViewModel>().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task NavigateAsync(NavItemViewModel? item)
    {
        if (item?.PageType is { } type)
        {
            // Halaman per proyek (AI, ikhtisar, remediasi, laporan): proyek aktif di sidebar menjadi pilihan awal.
            object? parameter = type == typeof(AiAnalystViewModel) || type == typeof(DashboardViewModel) || type == typeof(RemediationBoardViewModel)
                || type == typeof(ReportBuilderViewModel) ? ActiveProject?.Id : null;
            await _navigation.NavigateAsync(type, parameter).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task LoadProjectChoicesAsync()
    {
        var list = await _projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true);
        ProjectChoices.Clear();
        foreach (var p in list)
        {
            ProjectChoices.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
    }

    [ObservableProperty]
    private ProjectFilterOption? _selectedProjectChoice;

    partial void OnSelectedProjectChoiceChanged(ProjectFilterOption? value)
    {
        if (value?.Id is { } id)
        {
            _ = _navigation.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(id, ProjectTab.Overview));
            SelectedProjectChoice = null;
        }
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private Task ToggleThemeAsync() => _theme.ToggleAsync();

    [RelayCommand]
    private void OpenSearch() => Search.Open();

    [RelayCommand]
    private void OpenNotifications() => Drawer.Open(new NotificationCenterViewModel(Notifications, Drawer));

    [RelayCommand]
    private void CloseWorkspace()
    {
        _workspaces.Close();
        _root.ReturnToWelcome();
    }

    /// <summary>Dipanggil setelah pemulihan cadangan: muat ulang shell dari basis data baru.</summary>
    public Task RefreshAfterRestoreAsync() => ActivateAsync();

    private void OnNavigated(PageViewModel page)
    {
        CurrentPage = page;
        Drawer.Close();
        foreach (var item in NavItems)
        {
            item.IsActive = item.Key == page.NavKey;
        }
        OnPropertyChanged(nameof(Breadcrumb));
        OnPropertyChanged(nameof(CanGoBack));
        WorkspaceName = _workspaces.Current?.Name ?? string.Empty;
        OfflineLabel = _workspaces.Current?.OfflineMode == false ? "Daring" : "Luring";
    }

    private void OnLoaded(PageViewModel page)
    {
        if (page is ProjectDetailViewModel { Project: { } project })
        {
            ActiveProject = new ProjectFilterOption(project.Id, project.Name);
        }
        OnPropertyChanged(nameof(Breadcrumb));
        OnPropertyChanged(nameof(Crumb));
    }

    private async Task RefreshCountsAsync()
    {
        if (_workspaces.Current is null)
        {
            return;
        }
        var page = await _findings.ListAsync(new Application.ReadModels.FindingQuery { Limit = 1 }).ConfigureAwait(true);
        NavItems.First(n => n.Key == "findings").Count = page.Total > 0 ? page.Total.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    private void RefreshEngineStatus()
    {
        (EngineStatus, EngineDetail, EngineTone) = _engine.State switch
        {
            EngineState.Running => ("Engine lokal berjalan", $"127.0.0.1 · v{_engine.Connection?.Version}", "success"),
            EngineState.Starting => ("Engine lokal dimulai", "Menunggu handshake", "info"),
            EngineState.Failed => ("Engine lokal gagal", "Lihat log aplikasi", "error"),
            EngineState.NotConfigured => ("Engine belum dikonfigurasi", "Tidak dibutuhkan modul fase ini", "neutral"),
            _ => ("Engine lokal berhenti", "Tidak dibutuhkan modul fase ini", "neutral"),
        };
    }
}
