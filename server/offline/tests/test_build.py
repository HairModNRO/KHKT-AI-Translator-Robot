import json
import math
import sqlite3
import zipfile

import pytest

from build_phrasebook import Reread, build, keep, read_custom_dir, read_moses_zip, read_tsv, valid_zip


def test_keep_filters_length_and_ratio():
    assert keep("Xin chào", "Hello") == ("xin chào", "hello")
    assert keep("", "Hello") is None
    assert keep("...", "Hello") is None
    assert keep(" ".join(["từ"] * 16), "word") is None
    assert keep("Có", "This sentence is very much longer than the source") is None


def test_read_moses_zip(tmp_path):
    z = tmp_path / "c.zip"
    with zipfile.ZipFile(z, "w") as f:
        f.writestr("X.en-vi.en", "Hello\nThank you\n")
        f.writestr("X.en-vi.vi", "Xin chào\nCảm ơn\n")
    assert list(read_moses_zip(z)) == [("Xin chào", "Hello"), ("Cảm ơn", "Thank you")]


def test_read_custom_dir_and_tsv(tmp_path):
    d = tmp_path / "custom"
    d.mkdir()
    (d / "greet.json").write_text(json.dumps([{"topic": "greet", "vi": "Chào anh", "en": "Hi"}]), encoding="utf-8")
    assert list(read_custom_dir(d)) == [("Chào anh", "Hi")]
    t = tmp_path / "x.tsv"
    t.write_text("Tạm biệt\tGoodbye\nbad line\n", encoding="utf-8")
    assert list(read_tsv(t)) == [("Tạm biệt", "Goodbye")]


def test_build_ranks_dedupes_and_limits(tmp_path):
    out = tmp_path / "p.db"
    subs = [("Cảm ơn", "Thank you")] * 3 + [("Đi thôi", "Let's go"), ("Hiếm", "Rare")]
    n = build(
        [
            ("custom", [("Xin chào", "Hello"), ("Xin chào!", "Hello.")]),
            ("tatoeba", [("Cảm ơn", "Thank you")]),
            ("opensubtitles", subs),
        ],
        out,
        target=3,
    )
    assert n == 3
    db = sqlite3.connect(out)
    rows = db.execute("SELECT vi_norm, en_norm, source FROM phrases ORDER BY weight DESC").fetchall()
    assert rows[0] == ("xin chào", "hello", "custom")
    assert ("cảm ơn", "thank you", "tatoeba") in rows
    assert ("hiếm", "rare", "opensubtitles") not in rows
    hit = db.execute(
        "SELECT p.en FROM phrases_fts JOIN phrases p ON p.id = phrases_fts.rowid WHERE phrases_fts MATCH ?",
        ('vi_norm : "chào"',),
    ).fetchall()
    assert hit == [("Hello",)]


def test_build_weight_is_bonus_plus_log_count(tmp_path):
    out = tmp_path / "p.db"
    build([("opensubtitles", [("Cảm ơn", "Thank you")] * 3), ("tatoeba", [("Cảm ơn", "Thank you")])], out, target=10)
    db = sqlite3.connect(out)
    assert db.execute("SELECT source, weight FROM phrases").fetchall() == [("tatoeba", 2.0 + math.log1p(4))]
    assert not (tmp_path / "p.db.staging").exists()


def test_moses_misaligned_raises(tmp_path):
    z = tmp_path / "c.zip"
    with zipfile.ZipFile(z, "w") as f:
        f.writestr("X.en-vi.en", "Hello\nThank you\nBye\n")
        f.writestr("X.en-vi.vi", "Xin chào\nCảm ơn\n")
    with pytest.raises(ValueError, match=r"c\.zip.*3 English.*2 Vietnamese"):
        list(read_moses_zip(z))


def test_moses_member_pairing(tmp_path):
    z = tmp_path / "c.zip"
    with zipfile.ZipFile(z, "w") as f:
        f.writestr("A.en-vi.en", "Hello\n")
        f.writestr("B.en-vi.vi", "Xin chào\n")
    with pytest.raises(ValueError, match=r"A\.en-vi\.en"):
        list(read_moses_zip(z))
    ok = tmp_path / "ok.zip"
    with zipfile.ZipFile(ok, "w") as f:
        f.writestr("README", "x")
        f.writestr("Q.en-vi.en", "Hello\n")
        f.writestr("Q.en-vi.vi", "Xin chào\n")
        f.writestr("Q.en-vi.xml", "x")
    assert list(read_moses_zip(ok)) == [("Xin chào", "Hello")]


def test_keep_rejects_replacement_char():
    assert keep("Xin ch\ufffdo", "Hello") is None
    assert keep("Xin chào", "Hel\ufffdlo") is None


def test_build_length_ratio_only_for_opensubtitles(tmp_path):
    out = tmp_path / "p.db"
    build(
        [
            ("tatoeba", [(" ".join(["từ"] * 20), " ".join(["word"] * 20))]),
            ("custom", [(" ".join(["chữ"] * 20), " ".join(["text"] * 20))]),
            ("opensubtitles", [(" ".join(["số"] * 20), " ".join(["num"] * 20))]),
        ],
        out,
        target=10,
    )
    db = sqlite3.connect(out)
    assert sorted(r[0] for r in db.execute("SELECT source FROM phrases")) == ["custom", "tatoeba"]


def test_build_drops_replacement_char_from_tatoeba(tmp_path):
    out = tmp_path / "p.db"
    build(
        [("tatoeba", [("Xin ch�o", "Hello"), ("Xin chào", "Hel�lo"), ("Xin chào", "Hi")])],
        out,
        target=10,
    )
    db = sqlite3.connect(out)
    assert db.execute("SELECT vi, en FROM phrases").fetchall() == [("Xin chào", "Hi")]


def test_failed_build_leaves_existing_out(tmp_path):
    out = tmp_path / "p.db"
    out.write_bytes(b"old")

    def boom():
        yield "Xin chào", "Hello"
        raise RuntimeError("boom")

    with pytest.raises(RuntimeError):
        build([("custom", boom())], out, target=5)
    assert out.read_bytes() == b"old"
    assert [p.name for p in tmp_path.iterdir()] == ["p.db"]


def test_valid_zip_rejects_corrupt_cache(tmp_path):
    bad = tmp_path / "bad.zip"
    bad.write_bytes(b"not a zip")
    assert not valid_zip(bad)
    good = tmp_path / "good.zip"
    with zipfile.ZipFile(good, "w") as f:
        f.writestr("a", "b")
    assert valid_zip(good)


def test_build_reads_zip_sources_twice(tmp_path):
    z = tmp_path / "c.zip"
    with zipfile.ZipFile(z, "w") as f:
        f.writestr("X.en-vi.en", "Thank you\nThank you\nRare\n")
        f.writestr("X.en-vi.vi", "Cảm ơn\nCảm ơn\nHiếm\n")
    out = tmp_path / "p.db"
    assert build([("opensubtitles", Reread(read_moses_zip, z))], out, target=1) == 1
    db = sqlite3.connect(out)
    assert db.execute("SELECT vi, en, weight FROM phrases").fetchall() == [("Cảm ơn", "Thank you", math.log1p(2))]
