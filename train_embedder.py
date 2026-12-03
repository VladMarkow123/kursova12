"""A3: доменна адаптація multilingual-e5-small на змайнених парах (MultipleNegativesRankingLoss).

Префікс "query: " узгоджений з інференсом у .NET (E5OnnxEmbedder.Prefix).

Власний цикл навчання на PyTorch замість sentence-transformers.fit (API змінюється між версіями). Особливості:
  * пари групуються в «події» (зв'язні компоненти за id статей); у пакеті — не більше однієї пари з події,
    інакше «негативом» опиняється та сама подія;
  * вклад однієї події за епоху обмежено (--per-component), щоб кілька гучних подій не домінували;
  * валідація — окремі події (10 %), яких немає в навчанні: AUC і точність «позитив ближчий за негатив»
    для базової моделі й після кожної епохи; зберігається найкраща за AUC.
Метрики валідації обчислено на парах, змайнених тими самими правилами, що й навчальні, тому вони лише перевіряють,
що модель не зіпсована; доказом якості вони не є (потрібна ручна розмітка).
"""

from __future__ import annotations

import argparse
import json
import random
from collections import defaultdict
from pathlib import Path

import numpy as np
import torch
import torch.nn.functional as F
from sentence_transformers import SentenceTransformer

PREFIX = "query: "


def components(rows: list[dict]) -> dict[int, int]:
    """Номер події для кожного рядка: зв'язні компоненти за id статей позитивних пар."""
    parent: dict[str, str] = {}

    def find(x: str) -> str:
        parent.setdefault(x, x)
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    for r in rows:
        parent[find(r["anchor_id"])] = find(r["positive_id"])
    ids: dict[str, int] = {}
    return {i: ids.setdefault(find(r["anchor_id"]), len(ids)) for i, r in enumerate(rows)}


def encode(model: SentenceTransformer, texts: list[str], device: str) -> torch.Tensor:
    features = {k: v.to(device) if torch.is_tensor(v) else v
                for k, v in model.tokenize([PREFIX + t for t in texts]).items()}
    return F.normalize(model(features)["sentence_embedding"].float(), dim=-1)


@torch.no_grad()
def evaluate(model: SentenceTransformer, rows: list[dict], device: str) -> dict:
    model.eval()
    pos, neg = [], []
    for i in range(0, len(rows), 64):
        chunk = rows[i : i + 64]
        with torch.autocast(device, dtype=torch.bfloat16, enabled=device == "cuda"):
            a = encode(model, [r["anchor"] for r in chunk], device)
            p = encode(model, [r["positive"] for r in chunk], device)
            n = encode(model, [r["negative"] for r in chunk], device)
        pos += (a * p).sum(-1).tolist()
        neg += (a * n).sum(-1).tolist()
    pos_a, neg_a = np.array(pos), np.array(neg)
    auc = float((pos_a[:, None] > neg_a[None, :]).mean() + 0.5 * (pos_a[:, None] == neg_a[None, :]).mean())
    return {"auc": round(auc, 4), "pair_accuracy": round(float((pos_a > neg_a).mean()), 4),
            "mean_pos_cos": round(float(pos_a.mean()), 4), "mean_neg_cos": round(float(neg_a.mean()), 4)}


def make_batches(rows: list[dict], comp: dict[int, int], idx: list[int], batch: int, per_comp: int,
                 rng: random.Random) -> list[list[int]]:
    """Пакети, де кожна подія трапляється не більше одного разу; вклад події обмежено per_comp парами."""
    by_comp: dict[int, list[int]] = defaultdict(list)
    for i in idx:
        by_comp[comp[i]].append(i)
    picked = []
    for members in by_comp.values():
        rng.shuffle(members)
        picked += members[:per_comp]
    rng.shuffle(picked)

    batches: list[list[int]] = []
    pending = picked
    while pending:
        current: list[int] = []
        used: set[int] = set()
        rest: list[int] = []
        for i in pending:
            if len(current) < batch and comp[i] not in used:
                current.append(i)
                used.add(comp[i])
            else:
                rest.append(i)
        batches.append(current)
        if len(rest) == len(pending):   # лишилися лише пари з подій, що вже є в пакеті
            break
        pending = rest
    return [b for b in batches if len(b) >= 8]   # зовсім малі пакети дають слабкі in-batch негативи


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--pairs", required=True, type=Path)
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--base", default="intfloat/multilingual-e5-small")
    ap.add_argument("--epochs", type=int, default=3)
    ap.add_argument("--batch", type=int, default=32)
    ap.add_argument("--lr", type=float, default=2e-5)
    ap.add_argument("--scale", type=float, default=20.0, help="температура MNRL (1/τ)")
    ap.add_argument("--per-component", type=int, default=6)
    ap.add_argument("--val-frac", type=float, default=0.1)
    ap.add_argument("--seed", type=int, default=42)
    args = ap.parse_args()

    random.seed(args.seed)
    rng = random.Random(args.seed)
    torch.manual_seed(args.seed)
    device = "cuda" if torch.cuda.is_available() else "cpu"

    rows = [json.loads(line) for line in args.pairs.read_text(encoding="utf-8").splitlines()]
    rows = [r for r in rows if "negative" in r]
    comp = components(rows)
    comp_ids = sorted(set(comp.values()))
    rng.shuffle(comp_ids)
    val_comps = set(comp_ids[: max(1, int(len(comp_ids) * args.val_frac))])
    train_idx = [i for i in range(len(rows)) if comp[i] not in val_comps]
    val_rows = [rows[i] for i in range(len(rows)) if comp[i] in val_comps]
    print(f"triples: {len(rows)}, events: {len(comp_ids)}, train {len(train_idx)}, validation {len(val_rows)} "
          f"({len(val_comps)} events), device {device}")

    model = SentenceTransformer(args.base, device=device)
    model.max_seq_length = 128
    history = [{"epoch": 0, **evaluate(model, val_rows, device)}]
    print("base:", history[0])

    steps_per_epoch = len(make_batches(rows, comp, train_idx, args.batch, args.per_component, random.Random(0)))
    total = max(1, steps_per_epoch * args.epochs)
    optimizer = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=0.01)
    warmup = max(1, int(total * 0.1))
    scheduler = torch.optim.lr_scheduler.LambdaLR(
        optimizer, lambda s: (s + 1) / warmup if s < warmup else max(0.0, (total - s) / max(1, total - warmup)))

    best_auc, best_state, step = history[0]["auc"], None, 0
    for epoch in range(1, args.epochs + 1):
        model.train()
        losses = []
        for batch_idx in make_batches(rows, comp, train_idx, args.batch, args.per_component, rng):
            b = [rows[i] for i in batch_idx]
            with torch.autocast(device, dtype=torch.bfloat16, enabled=device == "cuda"):
                a = encode(model, [r["anchor"] for r in b], device)
                p = encode(model, [r["positive"] for r in b], device)
                n = encode(model, [r["negative"] for r in b], device)
            logits = args.scale * a @ torch.cat([p, n]).T            # позитив — діагональ; решта — негативи
            loss = F.cross_entropy(logits, torch.arange(len(b), device=device))
            optimizer.zero_grad()
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            optimizer.step()
            scheduler.step()
            losses.append(loss.item())
            step += 1
        metrics = {"epoch": epoch, "train_loss": round(float(np.mean(losses)), 4), **evaluate(model, val_rows, device)}
        history.append(metrics)
        print(metrics)
        if metrics["auc"] > best_auc:
            best_auc = metrics["auc"]
            best_state = {k: v.detach().cpu().clone() for k, v in model.state_dict().items()}

    if best_state is None:
        raise SystemExit("Донавчена модель не перевершила базову на валідації: збережено не буде.")
    model.load_state_dict(best_state)
    args.out.mkdir(parents=True, exist_ok=True)
    model.save(str(args.out))
    meta = {"base": args.base, "triples": len(rows), "train": len(train_idx), "validation": len(val_rows),
            "events": len(comp_ids), "epochs": args.epochs, "batch": args.batch, "lr": args.lr, "scale": args.scale,
            "per_component": args.per_component, "seed": args.seed, "history": history, "device": device}
    (args.out / "training.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"saved -> {args.out}")


if __name__ == "__main__":
    main()
