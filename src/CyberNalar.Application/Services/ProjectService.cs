using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Authorizations;
using CyberNalar.Domain.Projects;

namespace CyberNalar.Application.Services;

public sealed record CreateProjectCommand(
    string Name,
    string AssetOwner,
    string? Purpose,
    string Grantor,
    DateOnly ValidFrom,
    DateOnly ValidUntil,
    IReadOnlyCollection<AssessmentType> AssessmentTypes,
    string? AuthorizationDocumentPath,
    bool AuthorizationConfirmed,
    InitialAsset? FirstAsset = null);

/// <summary>Aset pertama yang dicatat bersama proyek (layar "New project"). Hanya lokasi yang dicatat.</summary>
public sealed record InitialAsset(AssetType Type, string Name, string Locator);

public sealed record AddAuthorizationCommand(string ProjectId, string Grantor, DateOnly ValidFrom, DateOnly ValidUntil, IReadOnlyCollection<AssessmentType> AssessmentTypes, string? DocumentPath);

/// <summary>Use case proyek dan otorisasinya. Proyek selalu dibuat bersama otorisasi pertama.</summary>
public sealed class ProjectService(IProjectRepository projects, IAuthorizationRepository authorizations, IContentStore content, IClock clock, IDataChangeNotifier changes)
{
    public async Task<Project> CreateAsync(CreateProjectCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.AuthorizationConfirmed)
        {
            throw new DomainRuleException("Declare that the assessment permission is valid before saving the project.");
        }
        var now = clock.UtcNow;
        var project = Project.Create(command.Name, command.AssetOwner, command.Purpose, now);
        var asset = command.FirstAsset is { } a ? Asset.Create(project.Id, a.Type, a.Name, a.Locator, null, null, now) : null;
        var document = await ImportDocumentAsync(command.AuthorizationDocumentPath, cancellationToken).ConfigureAwait(false);
        var authorization = AssessmentAuthorization.Create(project.Id, command.Grantor, command.ValidFrom, command.ValidUntil, command.AssessmentTypes, document?.RelativePath, document?.Sha256, now);
        await projects.CreateAsync(project, authorization, asset, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("project", project.Id));
        return project;
    }

    public async Task<Project> UpdateAsync(string projectId, string name, string assetOwner, string? purpose, CancellationToken cancellationToken = default)
    {
        var project = await RequireAsync(projectId, cancellationToken).ConfigureAwait(false);
        project.UpdateDetails(name, assetOwner, purpose, clock.UtcNow);
        await projects.UpdateAsync(project, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("project", project.Id));
        return project;
    }

    public async Task ArchiveAsync(string projectId, CancellationToken cancellationToken = default)
    {
        var project = await RequireAsync(projectId, cancellationToken).ConfigureAwait(false);
        project.Archive(clock.UtcNow);
        await projects.UpdateAsync(project, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("project", project.Id));
    }

    public async Task<AssessmentAuthorization> AddAuthorizationAsync(AddAuthorizationCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var project = await RequireAsync(command.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        var document = await ImportDocumentAsync(command.DocumentPath, cancellationToken).ConfigureAwait(false);
        var authorization = AssessmentAuthorization.Create(project.Id, command.Grantor, command.ValidFrom, command.ValidUntil, command.AssessmentTypes, document?.RelativePath, document?.Sha256, clock.UtcNow);
        await authorizations.AddAsync(authorization, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("authorization", project.Id));
        return authorization;
    }

    public async Task RevokeAuthorizationAsync(string authorizationId, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizations.GetAsync(authorizationId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Authorization not found.");
        authorization.Revoke(clock.UtcNow);
        await authorizations.RevokeAsync(authorization, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("authorization", authorization.ProjectId));
    }

    public async Task<Project> RequireAsync(string projectId, CancellationToken cancellationToken = default) =>
        await projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Project not found.");

    private async Task<StoredFile?> ImportDocumentAsync(string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        return await content.ImportAsync(path, "authorizations", cancellationToken).ConfigureAwait(false);
    }
}
