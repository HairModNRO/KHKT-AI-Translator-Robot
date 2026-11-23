import io
import os
import threading
import wave

import numpy as np

NLLB = {"vi": "vie_Latn", "en": "eng_Latn"}
VOICES = {"vi": "vi_VN-vais1000-medium", "en": "en_US-lessac-medium"}


class Engines:
    def __init__(self, models_dir: str, whisper_size: str = "small"):
        import ctranslate2
        from faster_whisper import WhisperModel
        from piper import PiperVoice
        from transformers import NllbTokenizer

        self.whisper = WhisperModel(
            whisper_size, device="cpu", compute_type="int8", download_root=os.path.join(models_dir, "whisper"), local_files_only=True
        )
        nllb_dir = os.path.join(models_dir, "nllb-600m-ct2")
        self.mt = ctranslate2.Translator(nllb_dir, device="cpu", compute_type="int8")
        self.tokenizers = {lang: NllbTokenizer.from_pretrained(nllb_dir, src_lang=code) for lang, code in NLLB.items()}
        self.whisper_lock = threading.Lock()
        self.mt_lock = threading.Lock()
        self.tts_lock = threading.Lock()
        self.voices = {
            lang: PiperVoice.load(os.path.join(models_dir, "piper", f"{name}.onnx")) for lang, name in VOICES.items()
        }

    def stt(self, pcm: np.ndarray, lang: str | None) -> tuple[str, str]:
        with self.whisper_lock:
            return self._stt(pcm, lang)

    def _stt(self, pcm: np.ndarray, lang: str | None) -> tuple[str, str]:
        audio = pcm.astype(np.float32) / 32768.0
        segments, info = self.whisper.transcribe(
            audio, language=lang, beam_size=1, condition_on_previous_text=False, vad_filter=False
        )
        detected = lang or info.language
        if detected not in NLLB:
            probs = dict(info.all_language_probs or [])
            detected = "vi" if probs.get("vi", 0.0) >= probs.get("en", 0.0) else "en"
            segments, _ = self.whisper.transcribe(
                audio, language=detected, beam_size=1, condition_on_previous_text=False, vad_filter=False
            )
        return detected, " ".join(s.text.strip() for s in segments).strip()

    def translate(self, text: str, src: str, tgt: str) -> str:
        tok = self.tokenizers[src]
        tokens = tok.convert_ids_to_tokens(tok.encode(text))
        with self.mt_lock:
            result = self.mt.translate_batch(
                [tokens], target_prefix=[[NLLB[tgt]]], beam_size=2, max_decoding_length=200
            )
        out = result[0].hypotheses[0][1:]
        return tok.decode(tok.convert_tokens_to_ids(out), skip_special_tokens=True)

    def tts(self, text: str, lang: str) -> bytes:
        voice = self.voices[lang]
        buf = io.BytesIO()
        try:
            with self.tts_lock, wave.open(buf, "wb") as w:
                synth = getattr(voice, "synthesize_wav", None)
                if synth is not None:
                    synth(text, w)
                else:
                    w.setnchannels(1)
                    w.setsampwidth(2)
                    w.setframerate(voice.config.sample_rate)
                    voice.synthesize(text, w)
            data = buf.getvalue()
        except wave.Error:
            data = b""
        if len(data) > 44:
            return data
        return silent_wav(voice.config.sample_rate)


def silent_wav(rate: int) -> bytes:
    out = io.BytesIO()
    with wave.open(out, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(b"\x00\x00" * (rate // 10))
    return out.getvalue()
