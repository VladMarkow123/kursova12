"""Майнінг пар для самонавчання A3 (docs/04 §4.3.1) — без ручної розмітки тисяч прикладів.

Позитивні: різні джерела, |Δt| ≤ 6 год, ≥ 2 спільні сутності (або 1 + спільні числа), НЕ передруки.
Складні негативні: спільна сутність, але |Δt| > 72 год (інша подія з тими ж героями) або, з фільтром за змістом,
спільна сутність при низькій змістовій схожості (однакові герої, інша подія).
Змістовий фільтр (--min-cos) потрібен, бо збіг великих літер дає багато хибних «позитивів»: «Зеленський» є майже в
кожній новині. Схожість рахує базова e5 (на GPU, якщо є); пороги — з docs/04 §4.3.1.
Вхід — JSONL з полями id, sourceId, title, lead, publishedAt (dotnet run --project Lab.Cli -- export).
"""

from __future__ import annotations

import argparse
import json
import random
import re
from datetime import datetime
from itertools import combinations
from pathlib import Path

WORD = re.compile(r"[\w'’ʼ-]+", re.UNICODE)
NUMBER = re.compile(r"\d+(?:[.,]\d+)?")
SENTENCE = re.compile(r"(?<=[.!?…])\s+")


def entities(text: str) -> set[str]:
    """Груба евристика, узгоджена з HeuristicEntityExtractor: капіталізовані слова не на початку речення."""
    out: set[str] = set()
    for sentence in SENTENCE.split(text):
        for i, t in enumerate(WORD.findall(sentence)):
            if t.isupper() and len(t) >= 2:
                out.add(t.lower())
            elif i > 0 and t[:1].isupper() and len(t) > 2:
                out.add(t.lower()[:6])
    return out


def shingles(text: str, k: int = 3) -> set[str]:
    words = [w.lower() for w in WORD.findall(text)]
    return {" ".join(words[i : i + k]) for i in range(max(1, len(words) - k + 1))}


def jaccard(a: set, b: set) -> float:
    return len(a & b) / len(a | b) if a and b else 0.0


def embed(docs: list[dict], model_name: str):
    """Нормовані вектори базової e5 (з префіксом «query: », як в інференсі .NET)."""
    import torch
    from sentence_transformers import SentenceTransformer

    device = "cuda" if torch.cuda.is_available() else "cpu"
    print(f"embedding {len(docs)} docs with {model_name} on {device}")
    model = SentenceTransformer(model_name, device=device)
    model.max_seq_length = 128
    return model.encode(["query: " + d["text"] for d in docs], batch_size=64, normalize_embeddings=True,
                        convert_to_numpy=True, show_progress_bar=False)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--corpus", required=True, type=Path)
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--exclude-after", help="ISO-дата: статті з цієї дати (тестовий тиждень) не використовуються")
    ap.add_argument("--max-positives", type=int, default=8000)
    ap.add_argument("--min-cos", type=float, default=0.0,
                    help="мінімальна схожість базової e5 для позитивної пари (0 — фільтр вимкнено)")
    ap.add_argument("--neg-max-cos", type=float, default=0.80,
                    help="з --min-cos: складний негатив зі спільною сутністю й схожістю нижче цього значення")
    ap.add_argument("--neg-cap-cos", type=float, default=0.92,
                    help="негатив із більшою схожістю відкидається: імовірно та сама подія (хибний негатив)")
    ap.add_argument("--embed-model", default="intfloat/multilingual-e5-small")
    ap.add_argument("--seed", type=int, default=42)
    args = ap.parse_args()

    cutoff = datetime.fromisoformat(args.exclude_after) if args.exclude_after else None
    docs = []
    for line in args.corpus.read_text(encoding="utf-8").splitlines():
        d = json.loads(line)
        t = datetime.fromisoformat(d["publishedAt"])
        if cutoff and t.replace(tzinfo=None) >= cutoff:
            continue
        text = f"{d['title']}. {d.get('lead', '')}"
        docs.append({**d, "t": t, "text": text, "ents": entities(text),
                     "nums": set(NUMBER.findall(text)), "sh": shingles(text)})
    docs.sort(key=lambda d: d["t"])
    print(f"documents: {len(docs)}")

    vectors = embed(docs, args.embed_model) if args.min_cos > 0 else None

    by_entity: dict[str, list[int]] = {}
    for i, d in enumerate(docs):
        for e in d["ents"]:
            by_entity.setdefault(e, []).append(i)

    positives, negatives = {}, []
    hardest: dict[str, tuple[float, dict]] = {}   # для кожної статті — найсхожіший за змістом негатив (інша подія)
    for idxs in by_entity.values():
        for i, j in combinations(idxs[-200:], 2):
            a, b = docs[i], docs[j]
            if a["sourceId"] == b["sourceId"]:
                continue
            dt = abs((a["t"] - b["t"]).total_seconds()) / 3600
            shared = len(a["ents"] & b["ents"])
            reprint = jaccard(a["sh"], b["sh"]) >= 0.6
            cos = float(vectors[i] @ vectors[j]) if vectors is not None else None
            if (dt <= 6 and not reprint and (shared >= 2 or (shared >= 1 and a["nums"] & b["nums"]))
                    and (cos is None or cos >= args.min_cos)):
                positives[tuple(sorted((a["id"], b["id"])))] = (a, b)
            elif shared >= 1 and (cos is None or cos <= args.neg_cap_cos) and (
                    dt > 72 or (cos is not None and cos < args.neg_max_cos)):
                negatives.append((a, b))
                if cos is not None:
                    for x, y in ((a, b), (b, a)):
                        if x["id"] not in hardest or cos > hardest[x["id"]][0]:
                            hardest[x["id"]] = (cos, y)

    rng = random.Random(args.seed)
    pos = list(positives.values())
    rng.shuffle(pos)
    pos = pos[: args.max_positives]
    rng.shuffle(negatives)

    args.out.parent.mkdir(parents=True, exist_ok=True)
    with args.out.open("w", encoding="utf-8") as f:
        for k, (a, b) in enumerate(pos):
            row = {"anchor": a["text"], "positive": b["text"], "anchor_id": a["id"], "positive_id": b["id"]}
            if a["id"] in hardest:
                row["negative"] = hardest[a["id"]][1]["text"]      # найважчий негатив для цього якоря
                row["negative_cos"] = round(hardest[a["id"]][0], 3)
            elif k < len(negatives):
                row["negative"] = negatives[k][1]["text"]
            f.write(json.dumps(row, ensure_ascii=False) + "\n")
    hard = sum(1 for r in map(json.loads, args.out.read_text(encoding="utf-8").splitlines()) if r.get("negative_cos"))
    print(f"positives: {len(pos)}, with hardest negative: {hard}, other negatives: {min(len(pos), len(negatives)) - hard} -> {args.out}")


if __name__ == "__main__":
    main()
