from __future__ import annotations

from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from app.api.v1.capabilities import CAPABILITIES
from app.application import create_app
from app.config.settings import EngineSettings
from app.core.security import new_session_token
from app.plugins.contracts import Attribution, Hypothesis, HypothesisLabel

HOST = "127.0.0.1:50001"


def test_capabilities_endpoint_reports_planned_modules_honestly(tmp_path: Path) -> None:
    token = new_session_token()
    client = TestClient(
        create_app(EngineSettings(data_dir=tmp_path), token, [HOST]), base_url=f"http://{HOST}"
    )
    body = client.get("/v1/capabilities", headers={"Authorization": f"Bearer {token}"}).json()
    by_id = {c["id"]: c for c in body["capabilities"]}
    available = {k for k, c in by_id.items() if c["status"] == "available"}
    assert available == {
        "engine.core",
        "import.sarif",
        "import.tools",
        "correlate",
        "tools.detect",
        "validation",
        "prioritize",
        "ai.providers",
        "ai.analysis",
        "kb.rag",
        "lab",
    }
    # Modul yang belum dibangun tetap dilaporkan "planned", tidak pernah sebagai tersedia.
    for planned in ("import.gitleaks", "enrich", "hypothesis.xaivd", "report"):
        assert by_id[planned]["status"] == "planned"


def test_capability_ids_are_unique_and_phases_are_ordered() -> None:
    ids = [c.id for c in CAPABILITIES]
    assert len(ids) == len(set(ids))
    assert all(1 <= c.phase <= 9 for c in CAPABILITIES)


SHAP = (Attribution(feature="sanitizer_call", weight=-0.4, method="shap"),)


def test_decisive_hypothesis_requires_attributions() -> None:
    with pytest.raises(ValueError, match="attributions"):
        Hypothesis(HypothesisLabel.LIKELY_TRUE_POSITIVE, "xaivd", "0.0.1", score=0.8)


def test_decisive_hypothesis_requires_score() -> None:
    with pytest.raises(ValueError, match="score"):
        Hypothesis(HypothesisLabel.LIKELY_FALSE_POSITIVE, "xaivd", "0.0.1", attributions=SHAP)


@pytest.mark.parametrize("score", [-0.01, 1.01])
def test_score_must_be_probability(score: float) -> None:
    with pytest.raises(ValueError, match=r"\[0, 1\]"):
        Hypothesis(HypothesisLabel.LIKELY_FALSE_POSITIVE, "xaivd", "0.0.1", score=score, attributions=SHAP)


def test_hypothesis_must_name_model() -> None:
    with pytest.raises(ValueError, match="model"):
        Hypothesis(HypothesisLabel.INSUFFICIENT_EVIDENCE, "", "0.0.1")


@pytest.mark.parametrize("label", [HypothesisLabel.INSUFFICIENT_EVIDENCE, HypothesisLabel.OUT_OF_MODEL_SCOPE])
def test_abstain_labels_need_no_attribution(label: HypothesisLabel) -> None:
    h = Hypothesis(label, "xaivd", "0.0.1")
    assert h.attributions == ()


def test_valid_decisive_hypothesis() -> None:
    h = Hypothesis(HypothesisLabel.LIKELY_FALSE_POSITIVE, "xaivd", "0.0.1", score=0.73, attributions=SHAP)
    assert h.label is HypothesisLabel.LIKELY_FALSE_POSITIVE
