using Avalonia.Headless.XUnit;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Application.ReadModels;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Pages;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Desktop.Tests;

/// <summary>
/// Uji dari temuan evaluasi heuristik (docs/qa/usability-evaluation-report.md): label status remediasi di daftar
/// temuan dan penyusun laporan yang harus mempertahankan pengaturan setelah kembali dari pratinjau.
/// </summary>
public class UsabilityRegressionTests
{
    // DEF-QA-04 (diperbaiki di 0.2.0).
    [Theory]
    // Kode status remediation_tasks sesudah migrasi 0004.
    [InlineData("open")]
    [InlineData("in_progress")]
    [InlineData("pending_verification")]
    [InlineData("resolved")]
    [InlineData("reopened")]
    [InlineData("accepted_risk")]
    public void Finding_list_shows_a_label_not_a_database_code_for_every_remediation_status(string code)
    {
        var item = new FindingItemViewModel(new FindingListItem("f", "p", "FND-0001", "Title", Severity.High, FindingType.Code, null, "", "", ValidationStatus.Confirmed, null, null)
        {
            RemediationStatus = code,
        });
        // Kode seperti "open" juga kata biasa di labelnya, jadi yang dicek: label dari status domain, tanpa garis bawah.
        var status = RemediationWorkflow.FromCode(code);
        Assert.NotNull(status);
        Assert.Equal($"Remediation: {RemediationWorkflow.Label(status.Value).ToLowerInvariant()}", item.Remediation);
        Assert.DoesNotContain("_", item.Remediation, StringComparison.Ordinal);
    }

    // DEF-QA-06 (diperbaiki di 0.2.0).
    [AvaloniaFact]
    public async Task Report_builder_keeps_settings_and_report_after_returning_from_preview()
    {
        var session = await UiSession.StartAsync();
        try
        {
            await session.CreateWorkspaceThroughUiAsync();
            var (projectId, _) = await ScreenshotTests.SeedAsync(session);
            var nav = session.Get<INavigationService>();
            await nav.NavigateAsync<ReportBuilderViewModel>(projectId);
            var builder = (ReportBuilderViewModel)session.Shell.CurrentPage!;
            builder.ReportTitle = "Laporan uji kembali";
            builder.Organization = "Biro TI";
            await builder.PreviewCommand.ExecuteAsync(null);
            var preview = (ReportPreviewViewModel)session.Shell.CurrentPage!;
            await preview.BackCommand.ExecuteAsync(null);
            var back = (ReportBuilderViewModel)session.Shell.CurrentPage!;
            Assert.Equal("Laporan uji kembali", back.ReportTitle);
            Assert.Equal("Biro TI", back.Organization);
            Assert.False(back.IsNewReport);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }
}
