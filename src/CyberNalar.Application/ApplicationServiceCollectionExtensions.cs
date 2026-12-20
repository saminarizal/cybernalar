using CyberNalar.Application.Imports;
using CyberNalar.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Application;

public static class ApplicationServiceCollectionExtensions
{
    /// <summary>Mendaftarkan use case aplikasi. Port-nya didaftarkan oleh lapisan Infrastructure.</summary>
    public static IServiceCollection AddCyberNalarApplication(this IServiceCollection services)
    {
        services.AddSingleton<WorkspaceSetupService>();
        services.AddSingleton<ProjectService>();
        services.AddSingleton<AssetService>();
        services.AddSingleton<ScopeService>();
        services.AddSingleton<AssessmentService>();
        services.AddSingleton<EvidenceService>();
        services.AddSingleton<ValidationService>();
        services.AddSingleton<ImportService>();
        return services;
    }
}
