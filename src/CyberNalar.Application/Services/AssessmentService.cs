using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;

namespace CyberNalar.Application.Services;

public sealed record CreateAssessmentCommand(string ProjectId, string Name, AssessmentDomain Domain, string? Purpose, bool IsVerification, IReadOnlyCollection<string> ScopeRuleIds);

/// <summary>Asesmen baru hanya bila ada otorisasi aktif yang mengizinkan domainnya.</summary>
public sealed class AssessmentService(IAssessmentRepository assessments, IAuthorizationRepository authorizations, ProjectService projects, IClock clock, IDataChangeNotifier changes)
{
    public async Task<Assessment> CreateAsync(CreateAssessmentCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var project = await projects.RequireAsync(command.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        var today = clock.Today;
        var auths = await authorizations.ListByProjectAsync(project.Id, cancellationToken).ConfigureAwait(false);
        if (!auths.Any(a => a.Allows(command.Domain, today)))
        {
            throw new DomainRuleException($"Tidak ada otorisasi aktif yang mengizinkan {AssessmentTypeNames.Label(command.Domain)} hari ini.");
        }
        var assessment = Assessment.Create(project.Id, command.Name, command.Domain, command.Purpose, command.IsVerification, clock.UtcNow);
        await assessments.AddAsync(assessment, command.ScopeRuleIds, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("assessment", project.Id));
        return assessment;
    }
}
