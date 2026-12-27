using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Scans;
using CyberNalar.Infrastructure.Engine;
using CyberNalar.Infrastructure.Events;
using CyberNalar.Infrastructure.Files;
using CyberNalar.Infrastructure.Maintenance;
using CyberNalar.Infrastructure.Paths;
using CyberNalar.Infrastructure.Persistence;
using CyberNalar.Infrastructure.Persistence.Repositories;
using CyberNalar.Infrastructure.Preferences;
using CyberNalar.Infrastructure.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Mendaftarkan implementasi port: SQLite, penyimpanan berkas, preferensi, jam, dan host engine.
    /// <paramref name="engine"/> mengembalikan null bila engine lokal tidak dikonfigurasi.
    /// </summary>
    public static IServiceCollection AddCyberNalarInfrastructure(this IServiceCollection services, AppPaths paths, Func<EngineLaunchOptions?> engine)
    {
        services.AddSingleton(paths);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IDataChangeNotifier, DataChangeNotifier>();
        services.AddSingleton<IAppPreferencesStore, JsonAppPreferencesStore>();
        services.AddSingleton<WorkspaceDatabase>();
        services.AddSingleton<IWorkspaceManager, WorkspaceManager>();
        services.AddSingleton<IContentStore, ContentStore>();
        services.AddSingleton<IDatabaseMaintenance, DatabaseMaintenance>();
        services.AddSingleton<IProjectRepository, ProjectRepository>();
        services.AddSingleton<IAuthorizationRepository, AuthorizationRepository>();
        services.AddSingleton<IAssetRepository, AssetRepository>();
        services.AddSingleton<IScopeRuleRepository, ScopeRuleRepository>();
        services.AddSingleton<IScanRepository, ScanRepository>();
        services.AddSingleton<IAssessmentRepository, AssessmentRepository>();
        services.AddSingleton<IFindingQueries, FindingQueries>();
        services.AddSingleton<IValidationRepository, ValidationRepository>();
        services.AddSingleton<IImportRepository, ImportRepository>();
        services.AddSingleton<IEvidenceRepository, EvidenceRepository>();
        services.AddSingleton<IDashboardQueries, DashboardQueries>();
        services.AddSingleton<ISearchQueries, SearchQueries>();
        services.AddSingleton<IEngineHost>(sp => new EngineProcessManager(engine, sp.GetRequiredService<ILogger<EngineProcessManager>>()));
        services.AddSingleton<IEngineClient, EngineHttpClient>();
        services.AddSingleton<IAiRepository, AiRepository>();
        services.AddSingleton<ISecretStore, SessionSecretStore>();
        services.AddSingleton<Application.Remediation.IRemediationRepository, RemediationRepository>();
        services.AddSingleton<Application.Reports.IReportRepository, Reports.ReportRepository>();
        services.AddSingleton<Application.Reports.IReportDataSource, Reports.ReportDataSource>();
        services.AddSingleton<Application.Reports.IReportFileStore, Reports.ReportFileStore>();
        services.AddSingleton<Application.Reports.IReportRenderer, Reports.Renderers.PdfReportRenderer>();
        services.AddSingleton<Application.Reports.IReportRenderer, Reports.Renderers.DocxReportRenderer>();
        services.AddSingleton<Application.Reports.IReportRenderer, Reports.Renderers.JsonReportRenderer>();
        services.AddSingleton<Application.Reports.IReportRenderer, Reports.Renderers.CsvReportRenderer>();
        return services;
    }
}
