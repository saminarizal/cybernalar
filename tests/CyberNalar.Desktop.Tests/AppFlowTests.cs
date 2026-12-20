using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Dialogs;
using CyberNalar.Desktop.ViewModels.Pages;
using CyberNalar.Domain;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Desktop.Tests;

public class AppFlowTests
{
    [AvaloniaFact]
    public void Every_screen_and_dialog_view_model_has_a_view()
    {
        var types = PageCatalog.PageTypes.Concat([typeof(ShellViewModel), typeof(SearchViewModel), typeof(NotificationCenterViewModel),
            typeof(ConfirmDialogViewModel), typeof(PassphraseDialogViewModel), typeof(AssetDialogViewModel), typeof(AuthorizationDialogViewModel),
            typeof(ScopeRuleDialogViewModel), typeof(EvidenceDialogViewModel)]);
        Assert.All(types, t => Assert.True(ViewLocator.HasView(t), $"{t.Name} tidak punya View"));
    }

    [AvaloniaFact]
    public async Task First_run_creates_workspace_project_and_survives_restart()
    {
        var session = await UiSession.StartAsync();
        string dataRoot = session.DataRoot;
        try
        {
            Assert.IsType<WelcomeViewModel>(session.Root.Content);
            var welcome = (WelcomeViewModel)session.Root.Content!;
            welcome.CreateWorkspaceCommand.Execute(null);
            var onboarding = Assert.IsType<OnboardingViewModel>(session.Root.Content);
            onboarding.NextCommand.Execute(null);
            onboarding.NextCommand.Execute(null);
            Assert.True(onboarding.IsStep3);
            onboarding.NextCommand.Execute(null);
            var setup = Assert.IsType<WorkspaceSetupViewModel>(session.Root.Content);

            // Tanpa pernyataan izin, workspace tidak dibuat.
            setup.Name = "Uji";
            setup.Location = session.WorkspaceRoot;
            await setup.CreateCommand.ExecuteAsync(null);
            Assert.NotNull(setup.ConfirmError);
            Assert.IsType<WorkspaceSetupViewModel>(session.Root.Content);

            setup.Confirmed = true;
            await setup.CreateCommand.ExecuteAsync(null);
            session.Pump();
            Assert.IsType<DashboardViewModel>(session.Shell.CurrentPage);

            await session.Shell.NavigateCommand.ExecuteAsync(session.Shell.NavItems.First(n => n.Key == "projects"));
            var list = Assert.IsType<ProjectListViewModel>(session.Shell.CurrentPage);
            Assert.True(list.IsEmpty);
            await list.NewProjectCommand.ExecuteAsync(null);
            var editor = Assert.IsType<ProjectEditorViewModel>(session.Shell.CurrentPage);
            Assert.False(editor.SaveCommand.CanExecute(null));
            editor.Confirmed = true;
            await editor.SaveCommand.ExecuteAsync(null);
            Assert.NotNull(editor.NameError);
            Assert.NotNull(editor.LocatorError);

            editor.Name = "Portal Akademik";
            editor.AssetOwner = "Biro TI";
            editor.Grantor = "Kepala Biro TI";
            editor.SelectedAssetType = AssetTypeOption.All.First(a => a.Type == AssetType.WebApplication);
            editor.AssetLocator = "https://staging.portal.example.ac.id/";
            editor.Types.First(t => t.Type == Domain.Assessments.AssessmentType.Dast).IsSelected = true;
            await editor.SaveCommand.ExecuteAsync(null);
            session.Pump();

            var detail = Assert.IsType<ProjectDetailViewModel>(session.Shell.CurrentPage);
            Assert.Equal("Portal Akademik", detail.Project?.Name);
            var asset = Assert.Single(detail.Assets);
            Assert.Contains(asset.Capabilities, c => c.Capability.Type == Domain.Assessments.AssessmentType.Dast);
            Assert.Equal("Portal Akademik", session.Shell.ActiveProject?.Name);
            Assert.Equal(ProjectTab.Assets, detail.SelectedTab);
            session.Capture("flow-project-detail-assets-dark");
        }
        finally
        {
            await session.DisposeAsync();
        }

        var reopened = await UiSession.StartAsync(dataRoot);
        try
        {
            var shell = reopened.Shell;
            Assert.IsType<DashboardViewModel>(shell.CurrentPage);
            var projects = await reopened.Get<IProjectRepository>().ListAsync(ProjectFilter.All);
            Assert.Equal("Portal Akademik", Assert.Single(projects).Project.Name);
        }
        finally
        {
            await reopened.DisposeAsync();
            reopened.DeleteData();
        }
    }

    [AvaloniaFact]
    public async Task Navigation_reaches_every_built_module_and_planned_ones_are_disabled()
    {
        var session = await UiSession.StartAsync();
        try
        {
            await session.CreateWorkspaceThroughUiAsync();
            var shell = session.Shell;
            foreach (var item in shell.NavItems)
            {
                if (item.IsPlanned)
                {
                    Assert.NotNull(item.ToolTip);
                    continue;
                }
                await shell.NavigateCommand.ExecuteAsync(item);
                session.Pump();
                Assert.Equal(item.PageType, shell.CurrentPage?.GetType());
                Assert.True(item.IsActive);
                Assert.Single(shell.NavItems, n => n.IsActive);
            }
            Assert.Equal(["ai", "knowledge", "remediation", "reports"], shell.NavItems.Where(n => n.IsPlanned).Select(n => n.Key));
            Assert.True(shell.CanGoBack);
            await shell.GoBackCommand.ExecuteAsync(null);
            Assert.IsType<EvidenceViewModel>(shell.CurrentPage);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }

    [AvaloniaFact]
    public async Task Theme_toggle_switches_variant_and_is_remembered()
    {
        var session = await UiSession.StartAsync();
        try
        {
            await session.CreateWorkspaceThroughUiAsync();
            Assert.Equal(ThemeVariant.Dark, Avalonia.Application.Current!.ActualThemeVariant);
            await session.Shell.ToggleThemeCommand.ExecuteAsync(null);
            session.Pump();
            Assert.Equal(ThemeVariant.Light, Avalonia.Application.Current.ActualThemeVariant);
            Assert.Equal(ThemePreference.Light, session.Get<IAppPreferencesStore>().Current.Theme);
            Assert.True(Avalonia.Application.Current.TryGetResource("Brush.Bg.Canvas", ThemeVariant.Light, out var light));
            Assert.True(Avalonia.Application.Current.TryGetResource("Brush.Bg.Canvas", ThemeVariant.Dark, out var dark));
            Assert.NotEqual(((ISolidColorBrush)light!).Color, ((ISolidColorBrush)dark!).Color);
            await session.Shell.ToggleThemeCommand.ExecuteAsync(null);
            Assert.Equal(ThemeVariant.Dark, Avalonia.Application.Current.ActualThemeVariant);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }

    [AvaloniaFact]
    public async Task Expected_errors_become_notifications_not_crashes()
    {
        var session = await UiSession.StartAsync();
        try
        {
            var notifications = session.Get<NotificationService>();
            var ok = await session.Get<UiErrorHandler>().RunAsync(() => throw new DomainRuleException("Otorisasi tidak berlaku hari ini."));
            Assert.False(ok);
            Assert.Contains(notifications.Toasts, t => t.Message == "Otorisasi tidak berlaku hari ini." && t.IsError);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }

    [AvaloniaFact]
    public async Task Global_search_finds_projects_and_assets()
    {
        var session = await UiSession.StartAsync();
        try
        {
            await session.CreateWorkspaceThroughUiAsync();
            await ProjectFixture.CreateAsync(session, "Portal Akademik");
            var search = session.Shell.Search;
            search.Open();
            search.Query = "portal";
            await session.WaitForAsync(() => search.Results.Count >= 2, "hasil pencarian");
            Assert.Contains(search.Results, r => r.Kind == "Proyek");
            Assert.Contains(search.Results, r => r.Kind == "Aset");
            search.Selected = search.Results.First(r => r.Kind == "Proyek");
            await search.OpenResultCommand.ExecuteAsync(null);
            Assert.False(search.IsOpen);
            Assert.IsType<ProjectDetailViewModel>(session.Shell.CurrentPage);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }

    [AvaloniaFact]
    public async Task Backup_and_restore_from_preferences()
    {
        var session = await UiSession.StartAsync();
        try
        {
            await session.CreateWorkspaceThroughUiAsync();
            await ProjectFixture.CreateAsync(session, "Proyek A");
            await session.Shell.NavigateCommand.ExecuteAsync(session.Shell.NavItems.First(n => n.Key == "settings"));
            var prefs = Assert.IsType<PreferencesViewModel>(session.Shell.CurrentPage);
            Assert.True(prefs.Database?.IntegrityOk);

            var backup = prefs.CreateBackupCommand.ExecuteAsync(null);
            await session.WaitForAsync(() => session.Root.Dialogs.Current is PassphraseDialogViewModel, "dialog cadangan");
            var dialog = Assert.IsType<PassphraseDialogViewModel>(session.Root.Dialogs.Current);
            dialog.Passphrase = "pendek";
            await dialog.ConfirmCommand.ExecuteAsync(null);
            Assert.NotNull(dialog.Error);
            dialog.Passphrase = "frasa-sandi-yang-panjang";
            dialog.Confirmation = "frasa-sandi-yang-panjang";
            await dialog.ConfirmCommand.ExecuteAsync(null);
            await backup;
            var item = Assert.Single(prefs.Backups);
            Assert.True(item.Info.Encrypted);

            await ProjectFixture.CreateAsync(session, "Proyek B");
            var restore = prefs.RestoreFromListCommand.ExecuteAsync(item);
            await session.WaitForAsync(() => session.Root.Dialogs.Current is ConfirmDialogViewModel, "dialog konfirmasi");
            Assert.IsType<ConfirmDialogViewModel>(session.Root.Dialogs.Current).ConfirmCommand.Execute(null);
            await session.WaitForAsync(() => session.Root.Dialogs.Current is PassphraseDialogViewModel, "dialog frasa sandi");
            var pass = Assert.IsType<PassphraseDialogViewModel>(session.Root.Dialogs.Current);
            pass.Passphrase = "frasa-sandi-yang-panjang";
            await pass.ConfirmCommand.ExecuteAsync(null);
            await restore;
            session.Pump();

            var projects = await session.Get<IProjectRepository>().ListAsync(ProjectFilter.All);
            Assert.Equal("Proyek A", Assert.Single(projects).Project.Name);
            Assert.IsType<DashboardViewModel>(session.Shell.CurrentPage);

            await session.Shell.NavigateCommand.ExecuteAsync(session.Shell.NavItems.First(n => n.Key == "settings"));
            var after = Assert.IsType<PreferencesViewModel>(session.Shell.CurrentPage);
            await after.VerifyAuditCommand.ExecuteAsync(null);
            Assert.Equal("success", after.AuditTone);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }

    [AvaloniaFact]
    public void Bundled_fonts_resolve_with_their_weights()
    {
        Assert.True(Avalonia.Application.Current!.TryGetResource("Font.Sans", null, out var sans));
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold })
        {
            var typeface = new Typeface((FontFamily)sans!, FontStyle.Normal, weight);
            Assert.True(FontManager.Current.TryGetGlyphTypeface(typeface, out var glyph), $"Inter {weight} tidak ditemukan");
            Assert.Equal((int)weight, (int)glyph.Weight);
        }
    }
}

internal static class ProjectFixture
{
    /// <summary>Membuat proyek lewat use case yang dipakai layar "Proyek baru".</summary>
    public static Task CreateAsync(UiSession session, string name)
    {
        var today = session.Get<IClock>().Today;
        return session.Get<Application.Services.ProjectService>().CreateAsync(new Application.Services.CreateProjectCommand(name, "Biro TI", null, "Kepala Biro TI",
            today.AddDays(-1), today.AddDays(30), [Domain.Assessments.AssessmentType.Sast], null, true,
            new Application.Services.InitialAsset(AssetType.SourceRepository, "portal-akademik", "git.example.ac.id/biro-ti/" + name.ToLowerInvariant().Replace(' ', '-'))));
    }
}
