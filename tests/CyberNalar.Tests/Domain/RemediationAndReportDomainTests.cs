using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;
using CyberNalar.Domain.Reports;

namespace CyberNalar.Tests.Domain;

public sealed class RemediationAndReportDomainTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Theory]
    [InlineData(RemediationStatus.Open, RemediationStatus.InProgress, true)]
    [InlineData(RemediationStatus.Open, RemediationStatus.Resolved, false)]
    [InlineData(RemediationStatus.PendingVerification, RemediationStatus.Resolved, false)]
    [InlineData(RemediationStatus.Resolved, RemediationStatus.Reopened, true)]
    [InlineData(RemediationStatus.Resolved, RemediationStatus.InProgress, false)]
    [InlineData(RemediationStatus.AcceptedRisk, RemediationStatus.Reopened, true)]
    [InlineData(RemediationStatus.Reopened, RemediationStatus.InProgress, true)]
    public void Manual_transitions_follow_the_workflow(RemediationStatus from, RemediationStatus to, bool allowed)
    {
        void Act() => RemediationWorkflow.EnsureManualTransition(from, to, "Alasan perubahan yang cukup panjang untuk audit.", Today.AddDays(30), "Pemilik", Today);
        if (allowed)
        {
            Act();
        }
        else
        {
            Assert.Throws<DomainRuleException>(Act);
        }
    }

    [Fact]
    public void Reopen_and_accepted_risk_need_long_reasons_and_risk_fields()
    {
        Assert.Throws<DomainRuleException>(() => RemediationWorkflow.EnsureManualTransition(RemediationStatus.Resolved, RemediationStatus.Reopened, "regresi", null, null, Today));
        Assert.Throws<DomainRuleException>(() => RemediationWorkflow.EnsureManualTransition(RemediationStatus.Open, RemediationStatus.AcceptedRisk,
            "Sistem akan dipensiunkan dalam satu kuartal.", Today, "Pemilik", Today));
        Assert.Throws<DomainRuleException>(() => RemediationWorkflow.EnsureManualTransition(RemediationStatus.Open, RemediationStatus.AcceptedRisk,
            "Sistem akan dipensiunkan dalam satu kuartal.", Today.AddDays(1), " ", Today));
    }

    [Fact]
    public void Approval_needs_pending_status_statement_and_evidence_for_every_finding()
    {
        var linked = new[] { "f1", "f2" };
        var partial = new Dictionary<string, IReadOnlyCollection<string>> { ["f1"] = ["e1"] };
        var full = new Dictionary<string, IReadOnlyCollection<string>> { ["f1"] = ["e1"], ["f2"] = ["e2"] };
        const string statement = "Diuji ulang setelah perbaikan; tidak rentan.";
        Assert.Throws<DomainRuleException>(() => RemediationWorkflow.EnsureVerification(RemediationStatus.InProgress, VerificationOutcome.Approved, statement, linked, full));
        Assert.Throws<DomainRuleException>(() => RemediationWorkflow.EnsureVerification(RemediationStatus.PendingVerification, VerificationOutcome.Approved, "oke", linked, full));
        Assert.Throws<DomainRuleException>(() => RemediationWorkflow.EnsureVerification(RemediationStatus.PendingVerification, VerificationOutcome.Approved, statement, linked, partial));
        RemediationWorkflow.EnsureVerification(RemediationStatus.PendingVerification, VerificationOutcome.Approved, statement, linked, full);
        RemediationWorkflow.EnsureVerification(RemediationStatus.PendingVerification, VerificationOutcome.Rejected, statement, linked, partial);
    }

    [Theory]
    [InlineData(ValidationStatus.Confirmed, true)]
    [InlineData(ValidationStatus.RiskAccepted, true)]
    [InlineData(ValidationStatus.NotValidated, false)]
    [InlineData(ValidationStatus.FalsePositive, false)]
    [InlineData(ValidationStatus.NeedsMoreEvidence, false)]
    public void Only_human_validated_findings_can_be_remediated(ValidationStatus status, bool linkable) =>
        Assert.Equal(linkable, RemediationWorkflow.CanLink(status));

    [Theory]
    [InlineData("password = \"hunter2abc\"", "password = \"***\"")]
    [InlineData("api_key: 'sk-abcdefghijklmnopqrstu'", "api_key: '***'")]
    [InlineData("kunci AKIAABCDEFGHIJKLMNOP di log", "kunci *** di log")]
    [InlineData("postgres://admin:s3cr3t@db.example.com/app", "postgres://admin:***@db.example.com/app")]
    [InlineData("Server=x;Password=Abc123;User=sa", "Server=x;Password=***;User=sa")]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz012345", "Authorization: Bearer ***")]
    [InlineData("hubungi budi@example.ac.id", "hubungi [email]")]
    [InlineData("src/api/user.py:42", "src/api/user.py:42")]
    public void Redactor_removes_secrets_and_keeps_report_context(string input, string expected) =>
        Assert.Equal(expected, new ReportRedactor(RedactionOptions.Default).Redact(input).Text);

    [Fact]
    public void Redactor_hides_local_paths_and_limits_excerpts()
    {
        var r = new ReportRedactor(RedactionOptions.Default with { MaxExcerptLines = 5 }, ["/data/ws"]);
        Assert.Equal("[lokal]/files/a.json dan [lokal]/x", r.Redact("/data/ws/files/a.json dan /home/samin/x").Text);
        var excerpt = r.Excerpt(string.Join('\n', Enumerable.Range(1, 40)), isCode: true);
        Assert.Equal(6, excerpt.Text.Split('\n').Length);
        Assert.Contains("truncated", excerpt.Applied);
        var noCode = new ReportRedactor(RedactionOptions.Default with { IncludeCodeSnippets = false }).Excerpt("SELECT 1", isCode: true);
        Assert.Contains("code_removed", noCode.Applied);
    }

    [Fact]
    public void Templates_always_keep_mandatory_sections_in_order()
    {
        var sections = ReportCatalog.Normalize([ReportSection.Conclusion, ReportSection.ExecutiveSummary, ReportSection.Conclusion]);
        Assert.Equal([ReportSection.Cover, ReportSection.ExecutiveSummary, ReportSection.AiDisclosure, ReportSection.Limitations, ReportSection.Conclusion], sections);
        Assert.Equal(17, ReportCatalog.DefaultSections(ReportTemplate.Technical).Count);
        foreach (var t in Enum.GetValues<ReportTemplate>())
        {
            Assert.Superset(ReportCatalog.Mandatory.ToHashSet(), ReportCatalog.DefaultSections(t).ToHashSet());
        }
    }
}
