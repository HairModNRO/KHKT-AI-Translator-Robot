import argparse
import json
import math
import os
import sqlite3
import sys
import shutil
import urllib.request
import zipfile
from pathlib import Path
from typing import Iterable, Iterator

from phrasebook import normalize

HERE = Path(__file__).resolve().parent
SCHEMA = (HERE / "schema.sql").read_text(encoding="utf-8")
OPUS_API = "https://opus.nlpl.eu/opusapi/?source=en&target=vi&corpus={corpus}&preprocessing=moses&version=latest"
CORPORA = {"tatoeba": "Tatoeba", "opensubtitles": "OpenSubtitles"}
BONUS = {"custom": 3.0, "tatoeba": 2.0, "extra": 1.0, "opensubtitles": 0.0}
SPEC_TARGET = 200000
BATCH = 20000
PROGRESS = 1000000


def basic(vi: str, en: str) -> tuple[str, str] | None:
    if "\ufffd" in vi or "\ufffd" in en:
        return None
    vn, ennorm = normalize(vi), normalize(en)
    if not vn or not ennorm:
        return None
    return vn, ennorm


def keep(vi: str, en: str) -> tuple[str, str] | None:
    k = basic(vi, en)
    if k is None:
        return None
    if not (1 <= len(k[0].split()) <= 15 and 1 <= len(k[1].split()) <= 15):
        return None
    ratio = len(vi.strip()) / max(1, len(en.strip()))
    if not (0.4 <= ratio <= 2.5):
        return None
    return k


def read_moses_zip(path: Path) -> Iterator[tuple[str, str]]:
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        stems = [n[:-3] for n in names if n.endswith(".en") and n[:-3] + ".vi" in names]
        if len(stems) != 1:
            raise ValueError(f"{path}: expected exactly one .en/.vi pair with the same stem, members: {names}")
        with z.open(stems[0] + ".en") as fe, z.open(stems[0] + ".vi") as fv:
            count = 0
            while True:
                le, lv = fe.readline(), fv.readline()
                if not le and not lv:
                    return
                if not le or not lv:
                    extra = 1 + sum(1 for _ in (fv if not le else fe))
                    en_n, vi_n = (count, count + extra) if not le else (count + extra, count)
                    raise ValueError(f"{path}: misaligned corpus, {en_n} English lines vs {vi_n} Vietnamese lines")
                count += 1
                yield lv.decode("utf-8", "replace").strip(), le.decode("utf-8", "replace").strip()


def read_custom_dir(path: Path) -> Iterator[tuple[str, str]]:
    for f in sorted(path.glob("*.json")):
        for item in json.loads(f.read_text(encoding="utf-8")):
            yield item["vi"].strip(), item["en"].strip()


def read_tsv(path: Path) -> Iterator[tuple[str, str]]:
    with path.open(encoding="utf-8") as f:
        for line in f:
            parts = line.rstrip("\n").split("\t")
            if len(parts) >= 2:
                yield parts[0].strip(), parts[1].strip()


def opus_zip_url(corpus: str) -> str:
    with urllib.request.urlopen(OPUS_API.format(corpus=corpus), timeout=60) as r:
        data = json.load(r)
    for c in data.get("corpora", []):
        url = c.get("url", "")
        if url.endswith(".zip") and "/moses/" in url:
            return url
    raise RuntimeError(f"OPUS has no moses zip for {corpus}")


def valid_zip(path: Path) -> bool:
    try:
        with zipfile.ZipFile(path) as z:
            return z.testzip() is None
    except (zipfile.BadZipFile, OSError):
        return False


def download(corpus: str, cache: Path) -> Path:
    cache.mkdir(parents=True, exist_ok=True)
    dest = cache / f"{corpus}.en-vi.zip"
    if dest.exists() and not valid_zip(dest):
        print(f"cached {dest} is corrupt, re-downloading", flush=True)
        dest.unlink()
    if not dest.exists():
        url = opus_zip_url(corpus)
        print(f"download {url}", flush=True)
        tmp = dest.with_suffix(".part")
        tmp.unlink(missing_ok=True)
        try:
            with urllib.request.urlopen(url, timeout=60) as resp, open(tmp, "wb") as f:
                shutil.copyfileobj(resp, f)
            if not valid_zip(tmp):
                raise RuntimeError(f"downloaded file from {url} is not a valid zip")
            tmp.replace(dest)
        except BaseException:
            tmp.unlink(missing_ok=True)
            raise
    return dest


def filtered(source: str, pairs: Iterable[tuple[str, str]]) -> Iterator[tuple[str, str, str, str]]:
    for vi, en in pairs:
        k = keep(vi, en) if source == "opensubtitles" else basic(vi, en)
        if k is not None:
            yield k[0], k[1], vi.strip(), en.strip()


class Reread:
    def __init__(self, read, path: Path):
        self.read, self.path = read, path

    def __iter__(self) -> Iterator[tuple[str, str]]:
        return iter(self.read(self.path))


def build(sources: list[tuple[str, Iterable[tuple[str, str]]]], out: Path, target: int) -> int:
    staging = out.with_name(out.name + ".staging")
    tmp_out = out.with_name(out.name + ".tmp")
    for f in (staging, tmp_out):
        f.unlink(missing_ok=True)
    st = sqlite3.connect(staging)
    st.execute("PRAGMA cache_size=-262144")
    final = None
    try:
        st.create_function("weight", 2, lambda b, n: b + math.log1p(n), deterministic=True)
        st.execute("PRAGMA journal_mode=OFF")
        st.execute("PRAGMA synchronous=OFF")
        st.execute("CREATE TABLE c(h INTEGER PRIMARY KEY, n INTEGER NOT NULL, b REAL NOT NULL, seq INTEGER NOT NULL)")
        st.execute(
            "CREATE TABLE pick(h INTEGER PRIMARY KEY, vi TEXT NOT NULL, en TEXT NOT NULL,"
            " vi_norm TEXT NOT NULL, en_norm TEXT NOT NULL, source TEXT NOT NULL, b REAL NOT NULL)"
        )
        count = (
            "INSERT INTO c(h, n, b, seq) VALUES (?,1,?,?) "
            "ON CONFLICT(h) DO UPDATE SET n = n + 1, b = max(b, excluded.b)"
        )
        seq = 0
        for source, pairs in sources:
            batch = []
            for i, k in enumerate(filtered(source, pairs), 1):
                seq += 1
                batch.append((hash(k[:2]), BONUS[source], seq))
                if len(batch) >= BATCH:
                    st.executemany(count, batch)
                    st.commit()
                    batch.clear()
                if i % PROGRESS == 0:
                    print(f"{source}: counted {i} pairs", flush=True)
            if batch:
                st.executemany(count, batch)
                st.commit()
        top = {h for (h,) in st.execute("SELECT h FROM c ORDER BY weight(b, n) DESC, seq LIMIT ?", (target,))}
        pick = (
            "INSERT INTO pick(h, vi, en, vi_norm, en_norm, source, b) VALUES (?,?,?,?,?,?,?) "
            "ON CONFLICT(h) DO UPDATE SET vi = excluded.vi, en = excluded.en, source = excluded.source, b = excluded.b "
            "WHERE excluded.b > pick.b"
        )
        for source, pairs in sources:
            batch = []
            for k in filtered(source, pairs):
                h = hash(k[:2])
                if h in top:
                    batch.append((h, k[2], k[3], k[0], k[1], source, BONUS[source]))
                if len(batch) >= BATCH:
                    st.executemany(pick, batch)
                    st.commit()
                    batch.clear()
            if batch:
                st.executemany(pick, batch)
                st.commit()
        final = sqlite3.connect(tmp_out)
        final.executescript(SCHEMA)
        rows = st.execute(
            "SELECT p.vi, p.en, p.vi_norm, p.en_norm, p.source, weight(p.b, c.n) FROM pick p JOIN c ON c.h = p.h"
            " ORDER BY weight(p.b, c.n) DESC, c.seq"
        )
        n = 0
        while True:
            chunk = rows.fetchmany(BATCH)
            if not chunk:
                break
            final.executemany(
                "INSERT INTO phrases(vi, en, vi_norm, en_norm, source, weight) VALUES (?,?,?,?,?,?)", chunk
            )
            n += len(chunk)
        final.execute("INSERT INTO phrases_fts(phrases_fts) VALUES('rebuild')")
        final.commit()
        final.close()
        final = None
        st.close()
        st = None
        os.replace(tmp_out, out)
        return n
    finally:
        if final is not None:
            final.close()
        if st is not None:
            st.close()
        staging.unlink(missing_ok=True)
        tmp_out.unlink(missing_ok=True)


def main(argv: list[str]) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--out", type=Path, default=Path("C:/models/phrasebook.db"))
    p.add_argument("--cache", type=Path, default=Path("C:/models/opus"))
    p.add_argument("--target", type=int, default=250000)
    p.add_argument("--extra", action="append", default=[], help="name=path.tsv (vi<TAB>en)")
    p.add_argument("--offline", action="store_true", help="use zips already in --cache")
    a = p.parse_args(argv)
    sources: list[tuple[str, Iterable[tuple[str, str]]]] = [("custom", Reread(read_custom_dir, HERE / "phrases_custom"))]
    for key, corpus in CORPORA.items():
        z = a.cache / f"{corpus}.en-vi.zip"
        if not a.offline:
            z = download(corpus, a.cache)
        elif z.exists() and not valid_zip(z):
            print(f"error: cached {z} is corrupt; delete it and rerun without --offline", flush=True)
            return 2
        if z.exists():
            sources.append((key, Reread(read_moses_zip, z)))
        else:
            print(f"skip {corpus}: {z} missing", flush=True)
    for spec in a.extra:
        _, path = spec.split("=", 1)
        sources.append(("extra", Reread(read_tsv, Path(path))))
    n = build(sources, a.out, a.target)
    print(f"wrote {n} phrases to {a.out}", flush=True)
    if n < SPEC_TARGET:
        print(f"warning: only {n} phrases written, spec target is {SPEC_TARGET}", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
