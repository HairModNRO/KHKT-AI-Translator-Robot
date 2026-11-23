# Offline sidecar

All commands from `server/offline`, with the venv on drive C:

    export UV_PROJECT_ENVIRONMENT="C:/models/offline-venv"
    uv sync
    uv run python setup_models.py C:/models          # Piper voices, Whisper small, NLLB-600M (int8)
    uv run python build_phrasebook.py --out C:/models/phrasebook.db --cache C:/models/opus
    uv run uvicorn sidecar:build --factory --host 127.0.0.1 --port 8100

Tests: `uv run pytest -q`

Server (from `server/`, so the sidecar and the .NET server are started separately):

    cd .. && dotnet run --project src/TranslatorProxy --no-launch-profile -- --Gemini:Enabled=true --Offline:Enabled=true

Notes:

- Stop the server before rebuilding `phrasebook.db` (Windows file lock on the open database).
- The "DB cau: N cap" log line appears on the first utterance (the phrase book is created lazily), not at startup.
- `setup_models.py` ends with a smoke check (translates "Xin chao" and synthesizes a wav) and exits non-zero if it fails.

Disk use and cleanup (everything lives on drive C:):

- `C:/models/offline-venv` and the uv cache (torch, only needed for the NLLB conversion; `uv cache clean torch` frees it afterwards).
- `%USERPROFILE%/.cache/huggingface` holds the original NLLB checkpoint (~2.5 GB); it can be deleted once `C:/models/nllb-600m-ct2` exists.
- `C:/models/opus/*.zip` can be deleted after `phrasebook.db` is built.
