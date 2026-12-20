using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>Pencarian global lintas proyek, aset, asesmen, dan temuan (LIKE, tanpa indeks teks penuh).</summary>
public sealed class SearchQueries(WorkspaceDatabase db) : ISearchQueries
{
    public Task<IReadOnlyList<SearchResult>> SearchAsync(string text, int limit, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2)
        {
            return Task.FromResult<IReadOnlyList<SearchResult>>([]);
        }
        var q = "%" + FindingQueries.Escape(text.Trim()) + "%";
        return db.ReadAsync<IReadOnlyList<SearchResult>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT 'project', id, id, name, asset_owner FROM projects WHERE name LIKE $q ESCAPE '\' OR asset_owner LIKE $q ESCAPE '\'
                UNION ALL
                SELECT 'asset', a.id, a.project_id, a.name, a.locator FROM assets a WHERE a.name LIKE $q ESCAPE '\' OR a.locator LIKE $q ESCAPE '\'
                UNION ALL
                SELECT 'assessment', s.id, s.project_id, s.name, p.name FROM assessments s JOIN projects p ON p.id = s.project_id WHERE s.name LIKE $q ESCAPE '\'
                UNION ALL
                SELECT 'finding', f.id, f.project_id, f.title, f.display_key || ' · ' || coalesce(f.primary_location, '') FROM findings f
                  WHERE f.title LIKE $q ESCAPE '\' OR f.display_key LIKE $q ESCAPE '\' OR f.primary_location LIKE $q ESCAPE '\'
                LIMIT $limit
                """).With("$q", q).With("$limit", limit);
            return await cmd.ReadAllAsync(r => new SearchResult(DbValues.ParseEnum<SearchResultKind>(r.GetString(0)), r.GetString(1), r.GetNullableString(2), r.GetString(3), r.GetString(4)), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }
}
