using CyberNalar.Desktop.ViewModels.Pages;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Semua halaman dan dialog yang dibuat lewat DI (transient).</summary>
public static class PageCatalog
{
    public static IReadOnlyList<Type> PageTypes { get; } =
    [
        typeof(SplashViewModel), typeof(WelcomeViewModel), typeof(OnboardingViewModel), typeof(WorkspaceSetupViewModel),
        typeof(DashboardViewModel), typeof(ProjectListViewModel), typeof(ProjectEditorViewModel), typeof(ProjectDetailViewModel),
        typeof(AssessmentHistoryViewModel), typeof(AssessmentEditorViewModel), typeof(FindingsViewModel), typeof(FindingDetailViewModel),
        typeof(EvidenceViewModel), typeof(PreferencesViewModel), typeof(ImportViewModel), typeof(ScanPanelViewModel),
        typeof(AiAnalystViewModel), typeof(AiValidationReviewViewModel), typeof(KnowledgeBaseViewModel), typeof(AiModelSettingsViewModel),
        typeof(RemediationBoardViewModel), typeof(RemediationTaskViewModel), typeof(ReportBuilderViewModel), typeof(ReportPreviewViewModel),
    ];
}
