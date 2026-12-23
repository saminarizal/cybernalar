namespace CyberNalar.Domain.Assessments;

public enum AssessmentStatus
{
    Draft,
    Importing,
    Ready,
    Archived,
}

/// <summary>Satu putaran asesmen di dalam proyek. Hasil alat diimpor ke asesmen (ADR-0002).</summary>
public sealed class Assessment
{
    private Assessment(string id, string projectId, string name, AssessmentDomain domain, string? purpose, bool isVerification, AssessmentStatus status, DateTimeOffset createdAt)
    {
        Id = id;
        ProjectId = projectId;
        Name = name;
        Domain = domain;
        Purpose = purpose;
        IsVerification = isVerification;
        Status = status;
        CreatedAt = createdAt;
    }

    public string Id { get; }
    public string ProjectId { get; }
    public string Name { get; }
    public AssessmentDomain Domain { get; }
    public string? Purpose { get; }

    /// <summary>Asesmen ulang untuk membuktikan remediasi.</summary>
    public bool IsVerification { get; }

    public AssessmentStatus Status { get; }
    public DateTimeOffset CreatedAt { get; }

    public static Assessment Create(string projectId, string name, AssessmentDomain domain, string? purpose, bool isVerification, DateTimeOffset now) =>
        new(Text.NewId(), Text.Required(projectId, "Projects", 36), Text.Required(name, "Assessment name", 160), domain, Text.Optional(purpose, "Purpose", 2000), isVerification, AssessmentStatus.Draft, now);

    public static Assessment Restore(string id, string projectId, string name, AssessmentDomain domain, string? purpose, bool isVerification, AssessmentStatus status, DateTimeOffset createdAt) =>
        new(id, projectId, name, domain, purpose, isVerification, status, createdAt);
}
