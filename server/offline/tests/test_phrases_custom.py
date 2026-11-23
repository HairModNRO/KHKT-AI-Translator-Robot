import json
from pathlib import Path

from build_phrasebook import keep
from phrasebook import normalize

DIR = Path(__file__).resolve().parent.parent / "phrases_custom"
MINIMUM = {
    "greetings": 250, "shopping_prices": 400, "bargaining": 250, "payment": 200,
    "food_drink": 300, "directions": 300, "transport": 250, "hotel": 200,
    "numbers_time": 250, "help_emergency": 200, "small_talk": 300, "polite_phrases": 200,
}


def load():
    return {f.stem: json.loads(f.read_text(encoding="utf-8")) for f in DIR.glob("*.json")}


def test_every_topic_has_enough_pairs():
    files = load()
    for topic, n in MINIMUM.items():
        assert topic in files, f"missing {topic}.json"
        assert len(files[topic]) >= n, f"{topic}: {len(files[topic])} < {n}"


def test_pairs_are_valid_and_unique():
    seen = set()
    for topic, items in load().items():
        for item in items:
            assert set(item) == {"topic", "vi", "en"}, item
            assert item["topic"] == topic, item
            assert keep(item["vi"], item["en"]) is not None, item
            key = normalize(item["vi"])
            assert key not in seen, f"duplicate: {item['vi']}"
            seen.add(key)
