import re
import unicodedata

_spaces = re.compile(r"\s+")


def normalize(text: str) -> str:
    t = unicodedata.normalize("NFC", text).lower()
    t = "".join(ch if ch.isalnum() else " " for ch in t)
    return _spaces.sub(" ", t).strip()
