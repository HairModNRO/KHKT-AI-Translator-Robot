import io
import os
import wave

import numpy as np
from fastapi import FastAPI, HTTPException, Request, Response
from pydantic import BaseModel
from starlette.concurrency import run_in_threadpool

LANGS = ("vi", "en")


class TranslateIn(BaseModel):
    text: str
    src: str
    tgt: str


class TtsIn(BaseModel):
    text: str
    lang: str


def read_wav(data: bytes) -> np.ndarray:
    with wave.open(io.BytesIO(data)) as w:
        if w.getsampwidth() != 2 or w.getnchannels() != 1 or w.getframerate() != 16000:
            raise ValueError("need 16-bit mono 16 kHz wav")
        return np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16)


def create_app(engines) -> FastAPI:
    app = FastAPI()

    @app.get("/health")
    def health():
        return {"ok": True}

    @app.post("/stt")
    async def stt(request: Request, lang: str | None = None):
        try:
            pcm = read_wav(await request.body())
        except (wave.Error, ValueError, EOFError) as e:
            raise HTTPException(400, str(e))
        if len(pcm) == 0:
            return {"lang": lang or "vi", "text": ""}
        detected, text = await run_in_threadpool(engines.stt, pcm, lang if lang in LANGS else None)
        return {"lang": detected, "text": text}

    @app.post("/translate")
    def translate(body: TranslateIn):
        if body.src not in LANGS or body.tgt not in LANGS:
            raise HTTPException(400, "src/tgt must be vi or en")
        if not body.text.strip():
            return {"text": ""}
        return {"text": engines.translate(body.text, body.src, body.tgt)}

    @app.post("/tts")
    def tts(body: TtsIn):
        if body.lang not in LANGS:
            raise HTTPException(400, "lang must be vi or en")
        if not body.text.strip():
            raise HTTPException(400, "text must not be empty")
        return Response(engines.tts(body.text, body.lang), media_type="audio/wav")

    return app


def build() -> FastAPI:
    from engines import Engines

    return create_app(Engines(os.environ.get("OFFLINE_MODELS", "C:/models"), os.environ.get("WHISPER_MODEL", "small")))
