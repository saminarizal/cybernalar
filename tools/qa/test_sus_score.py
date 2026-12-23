"""Vektor uji perhitungan SUS (nilai buatan untuk memeriksa rumus, bukan jawaban peserta)."""

import pytest

from sus_score import sus


def test_extremes_and_neutral() -> None:
    assert sus([5, 1, 5, 1, 5, 1, 5, 1, 5, 1]) == 100.0
    assert sus([1, 5, 1, 5, 1, 5, 1, 5, 1, 5]) == 0.0
    assert sus([3] * 10) == 50.0
    # ganjil 4,4,5,4,4 -> 3+3+4+3+3 = 16; genap 2,1,2,1,2 -> 3+4+3+4+3 = 17; (16+17)*2,5 = 82,5
    assert sus([4, 2, 4, 1, 5, 2, 4, 1, 4, 2]) == 82.5


def test_invalid_answers_rejected() -> None:
    with pytest.raises(ValueError):
        sus([3] * 9)
    with pytest.raises(ValueError):
        sus([0, 3, 3, 3, 3, 3, 3, 3, 3, 6])
