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
        AssessmentType.Sast => "SAST · kode sumber",
        AssessmentType.Dast => "DAST · aplikasi berjalan",
        AssessmentType.Sca => "SCA · dependensi",
        AssessmentType.DesktopArtifact => "Artefak desktop",
        AssessmentType.Configuration => "Konfigurasi",
        _ => type.ToString(),
    };

    public static string Label(AssessmentDomain domain) => domain == AssessmentDomain.Mixed ? "Campuran" : Label((AssessmentType)(int)domain);
}
