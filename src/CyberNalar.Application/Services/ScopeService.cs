using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Application.Services;

public sealed record AddScopeRuleCommand(string ProjectId, string AuthorizationId, string? AssetId, ScopeRuleType RuleType, ScopePatternKind Kind, string Pattern, string? Note);

/// <summary>Aturan cakupan: hanya di bawah otorisasi aktif, dan jenis pola harus cocok dengan jenis aset.</summary>
public sealed class ScopeService(IScopeRuleRepository rules, IAuthorizationRepository authorizations, IAssetRepository assets, ProjectService projects, IClock clock, IDataChangeNotifier changes)
{
    public async Task<ScopeRule> AddAsync(AddScopeRuleCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var project = await projects.RequireAsync(command.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        var authorization = await authorizations.GetAsync(command.AuthorizationId, cancellationToken).ConfigureAwait(false);
        if (authorization is null || authorization.ProjectId != project.Id)
        {
            throw new DomainRuleException("Authorization not found in this project.");
        }
        if (!authorization.IsActiveOn(clock.Today))
        {
            throw new DomainRuleException("The authorization is not valid today; renew the permission before adding scope.");
        }
        if (command.AssetId is not null)
        {
            var asset = await assets.GetAsync(command.AssetId, cancellationToken).ConfigureAwait(false);
            if (asset is null || asset.ProjectId != project.Id)
            {
                throw new DomainRuleException("Asset not found in this project.");
            }
            if (!AssessmentCapabilityCatalog.PatternKindsFor(asset.Type).Contains(command.Kind))
            {
                throw new DomainRuleException($"This pattern type does not fit a {AssessmentCapabilityCatalog.Label(asset.Type)} asset.");
            }
        }
        var rule = ScopeRule.Create(project.Id, authorization.Id, command.AssetId, command.RuleType, command.Kind, command.Pattern, command.Note, clock.UtcNow);
        await rules.AddAsync(rule, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("scope", project.Id));
        return rule;
    }

    public async Task RemoveAsync(ScopeRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var project = await projects.RequireAsync(rule.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        await rules.RemoveAsync(rule, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("scope", rule.ProjectId));
    }
}
