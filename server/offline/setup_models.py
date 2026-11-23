import os
import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

PIPER_BASE = "https://huggingface.co/rhasspy/piper-voices/resolve/main/"
PIPER = {
    "vi_VN-vais1000-medium": "vi/vi_VN/vais1000/medium/vi_VN-vais1000-medium",
    "en_US-lessac-medium": "en/en_US/lessac/medium/en_US-lessac-medium",
}
NLLB_CONVERT = [
    "uv", "run", "--with", "torch", "--with", "transformers", "--with", "sentencepiece",
    "ct2-transformers-converter", "--model", "facebook/nllb-200-distilled-600M", "--quantization", "int8", "--low_cpu_mem_usage",
    "--copy_files", "tokenizer.json", "tokenizer_config.json", "special_tokens_map.json", "sentencepiece.bpe.model",
]


def fetch(url: str, dest: Path) -> None:
    if dest.exists():
        return
    print(f"download {url}", flush=True)
    tmp = dest.with_suffix(dest.suffix + ".part")
    with urllib.request.urlopen(url, timeout=60) as resp, open(tmp, "wb") as f:
        shutil.copyfileobj(resp, f)
    tmp.replace(dest)


def main() -> int:
    models = Path(sys.argv[1] if len(sys.argv) > 1 else "C:/models")
    piper = models / "piper"
    piper.mkdir(parents=True, exist_ok=True)
    for name, path in PIPER.items():
        for ext in (".onnx", ".onnx.json"):
            fetch(PIPER_BASE + path + ext, piper / (name + ext))
    from faster_whisper import WhisperModel

    WhisperModel(os.environ.get("WHISPER_MODEL", "small"), device="cpu", compute_type="int8", download_root=str(models / "whisper"))
    nllb = models / "nllb-600m-ct2"
    if not (nllb / "model.bin").exists():
        tmp = models / "nllb-600m-ct2.tmp"
        if tmp.exists():
            shutil.rmtree(tmp)
        subprocess.run(NLLB_CONVERT + ["--output_dir", str(tmp)], check=True, cwd=Path(__file__).resolve().parent)
        if nllb.exists():
            shutil.rmtree(nllb)
        tmp.rename(nllb)
    print("models ready in", models, flush=True)
    return smoke(models)


def smoke(models: Path) -> int:
    from engines import Engines

    e = Engines(str(models), os.environ.get("WHISPER_MODEL", "small"))
    translated = e.translate("Xin chào", "vi", "en")
    wav_bytes = e.tts("Xin chào", "vi")
    print(f"smoke: 'Xin chào' vi->en = {translated!r}; tts wav = {len(wav_bytes)} bytes", flush=True)
    if not translated.strip() or len(wav_bytes) <= 44:
        print("SMOKE CHECK FAILED", file=sys.stderr, flush=True)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
