using CyberNalar.Domain;
using CyberNalar.Domain.Engagements;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Tests;

/// <summary>Aturan invarian docs/03 §5 dan ADR-0004/0006.</summary>
public class EngagementTests
{
    private static AuthorizationRecord Auth() =>
        AuthorizationRecord.Create("Kepala TI", "SK-001/2026", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31));

    [Fact]
    public void Import_is_accepted_only_inside_authorization_window()
    {
        var e = Engagement.Create("Portal Kampus", "Biro TI", Auth(), ["github.com/kampus/portal"]);
        Assert.True(e.AcceptsImportOn(new DateOnly(2026, 12, 19)));
        Assert.False(e.AcceptsImportOn(new DateOnly(2026, 11, 30)));
        Assert.False(e.AcceptsImportOn(new DateOnly(2027, 2, 1)));
    }

    [Fact]
    public void Archived_engagement_refuses_imports()
    {
        var e = Engagement.Create("Portal Kampus", "Biro TI", Auth(), ["github.com/kampus/portal"]);
        e.Archive();
        Assert.False(e.AcceptsImportOn(new DateOnly(2026, 12, 19)));
    }

    [Fact]
    public void Engagement_requires_scope()
    {
        Assert.Throws<DomainRuleException>(() => Engagement.Create("Portal", "Biro TI", Auth(), ["  "]));
    }

    [Theory]
    [InlineData("", "SK-1")]
    [InlineData("Kepala TI", " ")]
    public void Authorization_requires_grantor_and_document(string grantedBy, string document)
    {
        Assert.Throws<DomainRuleException>(() =>
            AuthorizationRecord.Create(grantedBy, document, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1)));
    }

    [Fact]
    public void Authorization_end_cannot_precede_start()
    {
        Assert.Throws<DomainRuleException>(() =>
            AuthorizationRecord.Create("Kepala TI", "SK-1", new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 1)));
    }
}

public class HypothesisTests
{
    private static readonly FeatureAttribution[] Shap = [new("sanitizer_call", -0.4, "shap")];
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Decisive_hypothesis_without_attribution_is_rejected()
    {
        Assert.Throws<DomainRuleException>(() =>
            AiHypothesis.Create(HypothesisLabel.LikelyTruePositive, 0.8, "xaivd", "0.0.1", null, Now));
    }

    [Fact]
    public void Decisive_hypothesis_without_score_is_rejected()
    {
        Assert.Throws<DomainRuleException>(() =>
            AiHypothesis.Create(HypothesisLabel.LikelyFalsePositive, null, "xaivd", "0.0.1", Shap, Now));
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Score_must_be_a_probability(double score)
    {
        Assert.Throws<DomainRuleException>(() =>
            AiHypothesis.Create(HypothesisLabel.LikelyFalsePositive, score, "xaivd", "0.0.1", Shap, Now));
    }

    [Theory]
    [InlineData(HypothesisLabel.InsufficientEvidence)]
    [InlineData(HypothesisLabel.OutOfModelScope)]
    public void Abstain_labels_need_no_attribution(HypothesisLabel label)
    {
        var h = AiHypothesis.Create(label, null, "xaivd", "0.0.1", null, Now);
        Assert.False(h.IsDecisive);
        Assert.Empty(h.Attributions);
    }
}

public class ValidationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ai_hypothesis_never_changes_human_status()
    {
        var a = new FindingAssessment(Guid.NewGuid());
        a.AttachHypothesis(AiHypothesis.Create(HypothesisLabel.LikelyTruePositive, 0.95, "xaivd", "0.0.1",
            [new FeatureAttribution("tainted_param", 0.7, "shap")], Now));
        Assert.Equal(ValidationStatus.NotValidated, a.CurrentStatus);
        Assert.False(a.IsHumanVerified);
    }

    [Fact]
    public void Human_confirmation_requires_reason_and_evidence()
    {
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.Confirmed, "", "Samin", Now, ["ev-1"]));
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.Confirmed, "Input tidak disanitasi", "Samin", Now));

        var a = new FindingAssessment(Guid.NewGuid());
        a.Validate(HumanValidation.Create(ValidationStatus.Confirmed, "Input tidak disanitasi", "Samin", Now, ["ev-1"]));
        Assert.Equal(ValidationStatus.Confirmed, a.CurrentStatus);
        Assert.True(a.IsHumanVerified);
    }

    [Fact]
    public void Not_validated_is_not_a_decision()
    {
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.NotValidated, "reset", "Samin", Now));
    }

    [Fact]
    public void Risk_acceptance_needs_owner_and_future_review_date()
    {
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.RiskAccepted, "Kompensasi WAF", "Samin", Now, reviewOn: new DateOnly(2027, 3, 1)));
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.RiskAccepted, "Kompensasi WAF", "Samin", Now, decisionOwner: "Kepala TI", reviewOn: new DateOnly(2026, 12, 19)));

        var ok = HumanValidation.Create(ValidationStatus.RiskAccepted, "Kompensasi WAF", "Samin", Now,
            decisionOwner: "Kepala TI", reviewOn: new DateOnly(2027, 3, 1));
        Assert.Equal("Kepala TI", ok.DecisionOwner);
    }

    [Fact]
    public void Review_fields_are_only_for_risk_acceptance()
    {
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.FalsePositive, "Kode uji", "Samin", Now, decisionOwner: "Kepala TI"));
    }

    [Fact]
    public void Needs_more_evidence_is_not_verified()
    {
        var a = new FindingAssessment(Guid.NewGuid());
        a.Validate(HumanValidation.Create(ValidationStatus.NeedsMoreEvidence, "Butuh request/response", "Samin", Now));
        Assert.False(a.IsHumanVerified);
    }

    [Fact]
    public void Validation_history_cannot_go_back_in_time()
    {
        var a = new FindingAssessment(Guid.NewGuid());
        a.Validate(HumanValidation.Create(ValidationStatus.FalsePositive, "Kode uji", "Samin", Now));
        Assert.Throws<DomainRuleException>(() =>
            a.Validate(HumanValidation.Create(ValidationStatus.Confirmed, "Dicek ulang", "Samin", Now.AddMinutes(-1), ["ev-2"])));
        Assert.Single(a.History);
    }
}
