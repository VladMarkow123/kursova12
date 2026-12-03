"""Презентація «Хроніка 2.0», версія 2 — 25 слайдів замість 32, без втрати змісту.

Близькі слайди версії 1 (build_deck.py) об'єднано попарно, найнасиченіші лишено окремими: тіло кожного вихідного слайда переноситься на новий слайд
окремою смугою з тими самими колонками, таблицями, рисунками й примітками; блоки «Головне», джерела й нотатки
доповідача обох слайдів зберігаються. Нумерація рисунків і таблиць наскрізна; джерела (ДСТУ 8302:2015) — унизу
слайдів, де на них посилаються.

Запуск:  python build_deck_v2.py            → thesis/docx/Доповідь/Хроніка_2.0_презентація_версія_2.pptx
         python build_deck_v2.py --render   → ще й PNG кожного слайда в render_v2/
"""
import subprocess
import sys
from pathlib import Path

import build_deck as bd

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / "docx" / "Доповідь" / "Хроніка_2.0_презентація_версія_2.pptx"
RENDER = HERE / "render_v2"

# насиченіші слайди: дозволено дрібніший масштаб тіла
bd.SC_STEPS = [1.3, 1.25, 1.2, 1.15, 1.1, 1.05, 1.0, 0.95, 0.9, 0.85, 0.8, 0.75, 0.72, 0.7, 0.67, 0.64, 0.61, 0.58, 0.55, 0.52, 0.5]

V1 = {s["id"]: s for s in bd.SLIDES}


class Cols:
    """Тіло вихідного слайда (його колонки) як одна смуга нового слайда."""
    def __init__(self, cols, gap=26):
        self.cols, self.gap = cols, gap

    def _widths(self, w):
        k = w / (bd.R - bd.L)
        gapx = 44 * k
        fixed = sum(c[0] * k for c in self.cols if c[0])
        free = [c for c in self.cols if not c[0]]
        rest = w - fixed - gapx * (len(self.cols) - 1)
        return [(c[0] * k if c[0] else rest / max(len(free), 1)) for c in self.cols], gapx

    def height(self, w):
        ws, _ = self._widths(w)
        return max(sum(it.height(cw) for it in items) + sum(it.gap for it in items[:-1]) * bd.SC
                   for cw, (_, items) in zip(ws, self.cols))

    def draw(self, sl, x, y, w):
        ws, gapx = self._widths(w)
        hmax = 0
        for cw, (_, items) in zip(ws, self.cols):
            cy = y
            for k, it in enumerate(items):
                cy += it.draw(sl, x, cy, cw) + (it.gap * bd.SC if k < len(items) - 1 else 0)
            hmax = max(hmax, cy - y)
            x += cw + gapx
        return hmax


class Stack:
    """Кілька елементів один під одним (для колонки зі скріншотом і поясненням)."""
    def __init__(self, items, gap=14):
        self.items, self.gap = items, gap

    def height(self, w):
        return sum(it.height(w) for it in self.items) + sum(it.gap for it in self.items[:-1]) * bd.SC

    def draw(self, sl, x, y, w):
        cy = y
        for k, it in enumerate(self.items):
            cy += it.draw(sl, x, cy, w) + (it.gap * bd.SC if k < len(self.items) - 1 else 0)
        return cy - y


def merged(id, nav, kicker, title, parts, chain=None, main=None):
    """Новий слайд з тіл слайдів версії 1 (parts — їхні id).

    Один вихідний слайд переноситься без змін. Для двох: таблиці, рисунки, схеми й текст лишаються на слайді, а
    примітки-пояснення термінів і обидва вихідні «Головне» дослівно переносяться в нотатки доповідача; на слайді —
    стисле спільне «Головне» (main). Так нічого не губиться, а слайд вміщується."""
    srcs = [V1[p] for p in parts]
    src = []
    for s in srcs:
        src += [k for k in s["src"] if k not in src]
    if len(parts) == 1:
        s = srcs[0]
        return dict(s, id=id, nav=nav, kicker=kicker, title=title, chain=chain, parts=parts)
    moved = []
    bands = []
    for s in srcs:
        cols = []
        for w, items in s["cols"]:
            keep = [it for it in items if not isinstance(it, bd.Note)]
            moved += [bd.plain(it.text) for it in items if isinstance(it, bd.Note)]
            if keep:
                cols.append((w, keep))
        bands.append(Cols(cols))
    notes = " ".join(s["notes"] for s in srcs if s["notes"])
    notes += "\n\nГоловне вихідних слайдів: " + " ".join(s["main"] for s in srcs if s["main"])
    if moved:
        notes += "\n\nПояснення: " + " ".join(moved)
    return dict(id=id, nav=nav, kicker=kicker, title=title, cols=[(0, bands)], main=main, src=src, notes=notes,
                chain=chain, special=None, main_size=24, parts=parts)


def relayout(slide, fn):
    """Власна компоновка тіла саме цього слайда: fn отримує колонки вихідних слайдів (parts) і повертає нові."""
    slide["cols"] = fn(*[V1[p]["cols"] for p in slide["parts"]])
    return slide


def shots():
    """Три сторінки застосунку на одному слайді: скріншот, підпис і пояснення під кожним."""
    cols = []
    for p in ("scr_home", "scr_event", "scr_lab"):
        s = V1[p]
        img = s["cols"][0][1][0]
        side = s["cols"][1][1]
        cols.append((0, [Stack([bd.Img(img.name, 300, img.cap, shot=True)] + side)]))
    srcs = [V1[p] for p in ("scr_home", "scr_event", "scr_lab")]
    return dict(id="screens", nav=6, kicker="Розділ 4.4 · сторінки застосунку",
                title="Застосунок: про що пишуть, хто першим, що краще",
                cols=cols, main="Головна відповідає «про що пишуть», сторінка події — «хто першим», «Лабораторія» перевіряє "
                "будь-який метод тими самими метриками, що й у записці.", src=[],
                notes=" ".join(s["notes"] for s in srcs) + "\n\nГоловне вихідних слайдів: "
                + " ".join(s["main"] for s in srcs),
                chain=None, special=None, main_size=24,
                parts=["scr_home", "scr_event", "scr_lab"])


PLAN = [
    V1["cover"],
    relayout(merged("problem", 0, "Вступ і розділ 1 · актуальність і прогалина",
           "Читач тоне в повторах, а наявні системи не вимірюють якість", ["aktual", "gap"],
           main="Новини дублюються: 1 187 публікацій — лише 783 події, а агрегатори не розкривають методів і не вимірюють "
                "якість. Відкритої системи для українських новин з вибором алгоритмів вимірюванням не знайдено."),
             lambda ak, gp: [(600, [ak[0][1][0], ak[0][1][1], ak[1][1][0], ak[1][1][1]]),
                             (0, [gp[0][1][0], gp[1][1][0], gp[1][1][1]])]),
    merged("goal", 0, "Вступ · мета, об’єкт, предмет, задачі",
           "Мета — ієрархія подій і тем, задачі — від огляду до сервісу", ["meta", "zavd"],
           main="Робота має інженерну мету (система) і дослідницьку (яке поєднання методів найкраще групує українські "
                "новини); шість задач ведуть від огляду методів до працюючого сервісу."),
    merged("hyp", 0, "Вступ · гіпотези", V1["hyp"]["title"], ["hyp"]),
    merged("concept", 1, V1["concept"]["kicker"], V1["concept"]["title"], ["concept"]),
    merged("choice", 1, V1["choice"]["kicker"], V1["choice"]["title"], ["choice"]),
    relayout(merged("stages", 1, "Розділи 2–4 · етапи й архітектура",
                    "Сім етапів роботи і застосунок з одного процесу .NET", ["stages", "arch"],
                    main="Синтетика дала змогу збудувати весь конвеєр до ручної розмітки; на сервері працює один процес .NET, "
                "Python потрібен лише для навчання, а заміна методу — це інший адаптер."),
             lambda st, ar: [(0, [st[0][1][0], st[0][1][1],
                                  Cols([(470, st[0][1][2].items), (560, ar[0][1][:3]), (0, ar[1][1][:2])])])]),
    merged("data", 2, "Розділ 3 · дані", "Корпус 1 188 статей і два набори з відомою істиною", ["data", "sets"],
           main="Передруків майже немає — повтори видно лише за змістом. Синтетика годиться для налагодження, висновки — "
                "тільки на реальній розмітці, для якої потрібні ≥ 3 тижні безперервного збору."),
    merged("textA", 3, V1["mA"]["kicker"], V1["mA"]["title"], ["mA"], chain="A"),
    merged("textA3", 3, V1["mA3"]["kicker"], V1["mA3"]["title"], ["mA3"], chain="A"),
    merged("event", 3, V1["mB"]["kicker"], V1["mB"]["title"], ["mB"], chain="B"),
    merged("topics", 3, V1["mC"]["kicker"], V1["mC"]["title"], ["mC"], chain="C"),
    merged("eval", 4, "Розділ 2.7 · метрики й протокол",
           "Оцінювання: B³-F1, NMI, довірчі інтервали; один крок за раз", ["metrics", "protocol"],
           main="B³-F1 оцінює кожну статтю, NMI — структуру тем, довірчі інтервали відрізняють справжню перевагу від "
                "випадкової. Конвеєри відрізняються одним кроком, тож виграш можна приписати конкретному методу."),
    merged("train", 3, V1["trainsum"]["kicker"], V1["trainsum"]["title"], ["trainsum"]),
    merged("decisions", 5, V1["decisions"]["kicker"], V1["decisions"]["title"], ["decisions"]),
    merged("syn", 5, V1["syn"]["kicker"], V1["syn"]["title"], ["syn"]),
    merged("real", 5, V1["real"]["kicker"], V1["real"]["title"], ["real"]),
    merged("perf", 5, V1["perf"]["kicker"], V1["perf"]["title"], ["perf"]),
    merged("hypres", 5, V1["hypres"]["kicker"], V1["hypres"]["title"], ["hypres"]),
    shots(),
    merged("video", 6, V1["video"]["kicker"], V1["video"]["title"], ["video"]),
    merged("limits", 7, V1["limits"]["kicker"], V1["limits"]["title"], ["limits"]),
    merged("concl", 7, V1["concl"]["kicker"], V1["concl"]["title"], ["concl"]),
    merged("future", 7, V1["future"]["kicker"], V1["future"]["title"], ["future"]),
]


def localize_refs():
    """Номери [n] у тілі кожного вихідного слайда локальні; при об'єднанні двох слайдів номери другого зсуваються
    на кількість джерел першого, щоб відповідати об'єднаному списку src."""
    import re
    for s in PLAN:
        parts = s.get("parts")
        if not parts or len(parts) < 2:
            continue
        combined = s["src"]
        for p in parts:
            keys = V1[p]["src"]
            mapping = {k + 1: combined.index(key) + 1 for k, key in enumerate(keys)}
            if all(a == b for a, b in mapping.items()):
                continue

            def fix(text, mapping=mapping):
                return re.sub(r"\[(\d+(?:, \d+)*)\]",
                              lambda m: "[" + ", ".join(str(mapping.get(int(n), int(n))) for n in m.group(1).split(", ")) + "]",
                              text)
            for _, items in V1[p]["cols"]:
                for it in items:
                    _fix_item(it, fix)


def _fix_item(it, fix):
    for attr in ("text", "cap"):
        v = getattr(it, attr, None)
        if isinstance(v, str):
            setattr(it, attr, fix(v))
    if hasattr(it, "rows"):
        it.rows = [[fix(c) for c in row] for row in it.rows]
    for attr in ("items",):
        for sub in getattr(it, attr, []) or []:
            _fix_item(sub, fix)
    if hasattr(it, "item"):
        _fix_item(it.item, fix)
    if hasattr(it, "steps"):
        it.steps = [(fix(a), fix(b)) for a, b in it.steps]


class RefCols:
    """Список джерел у дві колонки."""
    def __init__(self, items, size=15, gap=0):
        self.items, self.size, self.gap = items, size, gap

    def _split(self):
        half = (len(self.items) + 1) // 2
        return self.items[:half], self.items[half:]

    def height(self, w):
        cw = (w - 40) / 2
        return max(sum(bd.est_lines(t, self.size, cw) * self.size * 1.2 + 6 for t in col) for col in self._split())

    def draw(self, sl, x, y, w):
        cw = (w - 40) / 2
        for k, col in enumerate(self._split()):
            h = sum(bd.est_lines(t, self.size, cw) * self.size * 1.2 + 6 for t in col)
            bd.textbox(sl, x + k * (cw + 40), y, cw, h, "\n".join(col), size=self.size, color=bd.TEXT, space=4, line=1.1)
        return self.height(w)


def main():
    localize_refs()
    bd.REF_ORDER.clear()
    for s in PLAN:
        for key in s["src"]:
            if key not in bd.REF_ORDER:
                bd.REF_ORDER.append(key)
    slides = PLAN + [V1["thanks"]]  # джерела (ДСТУ 8302:2015) — унизу слайдів, де на них посилаються
    prs = bd.Presentation()
    prs.slide_width, prs.slide_height = bd.px(bd.W), bd.px(bd.H)
    report = []
    bd.NUM.update(fig=0, tab=0)
    import build_speech as sp
    v1 = {n: text for n, _, text in sp.SLIDES}
    say = {n: " ".join(v1[k] for k in src) for n, _, src in sp.V2}
    for i, s in enumerate(slides, 1):
        s["say"] = say.get(i)
        bd.build_slide(prs, i, s, len(slides), report)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    prs.save(OUT)
    print("слайдів:", len(slides), "->", OUT)
    for r in report:
        print("ПЕРЕВІРИТИ", r)
    if "--render" in sys.argv:
        render(slides)


def render(slides):
    import pymupdf
    RENDER.mkdir(exist_ok=True)
    for f in RENDER.glob("*"):
        f.unlink()
    soffice = r"C:\Program Files\LibreOffice\program\soffice.exe"
    subprocess.run([soffice, "--headless", "--convert-to", "pdf", "--outdir", str(RENDER), str(OUT)], check=True,
                   capture_output=True)
    pdf = RENDER / (OUT.stem + ".pdf")
    for i, page in enumerate(pymupdf.open(pdf), 1):
        page.get_pixmap(dpi=96).save(RENDER / f"{i:02d}_{slides[i - 1]['id']}.png")
    print("PNG:", len(slides), "->", RENDER)


if __name__ == "__main__":
    main()
