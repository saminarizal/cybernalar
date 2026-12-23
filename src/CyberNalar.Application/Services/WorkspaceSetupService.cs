using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Workspaces;

namespace CyberNalar.Application.Services;

public sealed record CreateWorkspaceCommand(string Name, string RootPath, bool OfflineMode, int? RetentionDays, bool AuthorizedUseConfirmed);

/// <summary>Alur pertama kali: membuat atau membuka workspace dan mengingatnya di preferensi perangkat.</summary>
public sealed class WorkspaceSetupService(IWorkspaceManager workspaces, IAppPreferencesStore preferences)
{
    public async Task<WorkspaceProfile> CreateAsync(CreateWorkspaceCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.AuthorizedUseConfirmed)
        {
            throw new DomainRuleException("Confirm that you only import results of authorized assessments.");
        }
        if (workspaces.Exists(command.RootPath))
        {
            throw new DomainRuleException("This folder already contains a CyberNalar workspace. Choose 'Open an existing workspace'.");
        }
        var profile = await workspaces.CreateAsync(command.Name, command.RootPath, command.OfflineMode, command.RetentionDays, cancellationToken).ConfigureAwait(false);
        await RememberAsync(profile, cancellationToken).ConfigureAwait(false);
        return profile;
    }

    public async Task<WorkspaceProfile> OpenAsync(string rootPath, CancellationToken cancellationToken = default)
    {
        if (!workspaces.Exists(rootPath))
        {
            throw new DomainRuleException("This folder does not contain a CyberNalar workspace.");
        }
        var profile = await workspaces.OpenAsync(rootPath, cancellationToken).ConfigureAwait(false);
        await RememberAsync(profile, cancellationToken).ConfigureAwait(false);
        return profile;
    }

    /// <summary>Membuka workspace terakhir bila masih ada; null bila belum pernah atau sudah dipindah.</summary>
    public async Task<WorkspaceProfile?> TryOpenLastAsync(CancellationToken cancellationToken = default)
    {
        var last = preferences.Current.LastWorkspacePath;
        if (string.IsNullOrWhiteSpace(last) || !workspaces.Exists(last))
        {
            return null;
        }
        return await workspaces.OpenAsync(last, cancellationToken).ConfigureAwait(false);
    }

    private Task RememberAsync(WorkspaceProfile profile, CancellationToken cancellationToken) =>
        preferences.SaveAsync(preferences.Current with { LastWorkspacePath = profile.RootPath, OnboardingCompleted = true }, cancellationToken);
}
