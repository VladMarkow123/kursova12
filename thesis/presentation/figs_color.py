"""Кольорові рисунки для презентації (рисунки самої записки лишаються чорно-білими).

Дані — ті самі, що й для рисунків записки: thesis/figures/ch3/*.json.
Результат — thesis/presentation/img/color/*.png.  Запуск:  python figs_color.py
"""
import json
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CH3 = ROOT / "thesis" / "figures" / "ch3"
OUT = HERE / "img" / "color"
OUT.mkdir(parents=True, exist_ok=True)

INK, GREY, LIGHT, RULE = "#1F1D1A", "#6E675E", "#A39B8F", "#DDD6CA"
PAPER = "#FAF8F3"  # тло слайдів
A, B, C = "#0E6E6E", "#C98A1B", "#8E3B6E"      # кольори кроків A, B, C — однакові на всіх слайдах
NEG, GOOD = "#B23A2E", "#2E7D4F"

plt.rcParams.update({
    "font.family": "Segoe UI", "font.size": 18, "axes.edgecolor": RULE, "axes.labelcolor": INK,
    "xtick.color": INK, "ytick.color": INK, "text.color": INK, "axes.titleweight": "bold",
    "axes.titlesize": 18, "savefig.dpi": 200, "savefig.bbox": "tight", "savefig.facecolor": PAPER, "axes.facecolor": PAPER, "figure.facecolor": PAPER,
})


def clean(ax, left=False):
    for s in ("top", "right") + (("left",) if left else ()):
        ax.spines[s].set_visible(False)


def save(fig, name):
    fig.savefig(OUT / f"{name}.png")
    plt.close(fig)
    print("ok", name)


# ---------------------------------------------------------------- 1. Корпус за днями (рис. 3.1)
stats = json.loads((CH3 / "korpus_stats.json").read_text(encoding="utf-8"))
days = list(stats["by_day"].items())
fig, ax = plt.subplots(figsize=(9.5, 4.6))
for i, (d, n) in enumerate(days):
    full = n > 300  # дні цілодобового збору; решта — переважно архіви стрічок
    ax.bar(i, n, color=A if full else "#A9CFCB", width=0.7)
    ax.text(i, n + 10, str(n), ha="center", fontsize=16, color=INK)
ax.set_xticks(range(len(days)), [f"{d[8:10]}.{d[5:7]}" for d, _ in days])
ax.set_ylabel("Статей за добу")
ax.bar(0, 0, color=A, label="цілодобовий збір")
ax.bar(0, 0, color="#A9CFCB", label="переважно архіви стрічок")
ax.set_ylim(0, 690)
ax.legend(frameon=False, loc="upper left", ncol=2)
clean(ax)
save(fig, "korpus")

# ---------------------------------------------------------------- 2. Важливість ознак B3 (рис. 3.5)
data = json.loads((CH3 / "matcher-training.json").read_text(encoding="utf-8-sig"))
imp = {r["Embedder"]: {f["Feature"]: f["Importance"] for f in r["Report"]["FeatureImportance"]} for r in data}
feats = sorted(imp["e5-small-int8"], key=lambda f: imp["e5-small-int8"][f] + imp["tfidf-v1"][f])
feats = feats[-8:]  # 8 найважливіших — решта близькі до нуля
fig, ax = plt.subplots(figsize=(9, 5.4))
y = range(len(feats))
ax.barh([i + 0.2 for i in y], [imp["e5-small-int8"][f] for f in feats], height=0.4, color=A, label="з e5 (A2)")
ax.barh([i - 0.2 for i in y], [imp["tfidf-v1"][f] for f in feats], height=0.4, color=LIGHT, label="з TF-IDF (A1)")
ax.set_yticks(list(y), feats, fontfamily="Consolas", fontsize=15)
ax.set_xlabel("Частка сумарного приросту якості")
ax.legend(frameon=False, loc="lower right")
ax.grid(axis="x", color="#ECE6DA")
ax.set_axisbelow(True)
clean(ax)
save(fig, "b3_vazhlyvist")

# ---------------------------------------------------------------- 3. Метрики на синтетиці з ДІ (рис. 3.6)
runs = json.loads((CH3 / "experiments_20261028-174942.json").read_text(encoding="utf-8-sig"))
order = ["baseline-2025", "tfidf-baseline", "classic", "classic-leiden", "e5", "e5-b3", "e5-graph"]
runs = sorted(runs, key=lambda r: order.index(r["PipelineId"]))
ccol = {"greedy-centroid": GREY, "umap-hdbscan": A, "knn-leiden": C}
fig, axes = plt.subplots(1, 2, figsize=(11, 5), sharey=True)
for ax, key, title, lim in ((axes[0], "EventBCubedF1", "B³-F1 подій", (0.9, 1.0)),
                            (axes[1], "TopicNmi", "NMI тем", (0.0, 1.0))):
    for i, r in enumerate(runs):
        m = r[key]
        col = NEG if r["PipelineId"] == "baseline-2025" else ccol.get(r["ClustererId"], INK)
        ax.errorbar(m["Value"], i, xerr=[[m["Value"] - m["Low"]], [m["High"] - m["Value"]]], fmt="o", ms=10,
                    color=col, ecolor=col, elinewidth=3, capsize=6)
    ax.set_title(title, loc="left")
    ax.set_xlim(*lim)
    ax.grid(axis="x", color="#ECE6DA")
    ax.set_axisbelow(True)
    clean(ax)
    ax.invert_yaxis() if ax is axes[0] else None
axes[0].set_yticks(range(len(runs)), [r["PipelineId"] for r in runs], fontfamily="Consolas", fontsize=15)
axes[1].annotate("2 теми з 26", (runs[0]["TopicNmi"]["Value"], 0), xytext=(0.42, 0.9),
                 color=NEG, fontsize=16, arrowprops=dict(arrowstyle="->", color=NEG))
fig.tight_layout()
save(fig, "syntetyka_metryky")

# ---------------------------------------------------------------- 4. Часове розбиття (рис. 2.3)
parts = [(0, 14, "Навчання · тижні 1–2\nпари для A3 і B3", "#DCEBE9", A),
         (14, 3, "Налаштування\n3 дні: пороги", "#F0E1EA", C),
         (17, 7, "Тест · тиждень 3\nодин прогін\nна конфігурацію", "#F5E9CF", B)]
fig, ax = plt.subplots(figsize=(11, 2.4))
for x, w, label, fill, edge in parts:
    ax.barh(0, w, left=x, height=0.8, color=fill, edgecolor=edge, linewidth=2.5)
    ax.text(x + w / 2, 0, label, ha="center", va="center", fontsize=15, color=INK)
ax.set_xlim(0, 24)
ax.set_ylim(-0.5, 0.5)
ax.set_yticks([])
ax.set_xticks(range(0, 25, 2))
ax.set_xlabel("Дні від початку збору")
clean(ax, left=True)
save(fig, "rozbyttia")

# ---------------------------------------------------------------- 5. Реальний корпус: частка двох найбільших тем
real = [("baseline-2025", 557 + 430, NEG), ("e5", 31 + 26, A)]
pubs = 1187
fig, ax = plt.subplots(figsize=(9, 3.0))
for i, (pid, n, col) in enumerate(real):
    share = n / pubs
    ax.barh(i, share, color=col, height=0.55)
    ax.text(share + 0.015, i, f"{share:.0%}".replace(".", ",") + f"  ({n} з {pubs})", va="center", fontsize=16)
ax.set_yticks(range(len(real)), [r[0] for r in real], fontfamily="Consolas", fontsize=16)
ax.invert_yaxis()
ax.set_xlim(0, 1.15)
ax.set_xticks([0, .25, .5, .75, 1], ["0", "25 %", "50 %", "75 %", "100 %"])
ax.set_xlabel("Частка публікацій у двох найбільших темах")
clean(ax)
save(fig, "realni_dvi_temy")

# ---------------------------------------------------------------- 6. Типи моделей (для пояснення «з нуля»)
from matplotlib.patches import FancyArrowPatch, FancyBboxPatch


def node(ax, x, y, w, h, text, col, fill="#FFFFFF", size=12):
    ax.add_patch(FancyBboxPatch((x, y), w, h, boxstyle="round,pad=0.02,rounding_size=0.08", fc=fill, ec=col, lw=2))
    ax.text(x + w / 2, y + h / 2, text, ha="center", va="center", fontsize=size, color=INK)


def arrow(ax, x1, y1, x2, y2, col=GREY):
    ax.add_patch(FancyArrowPatch((x1, y1), (x2, y2), arrowstyle="-|>", mutation_scale=14, color=col, lw=1.6))


fig, ax = plt.subplots(figsize=(11, 6.4))
ax.set_xlim(0, 11)
ax.set_ylim(0, 6.4)
ax.axis("off")
rows = [
    (5.0, "Енкодер (e5) — крок A", A,
     [("текст новини", 1.9), ("трансформер\n12 шарів", 1.9), ("вектор\n384 числа", 1.7)],
     "схожі новини →\nблизькі вектори"),
    (2.9, "Бі-енкодер (навчання A3)", A,
     [("стаття 1  ·  стаття 2", 1.9), ("той самий\nенкодер ×2", 1.9), ("косинус\nвекторів", 1.7)],
     "«одна подія?» —\nза близькістю"),
    (0.8, "Бустинг дерев (LightGBM) — крок B", B,
     [("13 ознак пари\nстаття — подія", 1.9), ("200 дерев\nрішень", 1.9), ("імовірність\n0…1", 1.7)],
     "≥ поріг → додати\nдо події"),
]
for y, title, col, boxes, out in rows:
    ax.text(0.1, y + 1.2, title, fontsize=14, fontweight="bold", color=col)
    x = 0.1
    for k, (t, w) in enumerate(boxes):
        node(ax, x, y, w, 0.95, t, col)
        if k < len(boxes) - 1:
            arrow(ax, x + w + 0.05, y + 0.47, x + w + 0.45, y + 0.47, col)
        x += w + 0.5
    arrow(ax, x - 0.45, y + 0.47, x - 0.05, y + 0.47, col)
    node(ax, x, y, 2.4, 0.95, out, col, fill="#F1EDE4")
save(fig, "typy_modelei")
