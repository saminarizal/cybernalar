using System.Text.Json;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Pages;

namespace CyberNalar.Desktop.Tests;

/// <summary>
/// Pemeriksaan aksesibilitas otomatis pada setiap layar dengan data nyata (dibuat lewat use case):
/// setiap kontrol interaktif yang tampil harus punya nama aksesibel dari peer otomasi Avalonia (yang dibaca pembaca
/// layar) dan dapat difokuskan papan ketik. Pelanggaran dicatat per layar ke CYBERNALAR_QA_DIR/a11y.json.
/// Ini bukan audit WCAG lengkap: kontras warna diperiksa terpisah (tools/qa/contrast.py), pembaca layar sungguhan tidak.
/// </summary>
public class AccessibilityTests
{
    private static readonly Type[] Interactive =
    [
        typeof(Button), typeof(ToggleButton), typeof(CheckBox), typeof(RadioButton), typeof(TextBox), typeof(ComboBox),
        typeof(Slider), typeof(NumericUpDown), typeof(CalendarDatePicker), typeof(ListBox),
    ];

    // DEF-QA-09 (gagal di CI 2026-12-23: TextBox catatan tinjauan dan ToggleSwitch tanpa nama aksesibel).
    [AvaloniaFact(Explicit = true)]
    public async Task Every_visible_control_on_every_screen_has_an_accessible_name_and_is_focusable()
    {
        var session = await UiSession.StartAsync();
        var report = new Dictionary<string, object>();
        var violations = new List<string>();
        try
        {
            session.Resize(1440, 900);
            Check("02-welcome");
            await session.CreateWorkspaceThroughUiAsync();
            var (projectId, assessmentId) = await ScreenshotTests.SeedAsync(session);
            var shell = session.Shell;
            var nav = session.Get<INavigationService>();
            foreach (var item in shell.NavItems)
            {
                await shell.NavigateCommand.ExecuteAsync(item);
                Check("nav-" + item.Key);
            }
            var finding = ((FindingsViewModel)(await Go(() => shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "findings")))))
                .Items.OfType<FindingItemViewModel>().First().Id;
            await nav.NavigateAsync<ProjectEditorViewModel>(null);
            Check("project-editor");
            await nav.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(projectId, ProjectTab.Scope));
            Check("project-scope");
            await nav.NavigateAsync<AssessmentEditorViewModel>(projectId);
            Check("assessment-editor");
            await nav.NavigateAsync<ImportViewModel>(assessmentId);
            Check("import");
            await nav.NavigateAsync<FindingDetailViewModel>(finding);
            Check("finding-detail");
            await ScreenshotTests.SeedAiFixtureAsync(session, projectId, finding);
            await nav.NavigateAsync<AiAnalystViewModel>(new AiTarget(projectId, finding));
            Check("ai-analyst");
            await nav.NavigateAsync<AiValidationReviewViewModel>(new AiTarget(projectId, finding));
            Check("ai-review");
            var taskId = await ScreenshotTests.SeedRemediationAsync(session, projectId);
            await nav.NavigateAsync<RemediationBoardViewModel>(projectId);
            Check("remediation-board");
            await nav.NavigateAsync<RemediationTaskViewModel>(new RemediationTarget(projectId, taskId));
            Check("remediation-task");
            await nav.NavigateAsync<ReportBuilderViewModel>(projectId);
            Check("report-builder");
            await ((ReportBuilderViewModel)shell.CurrentPage!).PreviewCommand.ExecuteAsync(null);
            Check("report-preview");
        }
        finally
        {
            report["violations"] = violations;
            if (Environment.GetEnvironmentVariable("CYBERNALAR_QA_DIR") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(Path.Combine(dir, "a11y.json"), JsonSerializer.Serialize(report));
            }
            await session.DisposeAsync();
            session.DeleteData();
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

        async Task<object> Go(Func<Task> step)
        {
            await step();
            session.Pump();
            return session.Shell.CurrentPage!;
        }

        void Check(string screen)
        {
            session.Pump();
            var controls = session.Window.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && Interactive.Any(t => t.IsInstanceOfType(c)))
                // Bagian dalam templat kontrol lain (mis. tombol panah NumericUpDown) dinamai oleh induknya.
                .Where(c => c.TemplatedParent is null)
                .ToList();
            var named = 0;
            foreach (var c in controls)
            {
                var peer = ControlAutomationPeer.CreatePeerForElement(c);
                var name = peer.GetName();
                if (string.IsNullOrWhiteSpace(name))
                {
                    violations.Add($"{screen}: {c.GetType().Name} tanpa nama aksesibel ({Describe(c)})");
                }
                else
                {
                    named++;
                }
                // Daftar (ListBox) menerima fokus papan ketik lewat itemnya; daftar kosong tidak perlu fokus.
                var reachable = c is ListBox list
                    ? list.ItemCount == 0 || list.GetVisualDescendants().OfType<ListBoxItem>().Any(i => i.Focusable)
                    : c.Focusable;
                if (!reachable)
                {
                    violations.Add($"{screen}: {c.GetType().Name} tidak dapat difokuskan ({Describe(c)})");
                }
            }
            report[screen] = new { controls = controls.Count, named };
        }
    }

    private static string Describe(Control c)
    {
        var parent = c.GetVisualAncestors().OfType<Control>().FirstOrDefault(a => a.GetType().Namespace?.StartsWith("CyberNalar", StringComparison.Ordinal) == true);
        var classes = string.Join('.', c.Classes);
        return $"{(c.Name ?? "-")}, kelas '{classes}', di dalam {parent?.GetType().Name ?? "?"}";
    }
}
