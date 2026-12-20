namespace CyberNalar.Domain.Findings;

/// <summary>Severity yang dilaporkan alat (dipetakan importer). Bukan skor prioritas.</summary>
public enum Severity
{
    Critical,
    High,
    Medium,
    Low,
    Info,
    None,
}

public enum FindingType
{
    Code,
    Web,
    Dependency,
    DesktopArtifact,
    Configuration,
}

public enum EvidenceType
{
    RawResult,
    CodeSnippet,
    HttpExchange,
    Attachment,
    Note,
    ToolLog,
}

public enum EvidenceOrigin
{
    Import,
    Analyst,
}

public enum IntegrityStatus
{
    Unverified,
    Verified,
    Failed,
}
