import json
import sqlite3
from pathlib import Path

import pytest

from phrasebook import normalize

HERE = Path(__file__).resolve().parent.parent
CASES = json.loads((HERE / "normalize_cases.json").read_text(encoding="utf-8"))


@pytest.mark.parametrize("case", CASES, ids=[c["in"] for c in CASES])
def test_normalize_matches_shared_vectors(case):
    assert normalize(case["in"]) == case["out"]


def test_schema_supports_fts5_trigram(tmp_path):
    db = sqlite3.connect(tmp_path / "t.db")
    db.executescript((HERE / "schema.sql").read_text(encoding="utf-8"))
    db.execute(
        "INSERT INTO phrases(vi, en, vi_norm, en_norm, source, weight) VALUES (?,?,?,?,?,?)",
        ("Xin chào", "Hello", "xin chào", "hello", "test", 1.0),
    )
    db.execute("INSERT INTO phrases_fts(phrases_fts) VALUES('rebuild')")
    rows = db.execute(
        "SELECT p.en FROM phrases_fts JOIN phrases p ON p.id = phrases_fts.rowid WHERE phrases_fts MATCH ?",
        ('vi_norm : "chào"',),
    ).fetchall()
    assert rows == [("Hello",)]
