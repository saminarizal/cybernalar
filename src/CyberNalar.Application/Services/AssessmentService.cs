using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;

namespace CyberNalar.Application.Services;

public sealed record CreateAssessmentCommand(string ProjectId, string Name, AssessmentDomain Domain, string? Purpose, bool IsVerification, IReadOnlyCollection<string> ScopeRuleIds);

/// <summary>Asesmen baru hanya bila ada otorisasi aktif yang mengizinkan domainnya.</summary>
public sealed class AssessmentService(IAssessmentRepository assessments, IAuthorizationRepository authorizations, ProjectService projects, IClock clock, IDataChangeNotifier changes,
    IWorkspaceManager workspaces)
{
    public Task<AssessmentDeletionPreview> PreviewDeletionAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        assessments.PreviewDeletionAsync(assessmentId, cancellationToken);

    /// <summary>
    /// Penghapusan permanen (transaksi purge). Berkas impor yang tidak lagi dirujuk dan folder keluaran pemindaian
    /// ikut dihapus dari workspace; kegagalan menghapus berkas tidak membatalkan penghapusan data.
    /// </summary>
    public async Task<AssessmentDeletionResult> DeleteAsync(string assessmentId, CancellationToken cancellationToken = default)
    {
        var result = await assessments.DeleteAsync(assessmentId, cancellationToken).ConfigureAwait(false);
        if (workspaces.Current?.RootPath is { } root)
        {
            foreach (var relative in result.UnreferencedFiles)
            {
                TryDelete(root, relative, directory: false);
            }
            foreach (var relative in result.ScanFolders)
            {
                TryDelete(root, relative, directory: true);
            }
        }
        changes.Publish(new DataChange("assessment", result.Deleted.ProjectId));
        changes.Publish(new DataChange("finding", result.Deleted.ProjectId));
        return result;
    }

    private static void TryDelete(string root, string relative, bool directory)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return;
        }
        var path = full;
        try
        {
            // Berkas impor disimpan read-only (ContentStore); di Windows atribut itu harus dilepas sebelum dihapus.
            if (directory && Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(path, recursive: true);
            }
            else if (!directory && File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Data di basis data sudah terhapus; berkas yang terkunci dibiarkan dan tidak lagi dirujuk.
        }
    }

    public async Task<Assessment> CreateAsync(CreateAssessmentCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var project = await projects.RequireAsync(command.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        var today = clock.Today;
        var auths = await authorizations.ListByProjectAsync(project.Id, cancellationToken).ConfigureAwait(false);
        if (!auths.Any(a => a.Allows(command.Domain, today)))
        {
            throw new DomainRuleException($"No active authorization permits {AssessmentTypeNames.Label(command.Domain)} today.");
        }
        var assessment = Assessment.Create(project.Id, command.Name, command.Domain, command.Purpose, command.IsVerification, clock.UtcNow);
        await assessments.AddAsync(assessment, command.ScopeRuleIds, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("assessment", project.Id));
        return assessment;
    }
}
