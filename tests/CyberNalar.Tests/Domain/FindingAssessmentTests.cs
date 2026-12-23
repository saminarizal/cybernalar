using CyberNalar.Domain;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Tests;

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
            HumanValidation.Create(ValidationStatus.RiskAccepted, "Dikompensasi aturan WAF sampai rilis 2.5", "Samin", Now, reviewOn: new DateOnly(2027, 3, 1)));
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.RiskAccepted, "Dikompensasi aturan WAF sampai rilis 2.5", "Samin", Now, decisionOwner: "Kepala TI", reviewOn: new DateOnly(2026, 12, 19)));

        var ok = HumanValidation.Create(ValidationStatus.RiskAccepted, "Dikompensasi aturan WAF sampai rilis 2.5", "Samin", Now,
            decisionOwner: "Kepala TI", reviewOn: new DateOnly(2027, 3, 1));
        Assert.Equal("Kepala TI", ok.DecisionOwner);
    }

    [Fact]
    public void Review_fields_are_only_for_risk_acceptance()
    {
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.FalsePositive, "Berkas hanya dipakai di kode uji unit", "Samin", Now, decisionOwner: "Kepala TI"));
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
        a.Validate(HumanValidation.Create(ValidationStatus.FalsePositive, "Berkas hanya dipakai di kode uji unit", "Samin", Now));
        Assert.Throws<DomainRuleException>(() =>
            a.Validate(HumanValidation.Create(ValidationStatus.Confirmed, "Dicek ulang dengan payload yang berhasil", "Samin", Now.AddMinutes(-1), ["ev-2"])));
        Assert.Single(a.History);
    }

    [Theory]
    [InlineData(ValidationStatus.Confirmed)]
    [InlineData(ValidationStatus.FalsePositive)]
    [InlineData(ValidationStatus.NotApplicable)]
    public void Important_statuses_require_a_justification_of_twenty_characters(ValidationStatus status)
    {
        var ex = Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(status, "terlalu pendek", "Samin", Now, ["ev-1"]));
        Assert.Contains("20 characters", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_statuses_accept_a_short_note()
    {
        var review = HumanValidation.Create(ValidationStatus.UnderReview, "Ditinjau", "Samin", Now);
        Assert.Equal(ValidationStatus.UnderReview, review.Status);
        Assert.False(ValidationPolicy.IsDecided(ValidationStatus.UnderReview));
    }

    [Fact]
    public void Duplicate_requires_another_primary_finding()
    {
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.Duplicate, "Lokasi dan CWE sama dengan FND-0007", "Samin", Now));
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.Duplicate, "Lokasi dan CWE sama dengan FND-0007", "Samin", Now, duplicateOfFindingId: "f1", findingId: "f1"));
        Assert.Throws<DomainRuleException>(() =>
            HumanValidation.Create(ValidationStatus.FalsePositive, "Berkas hanya dipakai di kode uji unit", "Samin", Now, duplicateOfFindingId: "f2"));
        var ok = HumanValidation.Create(ValidationStatus.Duplicate, "Lokasi dan CWE sama dengan FND-0007", "Samin", Now, duplicateOfFindingId: "f2", findingId: "f1");
        Assert.Equal("f2", ok.DuplicateOfFindingId);
    }

    [Fact]
    public void Fixed_verified_needs_prior_confirmation_and_same_decision_is_not_repeated()
    {
        var a = new FindingAssessment(Guid.NewGuid());
        Assert.Throws<DomainRuleException>(() =>
            a.Validate(HumanValidation.Create(ValidationStatus.FixedVerified, "Asesmen ulang tidak lagi melaporkan hasil", "Samin", Now, ["ev-9"])));
        a.Validate(HumanValidation.Create(ValidationStatus.Confirmed, "Payload ' OR 1=1 mengembalikan semua baris", "Samin", Now, ["ev-1"]));
        Assert.Throws<DomainRuleException>(() =>
            a.Validate(HumanValidation.Create(ValidationStatus.Confirmed, "Dikonfirmasi ulang oleh analis kedua", "Rina", Now.AddMinutes(1), ["ev-1"])));
        a.Validate(HumanValidation.Create(ValidationStatus.FixedVerified, "Asesmen ulang tidak lagi melaporkan hasil", "Samin", Now.AddMinutes(2), ["ev-9"]));
        Assert.Equal(2, a.History.Count);
    }

    [Fact]
    public void Every_status_has_a_readable_label()
    {
        var statuses = Enum.GetValues<ValidationStatus>();
        foreach (var status in statuses)
        {
            var label = ValidationPolicy.Label(status);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.DoesNotContain("_", label, StringComparison.Ordinal);
            Assert.True(char.IsUpper(label[0]), label);
        }
        Assert.Equal(statuses.Length, statuses.Select(ValidationPolicy.Label).Distinct(StringComparer.Ordinal).Count());
    }
}
