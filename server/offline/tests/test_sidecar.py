import io
import wave

import numpy as np
from fastapi.testclient import TestClient

from sidecar import create_app


class FakeEngines:
    def __init__(self):
        self.stt_args = None

    def stt(self, pcm, lang):
        self.stt_args = (len(pcm), lang)
        return (lang or "vi"), "xin chào"

    def translate(self, text, src, tgt):
        return f"{src}->{tgt}:{text}"

    def tts(self, text, lang):
        buf = io.BytesIO()
        with wave.open(buf, "wb") as w:
            w.setnchannels(1)
            w.setsampwidth(2)
            w.setframerate(22050)
            w.writeframes(np.zeros(2205, dtype=np.int16).tobytes())
        return buf.getvalue()


def wav(samples, rate=16000):
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(np.zeros(samples, dtype=np.int16).tobytes())
    return buf.getvalue()


def client():
    e = FakeEngines()
    return TestClient(create_app(e)), e


def test_health():
    c, _ = client()
    assert c.get("/health").json() == {"ok": True}


def test_stt_reads_wav_and_passes_lang():
    c, e = client()
    r = c.post("/stt?lang=en", content=wav(1600), headers={"Content-Type": "audio/wav"})
    assert r.status_code == 200
    assert r.json() == {"lang": "en", "text": "xin chào"}
    assert e.stt_args == (1600, "en")


def test_stt_rejects_bad_audio():
    c, _ = client()
    assert c.post("/stt", content=b"not a wav").status_code == 400
    assert c.post("/stt", content=wav(100, rate=8000)).status_code == 400


def test_translate():
    c, _ = client()
    r = c.post("/translate", json={"text": "hi", "src": "en", "tgt": "vi"})
    assert r.json() == {"text": "en->vi:hi"}
    assert c.post("/translate", json={"text": "hi", "src": "fr", "tgt": "vi"}).status_code == 400


def test_tts_returns_wav():
    c, _ = client()
    r = c.post("/tts", json={"text": "hello", "lang": "en"})
    assert r.status_code == 200
    assert r.headers["content-type"] == "audio/wav"
    with wave.open(io.BytesIO(r.content)) as w:
        assert w.getframerate() == 22050
    assert c.post("/tts", json={"text": "x", "lang": "de"}).status_code == 400


def test_empty_text_handling():
    c, _ = client()
    assert c.post("/tts", json={"text": "  ", "lang": "en"}).status_code == 400
    assert c.post("/translate", json={"text": " ", "src": "en", "tgt": "vi"}).json() == {"text": ""}


def test_stt_zero_samples_skips_engine():
    c, e = client()
    r = c.post("/stt?lang=en", content=wav(0))
    assert r.json() == {"lang": "en", "text": ""}
    assert c.post("/stt", content=wav(0)).json() == {"lang": "vi", "text": ""}
    assert e.stt_args is None
