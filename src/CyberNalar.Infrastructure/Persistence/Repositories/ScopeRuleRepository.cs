using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Scopes;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

public sealed class ScopeRuleRepository(WorkspaceDatabase db, IClock clock) : IScopeRuleRepository
{
    public Task<IReadOnlyList<ScopeRule>> ListByProjectAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ScopeRule>>(async c =>
        {
            await using var cmd = c.Command("SELECT id, project_id, authorization_id, asset_id, rule_type, pattern_kind, pattern, note, created_at FROM assessment_scopes WHERE project_id = $p ORDER BY rule_type, created_at").With("$p", projectId);
            return await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<ScopeRule>> ListForAssessmentAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ScopeRule>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT s.id, s.project_id, s.authorization_id, s.asset_id, s.rule_type, s.pattern_kind, s.pattern, s.note, s.created_at
                FROM assessment_scopes s JOIN assessment_scope_links l ON l.scope_id = s.id
                WHERE l.assessment_id = $a ORDER BY s.rule_type, s.created_at
                """).With("$a", assessmentId);
            return await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task AddAsync(ScopeRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("INSERT INTO assessment_scopes (id, project_id, authorization_id, asset_id, rule_type, pattern_kind, pattern, note, created_at) VALUES ($id, $p, $a, $as, $r, $k, $pt, $n, $at)", tx)
                .With("$id", rule.Id).With("$p", rule.ProjectId).With("$a", rule.AuthorizationId).With("$as", rule.AssetId).With("$r", DbValues.Enum(rule.RuleType))
                .With("$k", DbValues.Enum(rule.Kind)).With("$pt", rule.Pattern).With("$n", rule.Note).With("$at", DbValues.Time(rule.CreatedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "scope.rule_added", "assessment_scope", rule.Id, rule.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task RemoveAsync(ScopeRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("DELETE FROM assessment_scopes WHERE id = $id", tx).With("$id", rule.Id))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "scope.rule_removed", "assessment_scope", rule.Id, rule.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static ScopeRule Map(SqliteDataReader r) => ScopeRule.Restore(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3),
        DbValues.ParseEnum<ScopeRuleType>(r.GetString(4)), DbValues.ParseEnum<ScopePatternKind>(r.GetString(5)), r.GetString(6), r.GetNullableString(7), DbValues.ParseTime(r.GetString(8)));
}
