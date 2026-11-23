import io
import types
import wave

from engines import Engines


class SilentVoice:
    config = types.SimpleNamespace(sample_rate=22050)

    def synthesize_wav(self, text, w):
        pass


def test_tts_without_audio_returns_100ms_silence():
    e = Engines.__new__(Engines)
    import threading

    e.tts_lock = threading.Lock()
    e.voices = {"en": SilentVoice()}
    data = e.tts("?!", "en")
    with wave.open(io.BytesIO(data)) as w:
        assert (w.getnchannels(), w.getsampwidth(), w.getframerate(), w.getnframes()) == (1, 2, 22050, 2205)
