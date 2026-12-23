namespace CyberNalar.Domain.Assessments;

/// <summary>Jenis asesmen yang dapat diizinkan (tabel authorization_assessment_types).</summary>
public enum AssessmentType
{
    Sast,
    Dast,
    Sca,
    DesktopArtifact,
    Configuration,
}

/// <summary>Domain asesmen; <see cref="Mixed"/> untuk asesmen yang menggabungkan beberapa jenis.</summary>
public enum AssessmentDomain
{
    Sast,
    Dast,
    Sca,
    DesktopArtifact,
    Configuration,
    Mixed,
}

public static class AssessmentTypeNames
{
    public static string Label(AssessmentType type) => type switch
    {
        AssessmentType.Sast => "SAST · source code",
        AssessmentType.Dast => "DAST · running application",
        AssessmentType.Sca => "SCA · dependencies",
        AssessmentType.DesktopArtifact => "Desktop artifact",
        AssessmentType.Configuration => "Configuration",
        _ => type.ToString(),
    };

    public static string Label(AssessmentDomain domain) => domain == AssessmentDomain.Mixed ? "Mixed" : Label((AssessmentType)(int)domain);
}
