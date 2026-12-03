"""Презентація до захисту «Хроніка 2.0» — нативний PPTX (текст, таблиці й фігури редаговані; зображеннями є лише
графіки й скріншоти). Кожен слайд: смуга навігації, рядок розділу, заголовок-твердження, зелений блок «Головне»,
джерела з номерами, номер слайда, нотатки доповідача.

Запуск:  python build_deck.py            → thesis/docx/Доповідь/Хроніка_2.0_презентація.pptx
         python build_deck.py --render   → ще й PNG кожного слайда (LibreOffice) у render/ для перевірки
Розміри задано в пікселях полотна 1920×1080 (1 px = 0,5 pt), шрифти — Georgia (заголовки) і Arial (текст):
вони є на будь-якому комп'ютері, тож верстка не «пливе» при показі з чужого ноутбука.
"""
import math
import re
import subprocess
import sys
from pathlib import Path

from pptx import Presentation
from pptx.dml.color import RGBColor
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR, PP_ALIGN
from pptx.oxml.ns import qn
from pptx.util import Emu, Pt

HERE = Path(__file__).resolve().parent
IMG = HERE / "img"
RENDER = HERE / "render"
OUT = HERE.parent / "docx" / "Доповідь" / "Хроніка_2.0_презентація.pptx"

PX = 6350  # EMU в одному пікселі полотна 1920×1080
W, H = 1920, 1080
L, R = 128, 1792           # ліве й праве поле
SERIF, SANS, MONO = "Segoe UI Semibold", "Segoe UI", "Consolas"
PAPER, PANEL = "FAF8F3", "F1EDE4"          # тло слайда «газетний папір», тло таблиць і прикладів
INK, TEXT, GREY, LIGHT, RULE = "1F1D1A", "3A3631", "6E675E", "A39B8F", "DDD6CA"
BLUE = "0E6E6E"                            # основний акцент — глибокий бірюзовий
GREEN, GREEN_BG, GREEN_TX = "E9B44C", "23302F", "F4F1EA"  # «Головне»: темна плашка, бурштинова мітка
ORANGE, POS = "B23A2E", "2E7D4F"           # негативний результат — цегляний, позитивний — зелений
STEP = {"A": "0E6E6E", "B": "C98A1B", "C": "8E3B6E"}  # кроки A, B, C — бірюзовий, охра, сливовий
NAV = ["Проблема", "Задум", "Дані", "Моделі", "Оцінювання", "Результати", "Застосунок", "Висновки"]
CHAIN = [("dup", "Передруки · MinHash", GREY), ("A", "Подання тексту", STEP["A"]),
         ("B", "Рішення про подію", STEP["B"]), ("C", "Групування в теми", STEP["C"]),
         ("lab", "Назви й тренди", GREY)]


def px(v):
    return Emu(int(round(v * PX)))


def rgb(h):
    return RGBColor.from_string(h)


# ----------------------------------------------------------------------------------- розмітка тексту
# **жирний**, [1] / [1, 2] — посилання (синє), {neg|…} — негатив (помаранчевий), {pos|…} — позитив (зелений),
# `моно` — ідентифікатор коду
TOKEN = re.compile(r"(\*\*.+?\*\*|\{neg\|.+?\}|\{pos\|.+?\}|`.+?`|\[\d+(?:, \d+)*\])")


def runs_of(text):
    out = []
    for part in TOKEN.split(text):
        if not part:
            continue
        if part.startswith("**"):
            out.append((part[2:-2], dict(bold=True)))
        elif part.startswith("{neg|"):
            out.append((part[5:-1], dict(bold=True, color=ORANGE)))
        elif part.startswith("{pos|"):
            out.append((part[5:-1], dict(bold=True, color=POS)))
        elif part.startswith("`"):
            out.append((part[1:-1], dict(font=MONO)))
        elif re.fullmatch(r"\[\d+(?:, \d+)*\]", part):
            if REFMAP:  # номер джерела на слайді → наскрізний номер у списку джерел презентації
                nums = sorted({REFMAP[int(n)] for n in re.findall(r"\d+", part)})
                part = "[" + ", ".join(map(str, nums)) + "]"
            out.append((part, dict(bold=True, color=BLUE)))
        else:
            out.append((part, {}))
    return out


def plain(text):
    return "".join(t for t, _ in runs_of(text))


SC = 1.0  # масштаб тіла слайда: найбільший, за якого зміст вміщується над блоком «Головне»
SC_STEPS = [1.4, 1.35, 1.3, 1.25, 1.2, 1.15, 1.1, 1.05, 1.0, 0.95, 0.9, 0.85, 0.8, 0.75]

# джерела — ті самі записи за ДСТУ 8302:2015, що й у списку джерел записки (thesis/build/sources.yaml)
import yaml  # noqa: E402
SOURCES = yaml.safe_load((HERE.parent / "build" / "sources.yaml").read_text(encoding="utf-8"))
NUM = {"fig": 0, "tab": 0}  # наскрізна нумерація рисунків і таблиць презентації
REFMAP = {}                 # номер джерела в межах слайда → наскрізний номер
REF_ORDER = []              # ключі джерел у порядку першої згадки в презентації
CAP = 22                    # кегль підписів рисунків і назв таблиць


def dstu(key):
    return " ".join(SOURCES[key].split())


def cap_h(text, w):
    return est_lines(text, CAP * min(SC, 1), w) * CAP * min(SC, 1) * 1.3 + 6


def est_lines(text, size, width, serif=False):
    """Оцінка кількості рядків (Segoe UI ≈ 0,56 кегля на символ кирилиці, із запасом на перенесення слів)."""
    k = 0.6 if not serif else 0.6
    cw = size * k  # середня ширина символу
    n = 0
    for para in text.split("\n"):
        lines, cur = 1, 0.0
        for word in plain(para).split(" "):
            ww = len(word) * cw
            if cur and cur + cw + ww > width:
                lines += 1
                cur = 0.0
            while ww > width:  # слово, довше за рядок, переноситься по літерах
                lines += 1
                ww -= width
            cur += (cw if cur else 0) + ww
        n += lines
    return n


def fill_tf(tf, text, size=24, color=TEXT, bold=False, font=SANS, align=None, line=1.25, space=6, bullets=False,
            numbered=False):
    tf.word_wrap = True
    tf.auto_size = None
    for k, para in enumerate(text.split("\n")):
        p = tf.paragraphs[0] if k == 0 else tf.add_paragraph()
        p.line_spacing = line
        p.space_after = Pt(space * 0.5)
        if align:
            p.alignment = align
        prefix = f"{k + 1}. " if numbered else ("• " if bullets else "")
        for t, st in runs_of(prefix + para):
            r = p.add_run()
            r.text = t
            f = r.font
            f.size = Pt(size * 0.5)
            f.name = st.get("font", font)
            f.bold = st.get("bold", bold)
            f.color.rgb = rgb(st.get("color", color))


def textbox(sl, x, y, w, h, text, anchor=MSO_ANCHOR.TOP, margin=0, **kw):
    tb = sl.shapes.add_textbox(px(x), px(y), px(w), px(h))
    tf = tb.text_frame
    tf.margin_left = tf.margin_right = px(margin)
    tf.margin_top = tf.margin_bottom = px(margin * 0.5)
    tf.vertical_anchor = anchor
    fill_tf(tf, text, **kw)
    return tb


def rect(sl, x, y, w, h, fill=None, line=None, lw=2, shape=MSO_SHAPE.RECTANGLE):
    s = sl.shapes.add_shape(shape, px(x), px(y), px(w), px(h))
    if fill:
        s.fill.solid()
        s.fill.fore_color.rgb = rgb(fill)
    else:
        s.fill.background()
    if line:
        s.line.color.rgb = rgb(line)
        s.line.width = Pt(lw * 0.5)
    else:
        s.line.fill.background()
    st = s._element.find(qn("p:style"))
    if st is not None:
        s._element.remove(st)
    return s


# ----------------------------------------------------------------------------------- елементи тіла слайда
class T:
    """Абзац(и) тексту. list=True — маркований список, num=True — нумерований."""
    def __init__(self, text, size=26, color=TEXT, bold=False, bullets=False, num=False, gap=14):
        self.text, self.size, self.color, self.bold, self.bullets, self.num, self.gap = \
            text, size, color, bold, bullets, num, gap

    def height(self, w):
        ind = 30 if (self.bullets or self.num) else 0
        sz = self.size * SC
        return est_lines(self.text, sz, w - ind) * sz * 1.3 + 8 * SC * self.text.count("\n")

    def draw(self, sl, x, y, w):
        h = self.height(w)
        textbox(sl, x, y, w, h + 6, self.text, size=self.size * SC, color=self.color, bold=self.bold,
                bullets=self.bullets, numbered=self.num, space=6 * SC)
        return h


class Note(T):
    def __init__(self, text, gap=14):
        super().__init__(text, size=24, color=GREY, gap=gap)


class Big:
    def __init__(self, num, text, color=BLUE, gap=24):
        self.num, self.text, self.color, self.gap = num, text, color, gap

    def height(self, w):
        return 110 * SC + est_lines(self.text, 26 * SC, w) * 34 * SC

    def draw(self, sl, x, y, w):
        textbox(sl, x, y, w, 100 * SC, self.num, size=76 * SC, color=self.color, bold=True, font=SERIF, line=1.0)
        textbox(sl, x, y + 110 * SC, w, est_lines(self.text, 26 * SC, w) * 34 * SC + 6, self.text, size=26 * SC)
        return self.height(w)


class Box:
    def __init__(self, text, border=RULE, fill=None, size=24, gap=14, tag=None, tag_color=None, minh=0):
        self.text, self.border, self.fill, self.size, self.gap = text, border, fill, size, gap
        self.tag, self.tag_color, self.minh = tag, tag_color, minh

    def height(self, w):
        sz = self.size * SC
        h = est_lines(self.text, sz, w - 36) * sz * 1.32 + self.text.count("\n") * 3 * SC + 28 + (46 if self.tag else 0)
        return max(h, self.minh)

    def draw(self, sl, x, y, w, h=None):
        h = h or self.height(w)
        rect(sl, x, y, w, h, fill=self.fill or PAPER, line=self.border, lw=3, shape=MSO_SHAPE.ROUNDED_RECTANGLE)
        ty = y + 10
        if self.tag:
            tw = len(self.tag) * 13 + 24
            rect(sl, x + 16, ty, tw, 34, fill=self.tag_color)
            textbox(sl, x + 16, ty, tw, 34, self.tag, size=24, color="FFFFFF", bold=True, align=PP_ALIGN.CENTER,
                    anchor=MSO_ANCHOR.MIDDLE)
            ty += 42
        textbox(sl, x + 18, ty, w - 36, h - (ty - y) - 6, self.text, size=self.size * SC, color=TEXT, space=6 * SC)
        return h


class Flow:
    """Блок-схема зі стрілками: steps — (заголовок, підпис)."""
    def __init__(self, steps, color=BLUE, vertical=False, size=24, gap=16, h=None):
        self.steps, self.color, self.vertical, self.size, self.gap, self.h = steps, color, vertical, size, gap, h

    def _txt(self, t, s):
        return f"**{t}**" + (f"\n{s}" if s else "")

    def height(self, w):
        if self.h:
            return self.h
        n = len(self.steps)
        if self.vertical:
            return sum(est_lines(self._txt(*st), self.size * SC, w - 30) * self.size * SC * 1.3 + 26 for st in self.steps) \
                + (n - 1) * 40
        bw = (w - (n - 1) * 44) / n
        return max(est_lines(self._txt(*st), self.size * SC, bw - 24) for st in self.steps) * self.size * SC * 1.3 + 30

    def draw(self, sl, x, y, w):
        n = len(self.steps)
        if self.vertical:
            cy = y
            for k, st in enumerate(self.steps):
                bh = est_lines(self._txt(*st), self.size * SC, w - 30) * self.size * SC * 1.3 + 26
                rect(sl, x, cy, w, bh, fill=PAPER, line=self.color, lw=3, shape=MSO_SHAPE.ROUNDED_RECTANGLE)
                textbox(sl, x + 14, cy + 6, w - 28, bh - 8, self._txt(*st), size=self.size * SC, color=TEXT,
                        anchor=MSO_ANCHOR.MIDDLE, space=0)
                cy += bh
                if k < n - 1:
                    a = rect(sl, x + w / 2 - 14, cy + 6, 28, 28, fill=self.color, shape=MSO_SHAPE.DOWN_ARROW)
                    cy += 40
            return cy - y
        h = self.height(w)
        bw = (w - (n - 1) * 44) / n
        for k, st in enumerate(self.steps):
            bx = x + k * (bw + 44)
            rect(sl, bx, y, bw, h, fill=PAPER, line=self.color, lw=3, shape=MSO_SHAPE.ROUNDED_RECTANGLE)
            textbox(sl, bx + 12, y + 6, bw - 24, h - 12, self._txt(*st), size=self.size * SC, color=TEXT,
                    anchor=MSO_ANCHOR.MIDDLE, space=0)
            if k < n - 1:
                rect(sl, bx + bw + 8, y + h / 2 - 14, 28, 28, fill=self.color, shape=MSO_SHAPE.RIGHT_ARROW)
        return h


class Tb:
    """Таблиця: rows[0] — заголовок; widths — частки; right — стовпці праворуч; hl — підсвічені рядки."""
    def __init__(self, rows, widths, right=(), hl=(), size=24, gap=14, title=None):
        self.rows, self.widths, self.right, self.hl, self.size, self.gap = rows, widths, right, hl, size, gap
        self.title = title

    def _th(self, w):
        return cap_h("Таблиця 99 – " + self.title, w) if self.title else 0

    def _row_h(self, row, w):
        tot = sum(self.widths)
        lines = max(est_lines(c, self.size * SC, w * cw / tot - 22) for c, cw in zip(row, self.widths))
        return lines * self.size * SC * 1.24 + 14

    def height(self, w):
        return sum(self._row_h(r, w) for r in self.rows) + self._th(w)

    def draw(self, sl, x, y, w):
        th = self._th(w)
        if self.title:
            NUM["tab"] += 1
            textbox(sl, x, y, w, th, f"Таблиця {NUM['tab']} – {self.title}", size=CAP * min(SC, 1), color=GREY, space=0)
            y += th
        tot = sum(self.widths)
        hs = [self._row_h(r, w) for r in self.rows]
        gt = sl.shapes.add_table(len(self.rows), len(self.widths), px(x), px(y), px(w), px(sum(hs)))
        t = gt.table
        tblPr = t._tbl.tblPr
        tblPr.set("firstRow", "0")
        tblPr.set("bandRow", "0")
        style = tblPr.find(qn("a:tableStyleId"))
        if style is None:
            style = tblPr.makeelement(qn("a:tableStyleId"), {})
            tblPr.append(style)
        style.text = "{5940675A-B579-460E-94D1-54222C63F5DA}"  # «Без стилю, сітка таблиці» — далі власні межі
        for j, cw in enumerate(self.widths):
            t.columns[j].width = px(w * cw / tot)
        for i, (row, rh) in enumerate(zip(self.rows, hs)):
            t.rows[i].height = px(rh)
            for j, c in enumerate(row):
                cell = t.cell(i, j)
                cell.margin_left = cell.margin_right = px(10)
                cell.margin_top = cell.margin_bottom = px(5)
                cell.vertical_anchor = MSO_ANCHOR.TOP
                fill = PANEL if i == 0 else ("E3EFEE" if i in self.hl else PAPER)
                cell.fill.solid()
                cell.fill.fore_color.rgb = rgb(fill)
                tf = cell.text_frame
                fill_tf(tf, c, size=self.size * SC, color=INK, bold=(i == 0), space=0, line=1.15,
                        align=PP_ALIGN.RIGHT if j in self.right else None)
                _borders(cell)
        return sum(hs) + th


def _borders(cell):
    tcPr = cell._tc.get_or_add_tcPr()
    for tag in ("a:lnL", "a:lnR", "a:lnT", "a:lnB"):
        ln = tcPr.find(qn(tag))
        if ln is not None:
            tcPr.remove(ln)
    for tag in ("a:lnL", "a:lnR", "a:lnT", "a:lnB"):
        ln = tcPr.makeelement(qn(tag), {"w": str(int(PX * 1.5)) if tag == "a:lnB" else "0"})
        if tag == "a:lnB":
            sf = ln.makeelement(qn("a:solidFill"), {})
            c = sf.makeelement(qn("a:srgbClr"), {"val": RULE})
            sf.append(c)
            ln.append(sf)
        else:
            ln.append(ln.makeelement(qn("a:noFill"), {}))
        tcPr.append(ln)


class Img:
    def __init__(self, name, h, cap=None, w=None, shot=False, gap=10):
        self.name, self.h, self.cap, self.w, self.shot, self.gap = name, h, cap, w, shot, gap

    def _hh(self):
        return self.h if self.shot else self.h * SC

    def height(self, w):
        from PIL import Image
        iw, ih = Image.open(IMG / self.name).size
        dh = ih * min(min(self.w or w, w) / iw, self._hh() / ih)
        return dh + (cap_h("Рисунок 99 – " + self.cap, w) + 8 if self.cap else 0)

    def draw(self, sl, x, y, w):
        from PIL import Image
        path = IMG / self.name
        iw, ih = Image.open(path).size
        bw = min(self.w or w, w)
        sc = min(bw / iw, self._hh() / ih)
        dw, dh = iw * sc, ih * sc
        dx = x + (bw - dw) / 2 if not self.shot else x
        pic = sl.shapes.add_picture(str(path), px(dx), px(y), px(dw), px(dh))
        if self.shot:
            pic.line.color.rgb = rgb(RULE)
            pic.line.width = Pt(1)
        if self.cap:
            NUM["fig"] += 1
            ch = cap_h("Рисунок 99 – " + self.cap, w)
            textbox(sl, x, y + dh + 8, w, ch, f"Рисунок {NUM['fig']} – {self.cap}", size=CAP * min(SC, 1), color=GREY,
                    align=PP_ALIGN.CENTER, space=0)
        return dh + (cap_h("Рисунок 99 – " + self.cap, w) + 8 if self.cap else 0)


class Video:
    """Вбудоване відео (mp4) з обкладинкою; відтворюється в PowerPoint прямо зі слайда."""
    def __init__(self, path, poster, h, cap=None, gap=10):
        self.path, self.poster, self.h, self.cap, self.gap = path, poster, h, cap, gap

    def _size(self, w):
        from PIL import Image
        iw, ih = Image.open(self.poster).size
        sc = min(w / iw, self.h * SC / ih)
        return iw * sc, ih * sc

    def height(self, w):
        return self._size(w)[1] + (cap_h("Рисунок 99 – " + self.cap, w) + 8 if self.cap else 0)

    def draw(self, sl, x, y, w):
        dw, dh = self._size(w)
        dx = x + (w - dw) / 2
        sl.shapes.add_movie(str(self.path), px(dx), px(y), px(dw), px(dh), poster_frame_image=str(self.poster),
                            mime_type="video/mp4")
        if self.cap:
            NUM["fig"] += 1
            ch = cap_h("Рисунок 99 – " + self.cap, w)
            textbox(sl, x, y + dh + 8, w, ch, f"Рисунок {NUM['fig']} – {self.cap}", size=CAP * min(SC, 1), color=GREY,
                    align=PP_ALIGN.CENTER, space=0)
        return self.height(w)


class Fig:
    """Підпис «Рисунок N – …» під нативною схемою (Flow, Custom)."""
    def __init__(self, item, cap, gap=None):
        self.item, self.cap = item, cap
        self.gap = item.gap if gap is None else gap

    def _ch(self, w):
        return cap_h("Рисунок 99 – " + self.cap, w) + 8

    def height(self, w):
        return self.item.height(w) + self._ch(w)

    def draw(self, sl, x, y, w):
        h = self.item.draw(sl, x, y, w)
        NUM["fig"] += 1
        textbox(sl, x, y + h + 8, w, self._ch(w) - 8, f"Рисунок {NUM['fig']} – {self.cap}", size=CAP * min(SC, 1), color=GREY,
                align=PP_ALIGN.CENTER, space=0)
        return h + self._ch(w)


# ----------------------------------------------------------------------------------- рамка слайда
SLIDES = []


def slide(id, nav, kicker, title, cols, main=None, src=(), notes="", chain=None, special=None):
    SLIDES.append(dict(id=id, nav=nav, kicker=kicker, title=title, cols=cols, main=main, src=src, notes=notes,
                       chain=chain, special=special))


def draw_nav(sl, cur):
    n, gap = len(NAV), 10
    bw = (R - L - gap * (n - 1)) / n
    for i, name in enumerate(NAV):
        x = L + i * (bw + gap)
        if i == cur:
            col, line, lh, b = INK, BLUE, 6, True
        elif i < cur:
            col, line, lh, b = BLUE, BLUE, 2, False
        else:
            col, line, lh, b = LIGHT, RULE, 2, False
        textbox(sl, x, 28, bw, 34, name, size=24, color=col, bold=b, font=SERIF if b else SANS)
        rect(sl, x, 66 - lh / 2, bw, lh, fill=line)


def draw_chain(sl, cur, y):
    x = L
    textbox(sl, x, y, 120, 38, "Стаття →", size=24, color=LIGHT, anchor=MSO_ANCHOR.MIDDLE)
    x += 118
    for k, (key, label, col) in enumerate(CHAIN):
        w = len(label) * 12.6 + 28
        on = key == cur
        rect(sl, x, y, w, 38, fill=col if on else PANEL, line=col if on else PANEL, lw=2,
             shape=MSO_SHAPE.ROUNDED_RECTANGLE)
        textbox(sl, x, y, w, 38, label, size=24, color="FFFFFF" if on else GREY, bold=on, align=PP_ALIGN.CENTER,
                anchor=MSO_ANCHOR.MIDDLE)
        x += w
        if k < len(CHAIN) - 1:
            textbox(sl, x, y, 40, 38, "→", size=24, color=LIGHT, align=PP_ALIGN.CENTER, anchor=MSO_ANCHOR.MIDDLE)
            x += 40


def title_size(title, report=None, sid=""):
    size = 54
    while len(title) * size * 0.6 > R - L and size > 44:
        size -= 2
    if len(title) * size * 0.6 > R - L and report is not None:
        report.append(f"{sid}: заголовок задовгий ({len(title)} симв.)")
    return size


def build_slide(prs, i, s, total, report):
    sl = prs.slides.add_slide(prs.slide_layouts[6])
    sl.background.fill.solid()
    sl.background.fill.fore_color.rgb = rgb(PAPER)
    if s["special"]:
        s["special"](sl)
    else:
        draw_nav(sl, s["nav"])
        y = 100
        if s["chain"]:
            draw_chain(sl, s["chain"], y)
            y += 50
        rect(sl, L, y + 13, 36, 5, fill=BLUE)
        textbox(sl, L + 50, y, R - L - 50, 32, s["kicker"].upper(), size=24, color=BLUE, bold=True)
        y += 36
        ts = title_size(s["title"], report, s["id"])
        textbox(sl, L, y, R - L, ts * 1.2, s["title"], size=ts, color=INK, bold=True, font=SERIF)
        y += ts * 1.2 + 22
        # низ: джерела слайда за ДСТУ 8302:2015 (наскрізні номери [n] — ті самі, що в тексті слайда), над ними «Головне»
        REFMAP.clear()  # у самих описах номери вже наскрізні
        src = [f"[{n}] {dstu(REF_ORDER[n - 1])}" for n in sorted(REF_ORDER.index(k) + 1 for k in s["src"])]
        fs, fw = 17, R - L - 220
        src_h = sum(est_lines(t, fs, fw) for t in src) * fs * 1.15 + 4
        bottom = H - 30 - src_h - (12 if src else 40)
        if src:
            textbox(sl, L, H - 30 - src_h, fw, src_h, "\n".join(src), size=fs, color=GREY, space=0, line=1.0)
        REFMAP.update({k: REF_ORDER.index(key) + 1 for k, key in enumerate(s["src"], 1)})
        if s["main"]:
            mt = "**Головне:** " + s["main"]
            ms = s.get("main_size", 28)
            if s.get("say"):  # під висновком — текст доповіді для цього слайда (допомога доповідачу)
                mt += "\n" + s["say"]
                ms = min(ms, 20)
            mh = est_lines(mt, ms, (R - L - 80) * 0.92) * ms * 1.4 + 26  # Segoe UI має високий рядок
            my = min(bottom, H - 128) - mh
            rect(sl, L, my, R - L, mh, fill=GREEN_BG, shape=MSO_SHAPE.ROUNDED_RECTANGLE)
            tb = textbox(sl, L + 28, my + 10, R - L - 56, mh - 16, mt, size=ms, color=GREEN_TX, line=1.22, space=0)
            tb.text_frame.paragraphs[0].runs[0].font.color.rgb = rgb(GREEN)
            bottom = my - 20
        # тіло: колонки; масштаб — найбільший, за якого зміст вміщується
        global SC
        cols = s["cols"]
        fixed = sum(c[0] for c in cols if c[0])
        free = [c for c in cols if not c[0]]
        gapx = 44
        rest = (R - L) - fixed - gapx * (len(cols) - 1)

        def need():
            return max(sum(it.height(cw or rest / max(len(free), 1)) for it in items)
                       + sum(it.gap for it in items[:-1]) * SC for cw, items in cols)
        for SC in SC_STEPS:
            if need() <= (bottom - y) * 0.92:
                break
        x = L
        for cw, items in cols:
            cw = cw or rest / max(len(free), 1)
            cy = y
            for k, it in enumerate(items):
                h = it.draw(sl, x, cy, cw)
                cy += h + (it.gap * SC if k < len(items) - 1 else 0)
            if cy > bottom + 4:
                report.append(f"{i:02d} {s['id']}: колонка x={int(x)} виходить на {int(cy - bottom)} px за межу")
            x += cw + gapx
    if s["id"] != "cover":
        textbox(sl, R - 200, H - 58, 200, 30, f"{i} / {total}", size=24, color=GREY, align=PP_ALIGN.RIGHT)
    notes = plain(s["notes"])
    if s.get("say"):  # текст доповіді для цього слайда (build_speech.py) — що говорити
        sec = len(s["say"].split()) / 100 * 60
        notes = f"ГОВОРИТИ (≈ {round(sec)} с):\n{s['say']}" + (f"\n\nПІДКАЗКИ:\n{notes}" if notes else "")
    sl.notes_slide.notes_text_frame.text = notes


# =================================================================================================== ЗМІСТ
def cover(sl):
    rect(sl, 0, 0, 40, H, fill=BLUE)
    rect(sl, 40, 0, 12, H, fill=STEP["B"])
    textbox(sl, L + 48, 140, 1500, 36, "Чернівецький національний університет імені Юрія Федьковича · Кафедра комп’ютерних наук · 2026", size=26, color=GREY)
    textbox(sl, L + 48, 190, 1500, 40, "Курсова робота", size=30, color=BLUE, bold=True)
    textbox(sl, L, 330, R - L, 240, "Веб-система тематичного аналізу потоку українських новин "
            "з емпіричним вибором алгоритмів групування", size=60, color=INK, bold=True, font=SERIF, line=1.1)
    textbox(sl, L, 640, R - L, 50, "«Хроніка 2.0»: 12 RSS-стрічок → події → теми й підтеми → тренди та першоджерело",
            size=32, color=TEXT)
    rect(sl, L, 850, R - L, 2, fill=BLUE)
    textbox(sl, L, 880, 700, 32, "Виконав", size=24, color=GREY)
    textbox(sl, L, 914, 700, 44, "**Шманько Владислав Олегович**", size=30, color=INK)
    textbox(sl, L + 800, 880, 860, 32, "Науковий керівник", size=24, color=GREY)
    textbox(sl, L + 800, 914, 860, 90, "**Томка Юрій Ярославович**\nкандидат фізико-математичних наук, доцент", size=26, color=INK)


def thanks(sl):
    rect(sl, 0, 0, W, 300, fill=GREEN_BG)
    rect(sl, 0, 300, W, 10, fill=BLUE)
    textbox(sl, L + 48, 400, 1500, 110, "Дякую за увагу!", size=88, color=INK, bold=True, font=SERIF)
    textbox(sl, L + 48, 580, 1500, 50, "«Хроніка 2.0» — веб-система тематичного аналізу потоку українських новин",
            size=32, color=TEXT)
    textbox(sl, L + 48, 645, 1500, 40, "Шманько Владислав Олегович", size=26, color=GREY)


slide("cover", None, "", "", [], special=cover,
      notes="Привітатися й назвати тему одним реченням: «Я побудував систему, яка сама розкладає потік українських новин "
            "на події й теми, і вибрав алгоритми для неї не на око, а вимірюванням».")

slide("aktual", 0, "Вступ · актуальність", "Читач тоне в повторах: кожна третя новина — про відоме",
      [(520, [Big("1 188", "статей за тиждень лише з 12 RSS-стрічок; у дні повного збору — **понад 500 за добу**"),
              Big("1 187 → 783", "публікацій система об’єднала за змістом у події: приблизно кожна третя повторює вже відоме")]),
       (0, [T("**Чого бракує читачеві й наявним рішенням**"),
            T("**Стрічка не відповідає на питання** «про що пишуть?», «що зростає?», «хто повідомив першим?» — десять "
              "заголовків про один факт стоять поруч як незалежні.\n"
              "**Агрегатори закриті.** Google News, Ground News, UKR.NET групують новини, але не розкривають методів і не "
              "публікують вимірювань якості [1, 2, 3].\n"
              "**Попередня «Хроніка» (2025)** групувала за порогом, обраним вручну: без тем, трендів і перевірки якості.",
              num=True),
            Note("**RSS** — стандартний формат стрічки новин сайту: заголовок, короткий лід, час, посилання.")])],
      main="Проблема не в нестачі, а в надлишку новин: однакові факти розкидані по різних виданнях. Потрібна система, яка "
           "автоматично складає їх у події й теми, — і доказ вимірюванням, що вона робить це добре.",
      src=["GoogleFullCoverage2021", "GroundNews", "UkrNet"],
      notes="Цифри — з власного корпусу. Публікація — стаття разом з її передруками, подія — один факт. Головна думка: "
            "стрічку треба структурувати, і зробити це перевірювано.")

slide("meta", 0, "Вступ · мета, об’єкт, предмет", "Мета — ієрархія подій і тем з вибором алгоритмів вимірюванням",
      [(940, [T("**Мета:** побудувати вебсистему, яка автоматично структурує потік українських новин в ієрархію **подія → "
                "тема → підтема**, визначає тренди тем і поширення новин між джерелами, та **емпірично обґрунтувати** "
                "вибір алгоритмів порівнянням кількох підходів на власному наборі даних.", gap=22),
              T("**Об’єкт:** процес публікації й поширення новин в українських онлайн-медіа.", gap=22),
              T("**Предмет:** методи подання тексту, виявлення подій і кластеризації для тематичного аналізу потоку новин.")]),
       (0, [Tb([["Поняття", "Приклад"],
                ["**Подія** — один факт, одне місце, ≤ 24 год", "удар по Салтівці 23 жовтня"],
                ["**Тема** — пов’язані події за 7 днів", "обстріли Харкова"],
                ["**Тренд** — стан теми за її часовим рядом", "«росте», «згасає»"],
                ["**Конвеєр** — поєднання трьох змінних кроків", "e5 + поріг + HDBSCAN"]], [58, 42],
               title="Ключові поняття роботи"),
            Note("«Хроніка 2.0» — друга версія системи автора: перехід від «груп новин» до ієрархії тем із вимірюванням якості.")])],
      main="Робота не лише будує систему, а й відповідає на дослідницьке питання: яке поєднання методів найкраще групує "
           "саме українські новини. Тому вибір кожного кроку підтверджується числами, а не уподобанням автора.",
      notes="Мета з двох частин: інженерна (система) і дослідницька (обґрунтований вибір). Конвеєр — три змінні кроки: як "
            "перетворити текст на числа, як вирішити, що стаття про ту саму подію, і як зібрати події в теми.")

slide("zavd", 0, "Вступ · задачі", "Шість задач ведуть від огляду методів до працюючого сервісу",
      [(0, [Tb([["№", "Задача", "Розділ"],
                ["1", "Проаналізувати методи подання тексту, виявлення подій і кластеризації; визначити підходи для порівняння", "1"],
                ["2", "Спроєктувати модель даних, конвеєр і архітектуру зі змінними підходами на кожному кроці", "2"],
                ["3", "Зібрати корпус українських новин і розмітити набір з відомими подіями й темами", "3"],
                ["4", "Навчити власні моделі — донавчену на новинах модель e5 і класифікатор пар — та реалізувати Leiden", "3, 4"],
                ["5", "Порівняти конвеєри на розміченому наборі й перевірити чотири гіпотези", "3"],
                ["6", "Реалізувати вебзастосунок і перевірити його роботу на сервері з обмеженими ресурсами", "4"]],
               [5, 83, 12], size=26, title="Задачі роботи й розділи записки, у яких їх розв’язано")])],
      main="Задачі вибудовані ланцюжком: огляд дає кандидатів, проєкт робить їх взаємозамінними, дані й навчання дають "
           "змогу їх виміряти, а застосунок показує результат читачеві.",
      notes="Шість задач, кожна закрита розділом записки. Задачі 3–5 залежать від розмічених даних — про стан цієї роботи "
            "чесно скажу на слайдах з результатами.")

slide("hyp", 0, "Вступ · гіпотези з критеріями, зафіксованими до експериментів", "Чотири гіпотези з кількісними критеріями",
      [(0, [Tb([["", "Гіпотеза", "Критерій підтвердження", "Чому такий критерій"],
                ["1", "Донавчена на новинах модель e5 краще розрізняє події, ніж готова e5",
                 "B³-F1 подій донавченої моделі вищий на ≥ 5 в. п., 95 % ДІ різниці без 0",
                 "5 в. п. більше за ширину ДІ на нашому наборі (2,5–4 в. п.); ДІ без 0 — різниця не випадкова [1, 2]"],
                ["2", "Навчений класифікатор пар кращий за фіксований поріг",
                 "F1 на парах ≥ +5 в. п. і B³-F1 подій зростає",
                 "те саме правило 5 в. п.; поліпшення пар має дійти до подій, інакше воно марне"],
                ["3", "Щільнісне (HDBSCAN) чи графове (Leiden) групування краще за жадібне",
                 "NMI тем ≥ +0,05 і менше неінформативних тем",
                 "NMI заохочує дрібні кластери, тому додано другу умову [3]"],
                ["4", "Однопроцесне розгортання `lite` ефективніше за розподілене `full`",
                 "пам’ять ≤ 50 % від `full` за пропускної здатності ≥ 80 %",
                 "з бюджету цільового сервера: 4 ядра / 4 ГБ без відеокарти"]], [5, 29, 30, 36],
               title="Гіпотези дослідження та критерії їх підтвердження"),
            Note("**Позначення:** **в. п.** — відсоткові пункти; **B³-F1** — частка правильно згрупованих статей (0…1); "
                 "**NMI** — збіг знайдених тем з правильними (0…1); **ДІ** — довірчий інтервал: діапазон, у якому з "
                 "імовірністю 95 % лежить справжнє значення.")])],
      main="Критерії записано до експериментів, тому результат не можна «підігнати»: спростування — такий самий результат, "
           "як і підтвердження. Пороги 5 в. п. і 0,05 вибрано так, щоб різниця перевищувала шум вимірювання.",
      src=["Efron1979", "Politis1994", "Amigo2009"],
      notes="Кожна гіпотеза — про один крок конвеєра: перша — про подання тексту, друга — про рішення про подію, третя — про групування, четверта — про розгортання. Критерії зафіксовано "
            "заздалегідь, у записці це табл. 1.6.")

slide("gap", 0, "Розділ 1 · аналіз систем і методів", "Прогалина: кроки не порівнюють разом на українських новинах",
      [(1040, [Tb([["Система", "Події", "Теми", "Тренди", "Хто першим", "Метрики"],
                   ["Google News, Full Coverage [1]", "так", "сюжети", "—", "—", "{neg|ні}"],
                   ["Ground News [2]", "так", "ні", "—", "—", "{neg|ні}"],
                   ["UKR.NET [3]", "так", "рубрики", "—", "ні", "{neg|ні}"],
                   ["«Хроніка» 2025", "поріг", "ні", "ні", "ні", "без оцінки"],
                   ["**«Хроніка 2.0»**", "**так**", "**2 рівні**", "**6 статусів**", "**так**", "{pos|так, з порівнянням}"]],
                  [28, 10, 13, 15, 19, 15], hl=(5,), title="Можливості наявних систем агрегації новин")]),
       (0, [T("**Що показав огляд публікацій**"),
            T("Методи кожного кроку добре вивчені, але переважно на **англомовних** даних.\n"
              "Перевага щільних нейромережевих чи розріджених подань тексту **залежить від алгоритму групування** [4] — "
              "кроки треба порівнювати разом.\n"
              "Для потоку новин корисні час і сутності [5].", bullets=True)])],
      main="Відкритої системи, яка для українських новин будує ієрархію подій і тем з трендами, обґрунтовує вибір "
           "алгоритмів вимірюванням і працює без відеокарти, не знайдено. Цю прогалину й закриває робота.",
      src=["GoogleFullCoverage2021", "GroundNews", "UkrNet", "Staykovski2019", "Miranda2018"],
      notes="Таблиця — табл. 1.2 записки. Комерційні сервіси — «чорні скриньки», а наукові роботи показують, що найкращий метод "
            "залежить від поєднання. Звідси ідея конвеєра зі змінними кроками.")


def concept_draw(sl, x, y, w):
    """Блок-схема шляху статті через кроки конвеєра."""
    boxes = [("12 RSS-стрічок", "кожні 15 хв", GREY, None, 210),
             ("Передруки", "MinHash: збіг ≥ 60 % за 72 год", GREY, None, 240),
             ("текст → вектор чисел", "TF-IDF · нейромережа e5 · e5, донавчена на новинах", STEP["A"],
              "подання тексту", 0),
             ("«ця стаття — про відому подію?»", "поріг · поріг із часом · класифікатор LightGBM", STEP["B"],
              "рішення про подію", 0),
             ("події → теми й підтеми", "жадібне · UMAP + HDBSCAN · граф + Leiden", STEP["C"],
              "групування в теми", 0)]
    fixed = sum(b[4] for b in boxes)
    flex = (w - fixed - 4 * 44) / 3
    bh = max(Box(f"**{t}**\n{sub}", tag=tag, size=24).height(bw or flex) for t, sub, _, tag, bw in boxes)
    cx = x
    for k, (t, sub, col, tag, bw) in enumerate(boxes):
        bw = bw or flex
        Box(f"**{t}**\n{sub}", border=col, tag=tag, tag_color=col, size=24).draw(sl, cx, y, bw, bh)
        cx += bw
        if k < len(boxes) - 1:
            rect(sl, cx + 8, y + bh / 2 - 14, 28, 28, fill=col if tag else GREY, shape=MSO_SHAPE.RIGHT_ARROW)
            cx += 44
    return bh


class Custom:
    def __init__(self, fn, h, gap=20):
        self.fn, self.h, self.gap = fn, h, gap

    def height(self, w):
        return self.h * SC

    def draw(self, sl, x, y, w):
        return self.fn(sl, x, y, w)


class Row:
    """Кілька елементів поруч в одному рядку колонки."""
    def __init__(self, items, gap=20, inner=28):
        self.items, self.gap, self.inner = items, gap, inner

    def height(self, w):
        iw = (w - self.inner * (len(self.items) - 1)) / len(self.items)
        return max(it.height(iw) for it in self.items)

    def draw(self, sl, x, y, w):
        iw = (w - self.inner * (len(self.items) - 1)) / len(self.items)
        h = self.height(w)
        for k, it in enumerate(self.items):
            if isinstance(it, Box):
                it.draw(sl, x + k * (iw + self.inner), y, iw, h)
            else:
                it.draw(sl, x + k * (iw + self.inner), y, iw)
        return h


def split_draw(sl, x, y, w):
    """Часова схема розбиття набору: 14 днів навчання, 3 дні налаштування, 7 днів тесту."""
    parts = [(14, "Навчання · тижні 1–2", "пари для навчання моделей", STEP["A"]),
             (3, "3 дні", "", STEP["B"]),
             (7, "Тест · тиждень 3", "один прогін", STEP["C"])]
    h = 120 * SC
    cx = x
    for days, t, sub, col in parts:
        bw = w * days / 24 - 6
        rect(sl, cx, y, bw, h, fill=col, shape=MSO_SHAPE.ROUNDED_RECTANGLE)
        textbox(sl, cx + 10, y + 8, bw - 20, h - 16, f"**{t}**" + (f"\n{sub}" if sub else ""), size=24 * min(SC, 1.15), color="FFFFFF",
                anchor=MSO_ANCHOR.MIDDLE, align=PP_ALIGN.CENTER, space=0)
        cx += bw + 6
    textbox(sl, x, y + h + 6, w, 34, "0                         дні від початку збору                         24",
            size=24, color=GREY, align=PP_ALIGN.CENTER)
    return h + 40


slide("concept", 1, "Розділ 2 · концепція", "Задум: конвеєр, у якому кожен спірний крок можна замінити",
      [(0, [Img("../../figures_v2/color/ch2/2_01_konveier.png", 250, "Конвеєр аналізу зі змінними кроками", gap=24),
            Row([Box("**Далі для кожної теми:** назва (заголовок, найближчий до центру теми; ключові слова c-TF-IDF), "
                     "тренд із 6 статусів (нова, росте, пік, згасає, стабільна, повернулася), першоджерело події.",
                     border=GREY),
                 Box("**9 конвеєрів** із 27 можливих поєднань методів; сусідні відрізняються **одним кроком**. Базова "
                     "лінія `baseline-2025` (e5 + поріг + жадібне групування) відтворює «Хроніку» 2025.", border=GREEN)])])],
      main="Там, де немає очевидно найкращого методу, крок зроблено змінним, а переможця визначає вимірювання. Так одна "
           "система одночасно є продуктом для читача й лабораторією для порівняння алгоритмів.",
      notes="Пройти схему зліва направо: стаття приходить з RSS, передруки зливаються, далі три змінні кроки: перший перетворює "
            "текст на вектор, другий вирішує «та сама подія чи нова», третій збирає події в теми. Кольори кроків однакові на всіх слайдах.")

slide("stages", 1, "Розділи 2–4 · етапи роботи", "Робота пройшла сім етапів — від збору до інтерфейсу",
      [(0, [Flow([("1. Збір", "12 RSS, архіви, вікно 7 днів"), ("2. Синтетика", "новини з відомою відповіддю"),
                  ("3. Базові підходи", "TF-IDF, e5, пороги, три методи групування"), ("4. Власні моделі", "класифікатор пар, Leiden, донавчання e5")],
                 color=BLUE, size=24, gap=18),
            Fig(Flow([("5. Оцінювання", "B³-F1, NMI, довірчі інтервали"), ("6. Виправлення вад", "6 рішень «вимір → зміна → вимір»"),
                  ("7. Застосунок", "10 сторінок, 144 тести")], color=STEP["B"], size=24, gap=28), "Етапи виконання роботи"),
            Row([Box("**Зроблено повністю:** етапи 1–5 і 7; усі 9 конвеєрів, зокрема з донавченою e5, обчислюються й порівнюються; сайт "
                     "працює на реальних новинах.", border=BLUE),
                 Box("**У процесі:** безперервний збір ≥ 3 тижнів і ручна розмітка реальних новин → перенавчання e5 і "
                     "остаточна перевірка гіпотез 1–3.", border=ORANGE)])])],
      main="Синтетичний набір дав змогу збудувати й налагодити весь конвеєр, не чекаючи тижнів ручної розмітки. Етап 6 — "
           "інженерний цикл: кожну ваду знайдено вимірюванням і перевірено повторним вимірюванням.",
      notes="Сім етапів, у записці — розділи 2–4. Чесно: розмітка реальних даних триває, тому частина гіпотез перевірена "
            "лише попередньо.")

slide("choice", 1, "Розділи 2–3 · вибір моделей і методів", "Що обрано для кожного кроку і чому",
      [(0, [Tb([["Крок", "Обрано", "Що це за модель", "Чому", "З чим порівнювали"],
                ["**Подання тексту**", "**multilingual-e5-small**, int8 [1]", "нейромережа-енкодер: 12 шарів, вектор 384 числа, 113 МБ",
                 "знає українську; працює на процесорі (157 статей/с)", "TF-IDF, донавчена e5"],
                ["**Рішення про подію**", "**LightGBM**, 200 дерев [2]", "градієнтний бустинг дерев рішень на 13 ознаках пари",
                 "поєднує схожість, час, сутності, числа; навчається за секунди", "фіксований поріг, поріг із часом"],
                ["**Групування в теми**", "**UMAP + HDBSCAN** [3, 4]; **Leiden** [5]", "щільнісна кластеризація; спільноти в графі",
                 "не потребують заданої кількості тем; Leiden гарантує зв’язні теми", "жадібне групування 2025 р."]],
               [14, 19, 23, 24, 20], title="Обрані моделі й методи для кожного кроку конвеєра"),
            Note("**Чому не велика мовна модель (LLM):** на сервері 4 ядра / 4 ГБ без відеокарти вона не вкладається в бюджет "
                 "30 с на перерахунок тижня; крім того, її рішення важко відтворити й порівняти метриками.")])],
      main="Кожен вибір підпорядкований двом вимогам: якість, підтверджена вимірюванням, і робота на слабкому сервері. Тому "
           "в робочому конвеєрі лише компактні моделі, що виконуються в .NET без відеокарти й без Python.",
      src=["Wang2024e5", "Ke2017", "McInnes2018umap", "Campello2013", "Traag2019"],
      notes="e5 — готова багатомовна нейромережа, квантована до 8-бітних чисел. LightGBM — не нейромережа, а ансамбль дерев: "
            "для 13 табличних ознак це найкращий вибір. Leiden реалізовано самостійно, бо для .NET його немає.")

slide("data", 2, "Розділ 3 · корпус", "Корпус: 1 188 статей 12 українських видань за тиждень",
      [(600, [Tb([["Джерело", "Статей", "Джерело", "Статей"],
                  ["Цензор.НЕТ", "254", "Інтерфакс-Україна", "53"], ["LB.ua", "207", "Главком", "46"],
                  ["УНІАН", "207", "Українська правда", "43"], ["Новинарня", "149", "ЛІГА.net", "41"],
                  ["Укрінформ", "72", "BBC Україна", "29"], ["Дзеркало тижня", "58", "Економічна правда", "29"]],
                 [31, 17, 35, 17], right=(1, 3), size=22, title="Кількість статей корпусу за джерелами"),
              Note("20–27.10.2026 · 87,5 % статей із зображенням · заголовок у середньому 11,7 слова, лід — 24,6")]),
       (0, [Img("color/korpus.png", 380, "Кількість статей корпусу за добу: цілодобово зібрано 2 дні з 8, решта — архіви стрічок")])],
      main="Майже дослівний передрук знайдено лише один: видання переписують новини своїми словами, тож повтори "
           "виявляються тільки групуванням за змістом. Збір був переривчастим — для розмітки потрібні ≥ 3 тижні безперервних даних.",
      notes="Корпус — реальні статті з RSS. На графіку повних днів лише два, тому для донавчання e5 корпус довелося доповнити копіями бази (3 433 статті за "
            "21.10–01.12), але безперервного збору ≥ 3 тижнів досі немає. Це головне обмеження роботи, і я його не приховую.")

slide("sets", 2, "Розділ 3 · набори даних з відомою істиною", "Два набори: синтетика для налагодження, розмітка для висновків",
      [(820, [Box("**Синтетичний набір** — генератор новин з відомою відповіддю: шаблони подій і тем, вигадані джерела, "
                  "різні формулювання, передруки, шум, усі форми трендів.\nЗерно 1 — навчання класифікатора пар · зерно 3 — підбір "
                  "порогів · **зерно 2 — тест: 185 статей, 45 подій, 26 тем**.", border=BLUE, gap=20),
              Box("**Реальна розмітка v1** (формується) — розмічає **автор** на сторінці застосунку: дві статті поруч, "
                  "клавіші J / K / L = «одна подія» / «різні» / «не впевнений». Мовні моделі й сторонні розмітники не "
                  "використовуються.\nЦіль: ≥ 1 500 пар; повтор 10 % пар через 7 днів, узгодженість κ ≥ 0,8 [1].",
                  border=ORANGE)]),
       (0, [Fig(Custom(split_draw, 170, gap=16), "Часове розбиття набору даних"),
            Note("Розбиття за часом, а не випадково: статті однієї події не потраплять і в навчання, і в тест."),
            Note("**Звідки правильні відповіді:** у синтетиці — від генератора; у реальних даних — з ручної розмітки. "
                 "Тестовий тиждень не використовується ні для навчання, ні для підбору параметрів."),
            Note("**κ (каппа Коена)** — збіг двох розміток з поправкою на випадковий; 0,8 — «майже повна згода».")])],
      main="Синтетика дає точну відповідь, але її події розділені надто чітко, тому вона годиться лише для перевірки "
           "коректності. Висновки щодо гіпотез мають право робитися тільки на реальній розмітці.",
      src=["Cohen1960"],
      notes="Розмітку роблю я сам, і це прямо записано. Пари для розмітки відбираються в зоні невизначеності — там, де "
            "моделі найчастіше помиляються. Часове розбиття захищає від витоку даних.")

slide("mA", 3, "Розділ 3.3 · подання тексту", "Подання тексту: нейромережа e5 перетворює новину на 384 числа",
      [(920, [Fig(Flow([("«query: » + текст", "заголовок і лід"), ("Токенізатор", "Unigram, ≤ 128 токенів"),
                    ("Трансформер", "12 шарів, вектор на токен"), ("Середнє", "і нормування → 384 числа")],
                   color=STEP["A"], size=23, gap=18), "Обчислення вектора статті моделлю e5"),
              T("**Навчання:** не потрібне — готові ваги multilingual-e5-small [1]; у роботі квантовано до 8-бітних "
                "чисел [2] і перенесено в .NET (ONNX Runtime). Перевірка — тест паритету з Python на 20 контрольних рядках.",
                size=24, gap=12),
              Note("**Косинусна схожість** — близькість векторів двох новин: 1 — однаковий зміст, ≈ 0 — непов’язаний. "
                   "Для e5 будь-які дві новини мають 0,75–0,8, для TF-IDF — близько 0.")]),
       (0, [Tb([["Показник", "TF-IDF", "e5"], ["Вектор", "4 096, розріджений", "384, щільний"],
                ["Швидкість, статей/с", "84 413", "157"], ["Розмір моделі", "—", "113 МБ"],
                ["Паритет .NET ↔ Python", "—", "токени 100 %, cos ≥ 0,999"],
                ["B³-F1 подій (поріг + жадібне)", "0,947", "0,955"], ["Подій на реальному тижні", "653–687", "783–795"]],
               [40, 28, 32], right=(1, 2), title="Порівняння подань тексту TF-IDF і e5")])],
      main="e5 розуміє зміст, а не лише слова: TF-IDF частіше зливає різні новини зі спільними словами в одну подію. Ціна — "
           "у 500 разів повільніше, але 157 статей/с із запасом перевищує потребу в 20 статей/с.",
      src=["Wang2024e5", "Jacob2018"],
      notes="Тест паритету виявив неочевидну розбіжність токенізатора між Python і .NET; після виправлення збіг 100 %. Без "
            "цього тесту вектори тихо псувалися б.", chain="A")

slide("mA3", 3, "Розділ 3.3 · донавчання e5", "Донавчання e5 на власних новинах виконано",
      [(760, [Img("../../figures_v2/color/ch3/3_05_a3_navchannia.png", 420, "Процес донавчання моделі e5 і її перенесення в .NET")]),
       (0, [T("**Навчання:** основа — multilingual-e5-small; 1 041 трійка зі статей **до** 28.11; 3 епохи, "
              "крок 2·10⁻⁵, пакет 32, розігрів 10 %; модель — sentence-transformers [1], цикл навчання власний, GPU.", size=25),
            T("**Функція втрат MNRL** [2] «притягує» вектори статей однієї події й «відштовхує» решту статей пакета.", size=25),
            T("{pos|Результат:} AUC на відкладених трійках 0,884 → 0,897. {neg|Обмеження:} незалежної розмітки пар немає.", size=25),
            Note("**Доменне донавчання:** модель, навчена на загальних текстах, після донавчання на текстах своєї галузі "
                 "зазвичай працює в ній краще [3].")])],
      main="Увесь шлях донавчання — від відбору пар до підключення в .NET — пройдено. На синтетиці перша гіпотеза "
           "не підтвердилась (події +0,8 в. п. замість 5); перевірка — на реальній розмітці.",
      src=["Reimers2019", "Henderson2017", "Gururangan2020"],
      notes="Пари формуються автоматично, без ручної розмітки: дві статті різних джерел, близькі в часі, зі спільними "
            "іменами. Складний негатив — та сама особа, але інша подія. Без умови на схожість готової e5 багато пар були про різні "
            "події. Якість пар перевірено вибірково (24 пари), незалежної розмітки немає.", chain="A")

slide("mB", 3, "Розділ 3.4 · рішення про подію", "Рішення про подію: LightGBM оцінює, чи стаття про ту саму подію",
      [(880, [T("**Для кожної нової статті** беруться 10 найближчих активних подій; модель оцінює кожну пару «стаття — "
                "подія» за **13 ознаками**: схожість ×3, сутності ×3, числа, час ×2, розмір ×2, джерело, заголовок.", size=24),
              T("**Навчання:** 200 дерев по 15 листків [1]; 899 пар синтетики (58 «та сама подія»), поділ 80 / 20 %; "
                "секунди на процесорі; поріг імовірності — за максимумом F1.", size=24),
              Tb([["Конвеєр e5 + … + HDBSCAN", "B³-F1 подій [95 % ДІ]"], ["поріг, що росте з часом", "0,982 [0,975; 1,000]"],
                  ["класифікатор LightGBM", "0,976 [0,967; 0,991]"]], [52, 48], right=(1,), size=22,
                 title="Якість подій з пороговим і навченим рішенням"),
              Note("**Позначення:** **ROC-AUC** — імовірність, що модель оцінить правильну пару вище за неправильну "
                   "(0,5 — навмання, 1 — без помилок); **F1** — середнє точності й повноти.")]),
       (0, [Img("../../figures_v2/color/ch3/3_02_vazhlyvist_b3.png", 400, "Внесок ознак у рішення класифікатора: на синтетиці домінують схожість і час")])],
      main="На синтетиці класифікатор досягає ROC-AUC 1,0 — це ознака простоти набору, а не досконалості моделі. Інтервали "
           "порогу й класифікатора перетинаються, тож перевага класифікатора (друга гіпотеза) може виявитися лише на реальних парах.",
      src=["Ke2017"],
      notes="LightGBM — ансамбль дерев: кожне наступне дерево виправляє помилки попередніх. Ознаки сутностей на синтетиці "
            "майже не працюють; на реальних новинах, де ті самі особи щодня в різних подіях, очікую іншу картину.", chain="B")

slide("mC", 3, "Розділ 2.6 · групування в теми", "Групування в теми: власний Leiden зрівнявся з HDBSCAN",
      [(940, [Tb([["Метод", "Як працює", "NMI тем (e5)"],
                  ["жадібний", "подія приєднується до найближчої теми, якщо схожість вище порогу", "{neg|0,279}"],
                  ["UMAP + HDBSCAN [1, 2]", "стиснення до 5 вимірів, пошук щільних скупчень", "0,869"],
                  ["граф + Leiden [3]", "граф 10 сусідів, спільноти з максимумом модулярності", "0,748 → **0,866**"]],
                 [27, 52, 21], right=(2,), title="Методи групування подій у теми"),
              T("**Налаштування:** роздільність Leiden γ = 1,8 для e5 і 1,2 для TF-IDF (підбір на наборі для "
                "налаштування). Фільтр зв’язності: NMI HDBSCAN 0,751 → 0,874; Leiden 0,762 → 0,893.", size=24),
              Note("**NMI** (нормалізована взаємна інформація) — наскільки знайдені теми збігаються з правильними: "
                   "0 — незалежні, 1 — повний збіг [4].")]),
       (0, [Fig(Flow([("1. Переміщення", "вершина переходить до сусідньої спільноти, якщо це покращує розбиття"),
                  ("2. Уточнення", "лишаються тільки добре зв’язані частини — відмінність від Louvain"),
                  ("3. Агрегація", "частини стискаються у вершини меншого графа; повтор")],
                 color=STEP["C"], vertical=True, size=19), "Етапи алгоритму Leiden"),
            Note("Перевірено на графі клубу карате Закарі: модулярність > 0,40.")])],
      main="Жадібний алгоритм 2025 р. з e5 працює як снігова куля: велика тема поглинає решту, і 26 тем зводяться до 2. "
           "Щільнісний і графовий методи цієї вади не мають; Leiden після підбору γ дає ту саму якість, що й HDBSCAN.",
      src=["McInnes2018umap", "Campello2013", "Traag2019", "Strehl2002"],
      notes="Чому снігова куля: в e5 будь-які дві новини мають схожість близько 0,8, тому центр великої теми близький до "
            "всього. Leiden для .NET не існувало — реалізовано самостійно, з контрактними тестами.", chain="C")

slide("trainsum", 3, "Розділ 3 · підсумок навчання й налаштування", "Що навчено, на чому і що це дало",
      [(0, [Tb([["Компонент", "Модель / метод", "Що навчали чи підбирали", "Дані", "Час", "До → після"],
                ["Подання e5", "multilingual-e5-small", "квантування int8, перенесення в .NET", "20 контрольних рядків", "хвилини",
                 "паритет токенів 100 %"],
                ["Донавчена e5", "e5 + донавчання", "3 епохи, втрати MNRL", "1 041 трійка з корпусу", "—", "AUC 0,884 → 0,897"],
                ["Пороги", "поріг схожості", "τ = 0,92 / 0,91 (e5); 0,24 / 0,16 (TF-IDF)", "синтетика, зерно 3", "секунди", "—"],
                ["Класифікатор пар", "LightGBM, 200 дерев", "ансамбль і поріг за F1", "899 пар, зерно 1", "секунди", "ROC-AUC 1,0 (синтетика)"],
                ["Leiden", "власна реалізація", "роздільність γ = 1,8 / 1,2", "синтетика, зерно 3", "секунди", "NMI 0,748 → 0,866"],
                ["HDBSCAN, Leiden", "фільтр зв’язності", "квантиль і ранговий критерій", "синтетика", "—", "NMI 0,751 → 0,874"]],
               [15, 16, 24, 17, 9, 19], size=22, title="Навчені й налаштовані компоненти"),
            Note("**Позначення:** τ — поріг рішення «та сама подія»; γ — роздільність Leiden (більше γ — дрібніші теми); "
                 "зерно — номер синтетичного набору.")])],
      main="Усе навчання й налаштування займає секунди на звичайному процесорі, тому моделі перенавчаються прямо з "
           "інтерфейсу «Лабораторії»; донавчання e5 виконується окремо, на відеокарті.",
      notes="Усі параметри підібрано на окремому наборі (зерно 3), а метрики рахуються на іншому (зерно 2) — тест не "
            "використовувався для налаштування.")

slide("metrics", 4, "Розділ 2.7 · метрики якості", "Оцінювання: B³-F1 для подій, NMI для тем, довірчі інтервали",
      [(900, [T("**B³-F1** (B-cubed) [1, 2] рахується для кожної статті: чи збігаються її «сусіди по групі» в системі з правильними."),
              Box("**Приклад.** Правильна подія — 4 статті. Система зібрала 3 з них разом і додала одну чужу. Для кожної з "
                  "трьох статей: точність 3/4, повнота 3/4 → F1 = 0,75. Чим ближче до 1, тим краще.", fill=PANEL),
              T("**NMI** [3] — збіг розбиття на теми з правильним (0…1). Оскільки NMI заохочує дрібні теми, поруч завжди "
                "показуються кількість тем і частка шуму.")]),
       (0, [T("**Довірчий інтервал (ДІ)** — 500 разів беремо випадкові 80 % правильних груп і перераховуємо метрику; "
              "межі — 2,5-й і 97,5-й перцентилі [4]."),
            Note("Беруться цілі групи, а не окремі статті: копія статті потрапила б у ту саму групу й штучно завищила точність."),
            T("**Метрики звірено** з бібліотекою scikit-learn на контрольних прикладах [5].")])],
      main="Метрики вибрано під дві різні задачі: для подій важлива кожна стаття (B³), для тем — загальна структура (NMI). "
           "Довірчі інтервали відрізняють справжню перевагу від випадкової: якщо інтервали перетинаються, переможця немає.",
      src=["Bagga1998", "Amigo2009", "Strehl2002", "Politis1994", "Pedregosa2011"],
      notes="Одна чужа стаття в групі знижує точність, одна загублена — повноту. Звірка зі scikit-learn потрібна, бо помилка "
            "в метриці знецінила б усі експерименти.")

slide("protocol", 4, "Розділ 2.7 · протокол експериментів", "Кожен експеримент змінює рівно один крок конвеєра",
      [(1000, [Tb([["Експеримент", "Фіксовано", "Варіюється", "Гіпотеза"],
                   ["1. Подання тексту", "поріг, HDBSCAN", "TF-IDF, e5, донавчена e5", "1"],
                   ["2. Рішення про подію", "найкраще подання", "поріг, поріг з часом, класифікатор", "2"],
                   ["3. Групування", "найкращі подання й рішення", "жадібне, HDBSCAN, Leiden", "3"],
                   ["4. Базова лінія", "—", "`baseline-2025` проти найкращого", "—"],
                   ["5. Абляція класифікатора", "найкращі подання й групування", "класифікатор без сутностей / часу / чисел", "—"],
                   ["6. Ресурси", "найкращий конвеєр", "профілі `lite` і `full`", "4"]], [26, 26, 35, 13], size=22,
                  title="План експериментів")]),
       (0, [T("**Як проводиться прогін:**"),
            T("статті тестового тижня подаються **у порядку часу** з віртуальним годинником — як у робочому режимі;\n"
              "кожна конфігурація застосовується до тесту **один раз**;\n"
              "звіт зберігає метрики з ДІ, швидкість, пам’ять і параметри машини.", num=True)])],
      main="Порівняння коректне лише тоді, коли конвеєри відрізняються одним кроком: інакше неможливо сказати, що саме дало "
           "виграш. Тому експерименти йдуть ланцюжком, і кожен наступний фіксує переможця попереднього.",
      notes="На синтетиці експерименти 1–4 вже виконано, результати далі. Остаточно експерименти 1–5 буде повторено на реальній розмітці.")

slide("syn", 5, "Розділ 3.5 · порівняння на синтетичному наборі", "Події знаходять усі, а теми ламає лише алгоритм 2025 р.",
      [(880, [Tb([["Конвеєр", "Склад", "B³-F1 подій", "NMI тем", "Тем / 26"],
                  ["`baseline-2025`", "e5 + поріг + жадібне", "0,955", "{neg|0,279}", "{neg|2}"],
                  ["`tfidf-baseline`", "TF-IDF + поріг + жадібне", "0,947", "0,867", "10"],
                  ["`classic`", "TF-IDF + класифікатор + HDBSCAN", "**0,984**", "0,862", "9"],
                  ["`classic-leiden`", "TF-IDF + поріг з часом + Leiden", "0,960", "0,867", "8"],
                  ["`e5`", "e5 + поріг з часом + HDBSCAN", "0,982", "**0,869**", "11"],
                  ["`e5-b3`", "e5 + класифікатор + HDBSCAN", "0,976", "0,865", "12"],
                  ["`e5-graph`", "e5 + класифікатор + Leiden", "0,976", "0,866", "9"]],
                 [25, 36, 14, 13, 12], right=(2, 3, 4), hl=(1,), size=20,
                 title="Метрики конвеєрів на синтетичному наборі (185 статей, 45 подій, 26 тем; більше — краще)")]),
       (0, [Img("../../figures_v2/color/ch3/3_03_metryky_syntetyka.png", 400, "B³-F1 подій і NMI тем з 95 % ДІ; колір — родина конвеєрів "
                                                    "(базові, на TF-IDF, на e5)")])],
      main="Для подій інтервали всіх конвеєрів перетинаються — синтетика не розрізняє способи подання тексту й рішення про подію. Для тем різниця "
           "разюча: алгоритм попередньої версії з e5 дає NMI 0,279 проти 0,87 в інших, інтервали не перетинаються.",
      notes="Базова лінія — точне відтворення «Хроніки» 2025: події знаходить майже так само, але зводить 26 тем до двох. "
            "Вада проявляється саме в поєднанні жадібного алгоритму з e5: з TF-IDF той самий алгоритм працює нормально.")

slide("real", 5, "Розділ 3.6 · поведінка на реальному корпусі", "На реальних новинах стара схема так само дає дві теми",
      [(780, [Tb([["Конвеєр", "Подій", "Тем", "Поза темами"], ["`baseline-2025`", "795", "{neg|16}", "109"],
                  ["`tfidf-baseline`", "687", "126", "282"], ["`classic`", "653", "31", "568"],
                  ["`e5` (активний на сайті)", "783", "59", "482"], ["`e5-b3`", "788", "53", "498"],
                  ["`e5-graph`", "788", "24", "250"]], [46, 17, 15, 22], right=(1, 2, 3), hl=(1,),
                 title="Результати конвеєрів на реальному корпусі"),
              Note("1 188 статей, 20–27.10.2026; розмітки ще немає, тому оцінка описова.")]),
       (0, [Img("color/realni_dvi_temy.png", 210, "Частка публікацій у двох найбільших темах на реальному корпусі"),
            T("{pos|Вдалі теми `e5`:} операція «Велес» (16 публікацій, 9 подій, 8 джерел); пошкодження Південного мосту "
              "з переправами й метро.", size=24),
            T("{neg|Помилки:} надто широкі теми — «здоров’я, рецепти, сад», футбол разом із біатлоном.", size=24)])],
      main="Вада базової лінії підтвердилася на двох незалежних наборах: 83 % реального корпусу вона склала у дві «теми» — "
           "«війна й переговори» та «бойові дії». Конвеєри з HDBSCAN і Leiden дають 24–59 змістовних тем.",
      notes="Тут немає метрик, лише підрахунки й перегляд складу тем. Широкі теми не помилкові за змістом, але занадто "
            "загальні — їх має розділити рівень підтем.")

slide("decisions", 5, "Розділ 3.8 · рішення за результатами вимірювань", "Вимірювання знайшли шість вад і хибного переможця",
      [(0, [Tb([["Виявлена вада", "Як виявлено", "Рішення", "Результат"],
                ["HDBSCAN зливає непов’язані події (заморозки, теніс, переговори)", "склад тем на синтетиці",
                 "перевірка зв’язності кластерів", "NMI HDBSCAN 0,751 → 0,874"],
                ["**За синтетикою активним став TF-IDF — на реальних новинах теми безглузді**", "відгук користувача",
                 "активний — e5, ранговий критерій", "**теми стали смисловими**"],
                ["Тиждень новин обробляється 55–200 с", "навантажувальний тест", "інкрементальні агрегати, розріджений добуток",
                 "e5 36 → 7 с; пам’ять 600 → 150 МБ"],
                ["Leiden з e5 зливає теми (6 з 26)", "порівняння конвеєрів", "γ — параметр подання", "NMI 0,748 → 0,866"],
                ["Розбіжність токенізації Python ↔ .NET", "тест паритету", "власний токенізатор Unigram", "збіг токенів 100 %"],
                ["Тема, що росте, отримує новий ідентифікатор", "аналіз трендів", "перекриття замість Жаккара",
                 "ідентифікатор стабільний"]], [34, 19, 25, 22], hl=(2,), title="Вади, виявлені вимірюваннями, і рішення")])],
      main="Найважливіший урок — другий рядок: за синтетичними метриками переміг TF-IDF, але реальні теми виявилися "
           "безглуздими, бо синтетика не містить різних подій зі спільними словами. Остаточний вибір — лише за реальною розміткою.",
      notes="Кожне рішення записане в журнал архітектурних рішень з числами «до — після». Це не підгонка, а цикл: вимір, "
            "проблема, зміна, повторний вимір.")

slide("perf", 5, "Розділи 3.7, 4.6 · ресурси", "Усі бюджети швидкодії виконано із запасом у 4–70 разів",
      [(0, [Tb([["Вимога", "Бюджет", "Виміряно", "Запас"],
                ["Відповідь сторінки (95-й перцентиль)", "≤ 500 мс", "2–7 мс", "≈ 70×"],
                ["Швидкість векторів e5 (int8, 2 потоки)", "≥ 20 статей/с", "157 статей/с", "≈ 8×"],
                ["Перерахунок тижня (5 000 статей), e5", "≤ 30 с", "6–7 с", "≈ 4×"],
                ["Те саме, TF-IDF", "≤ 30 с", "2,6–2,8 с", "≈ 11×"],
                ["Пам’ять процесу", "≤ 1 ГБ", "до 869 МБ (усі 7 конвеєрів)", "у роботі — 1 конвеєр"],
                ["Розмір моделі e5", "≤ 150 МБ", "113 МБ", "—"]], [40, 18, 26, 16], right=(1, 2, 3), size=26,
               title="Бюджети швидкодії та виміряні значення"),
            Note("**95-й перцентиль** — час, який не перевищують 95 % запитів. Вимірювання — на комп’ютері розробника з "
                 "обмеженням до 2 потоків, щоб наблизити умови до сервера з 4 ядрами.")])],
      main="Система вкладається в сервер без відеокарти: найповільніший етап — призначення подій (≈ 6 с на тиждень), а теми, "
           "назви й тренди разом займають менше 0,4 с. Перше обчислення векторів 5 000 статей — 68 с, далі з кешу.",
      notes="Бюджети — з нефункціональних вимог розділу 2. Вимірювання на самому цільовому сервері ще не виконано — це в "
            "обмеженнях.")

slide("hypres", 5, "Розділ 3.9 · стан перевірки гіпотез", "Гіпотези: одна попередньо підтверджена, три чекають даних",
      [(0, [Tb([["", "Гіпотеза", "Що отримано", "Стан"],
                ["1", "донавчена e5 краща за готову (≥ 5 в. п. B³-F1)", "на синтетиці: події 0,984 проти 0,976 (+0,8 в. п.), теми NMI 0,925 проти 0,865; ДІ перетинаються",
                 "{neg|на синтетиці не підтверджено}"],
                ["2", "класифікатор кращий за поріг (F1 пар ≥ +5 в. п.)",
                 "на синтетиці всі способи рішення дають B³-F1 0,947–0,984, ДІ перетинаються; AUC класифікатора = 1,0",
                 "{neg|на синтетиці не розрізняється}"],
                ["3", "HDBSCAN / Leiden кращі за жадібне (NMI ≥ +0,05)",
                 "NMI з e5: жадібне 0,279 → HDBSCAN 0,869, Leiden 0,866 (+0,59), ДІ не перетинаються; на реальних даних жадібне дає 2 гігантські теми",
                 "{pos|попередньо підтверджено}"],
                ["4", "`lite` ≤ 50 % пам’яті `full`", "`lite` вкладається в бюджети; `full` не реалізовано",
                 "{neg|не перевірено}"]], [5, 25, 48, 22], title="Стан перевірки гіпотез"),
            Note("**Позначення:** B³-F1 — якість подій, NMI — якість тем (0…1); в. п. — відсоткові пункти; ДІ — 95 % "
                 "довірчий інтервал; AUC — імовірність правильно впорядкувати пару (1 — без помилок).")])],
      main="Третю гіпотезу підтверджено двічі — на синтетиці з непересічними інтервалами й на реальному корпусі, хоча строго її "
           "ще треба перевірити за однакового рішення про подію. Перша й друга потребують реальної розмітки, четверта — профілю full.",
      notes="Жодну гіпотезу не спростовано, але й підтверджена поки лише одна. Для третьої порівнювали за різних способів рішення про подію — тому в "
            "плані є експеримент 3, де подання й рішення фіксуються.")

slide("arch", 6, "Розділи 2.8, 4 · архітектура", "Застосунок: навчання офлайн і один процес .NET онлайн",
      [(660, [Box("**Офлайн (один раз)**\n• Python 3.13: донавчання e5, експорт у ONNX int8\n• .NET «Лабораторія»: "
                  "навчання класифікатора, підбір τ і γ, експерименти\n• Результат — файли моделей і звіти",
                  border=GREY, fill=PANEL, gap=8),
              T("↓ файли моделей", size=28, color=GREY, gap=8),
              Box("**Онлайн (сервер 4 ядра / 4 ГБ)**\n• збір RSS кожні 15 хв → шина повідомлень\n• аналіз кожні 30 хв: "
                  "вікно 7 днів, подання → рішення → групування\n• сайт Blazor: 10 сторінок, рендеринг на сервері", border=BLUE)]),
       (0, [T("**Гексагональна архітектура** [1]: ядро не знає про базу, RSS чи моделі; кожен досліджуваний "
              "метод — **адаптер свого порту**."),
            Tb([["Склад рішення", ""], ["Проєктів .NET 10", "14 (ядро 2, адаптери 8, хости 4)"],
                ["Рядків коду / тестів", "≈ 8,2 тис. / ≈ 1,4 тис."], ["Автоматичних тестів", "144, з них 73 — адаптери"],
                ["Сховище", "SQLite; знімок аналізу в пам’яті"]], [42, 58], title="Склад програмного рішення"),
            Note("Контрактні тести: усі адаптери одного порту проходять однаковий набір вимог — тому порівняння чесне.")])],
      main="Python потрібен лише для одноразового навчання; на сервері працює один процес .NET, у якому нейромережа e5 "
           "виконується через ONNX Runtime. Заміна будь-якого підходу — інший адаптер, без змін решти коду.",
      src=["Cockburn2005"],
      notes="Дві частини: офлайн — навчання, онлайн — робота сайту. Архітектурні тести не дають ядру послатися на базу чи "
            "бібліотеку моделей: порушення не проходить збирання.")


def shot_slide(id, kicker, title, file, cap, side, main, notes, fig=None):
    from PIL import Image
    iw, ih = Image.open(IMG / file).size
    h = 470
    slide(id, 6, kicker, title, [(round(h * iw / ih), [Img(file, h, fig, shot=True)]),
                                 (0, [Note(cap), T(side, size=24, bullets=True)])],
          main=main, notes=notes)


shot_slide("scr_home", "Розділ 4.4 · сторінка «Огляд»", "«Про що зараз пишуть» — за кілька секунд", "scr_home.png",
           "Робоча система на реальних новинах, конвеєр `e5`.",
           "**Ліворуч** — карта тем: площа плитки пропорційна кількості публікацій, вкладені плитки — підтеми.\n"
           "**Праворуч** — теми, що зростають, з мініграфіком.\n"
           "Тренд завжди дубльовано текстом та іконкою, не лише кольором.",
           "Головна сторінка відповідає на перше питання читача: великі плитки — головні теми тижня, а список праворуч "
           "показує, що набирає обертів зараз. Усе будується автоматично з RSS, без участі редактора.",
           "Кожна плитка — тема, яку система зібрала сама. Праворуч — тренди за правилами швидкості й z-оцінки.",
           fig="Сторінка «Огляд»: карта тем і теми, що зростають")

shot_slide("scr_event", "Розділ 4.4 · сторінка події", "Подія: хронологія, першоджерело і поширення", "scr_event.png",
           "Публікації різних видань про одну подію.",
           "**Першоджерело** — найраніша публікація події.\n"
           "**Поширення** — затримка кожного джерела відносно першого.\n"
           "З події — перехід до теми з динамікою й підтемами.",
           "Сторінка відповідає на питання «хто повідомив першим»: видно, яке видання опублікувало новину раніше за інших "
           "і з якою затримкою її підхопили решта — цього не показує жоден з оглянутих агрегаторів.",
           "Це результат подання тексту й рішення про подію: статті різних видань автоматично зібрано в одну подію.",
           fig="Сторінка події: публікації, першоджерело й поширення")

shot_slide("scr_lab", "Розділ 4.4 · «Лабораторія»", "«Лабораторія»: порівняння конвеєрів в інтерфейсі", "scr_lab.png",
           "Усі конвеєри з метриками й довірчими інтервалами.",
           "Таблиця конвеєрів: B³-F1 подій, NMI тем, кількість тем, шум.\n"
           "Кнопки: перерахувати, підібрати пороги, навчити класифікатор пар.\n"
           "Поруч — розмітник пар (клавіші J / K / L).",
           "Дослідницька частина вбудована в сам застосунок: будь-який підхід перевіряється тими самими метриками, що й у "
           "записці, а нова розмітка одразу потрапляє в оцінювання.",
           "Цим інструментом отримано таблиці розділу 3.",
           fig="Сторінка «Лабораторія»: порівняння конвеєрів")

VIDEO = HERE.parent / "docx" / "Відеодемонстрація" / "Хроніка_2.0_демонстрація.mp4"
slide("video", 6, "Розділ 4 · відеодемонстрація", "Відеодемонстрація: застосунок на реальних новинах за 3,5 хв",
      [(1080, [Video(VIDEO, IMG / "video_poster.png", 540, "Відеодемонстрація роботи застосунку (3 хв 25 с; "
                                                             "натисніть на кадр, щоб відтворити)")]),
       (0, [Tb([["Час", "Що показано"], ["0:00", "Огляд: карта тем, теми, що ростуть"], ["0:39", "Список тем"],
                ["0:56", "Тема: динаміка, підтеми"], ["1:21", "Подія: першоджерело, поширення"],
                ["1:39", "Пошук"], ["1:53", "Джерела"], ["2:05", "«Лабораторія»: порівняння конвеєрів"],
                ["2:45", "Розмітка пар"], ["3:00", "Налаштування"], ["3:14", "Підсумок"]], [20, 80], size=20,
               title="Зміст відеодемонстрації"),
            Note("Дані — реальні новини 22.11.2026; субтитри й текст коментаря — у теці «Відеодемонстрація».")])],
      main="Відео показує повний сценарій користувача на реальних новинах: від карти тем до події з першоджерелом і "
           "порівняння конвеєрів у «Лабораторії». Усе працює в одному процесі .NET на звичайному комп’ютері.",
      notes="Якщо часу мало — показати фрагмент 0:00–1:39 (огляд, тема, подія) і перемотати до «Лабораторії» (2:05). "
            "Відео вбудовано у файл презентації; відтворюється кліком по кадру.")

slide("limits", 7, "Обмеження й перспективи", "Обмеження: бракує безперервних даних, а не коду",
      [(0, [Tb([["Обмеження", "Наслідок", "Що далі"],
                ["Корпус має 2 повні дні збору з 8", "e5 донавчено без незалежної розмітки; гіпотезу 1 не перевірено", "≥ 3 тижні безперервного збору"],
                ["Реальна розмітка ще формується", "гіпотези 2, 3 — лише на синтетиці й описово", "≥ 1 500 пар, κ ≥ 0,8; експерименти 1–5"],
                ["Синтетика надто «чиста»", "класифікатор має AUC 1,0; синтетика обрала хибного переможця", "висновки — лише на реальних даних"],
                ["Профіль `full` (PostgreSQL, Redis) не реалізовано", "гіпотезу 4 не перевірено", "реалізувати або переформулювати гіпотезу 4"],
                ["Вимірювання не на цільовому сервері", "запас швидкодії оцінено опосередковано", "прогін на VPS 4 ядра / 4 ГБ"],
                ["Широкі теми («здоров’я, рецепти, сад»)", "частина тем загальна для читача", "виміряти частку, підтеми"]],
               [36, 34, 30], size=26, title="Обмеження роботи й шляхи їх подолання")])],
      main="Усі обмеження стосуються обсягу даних і часу збору, а не принципів системи: інструменти розмітки, навчання й "
           "оцінювання готові, і після накопичення корпусу експерименти повторюються однією командою.",
      notes="Головне обмеження — дані. Код для донавчання, експериментів і розмітки готовий і перевірений тестами.")

slide("concl", 7, "Висновки", "Висновки за задачами і за гіпотезами",
      [(980, [T("**За задачами**", gap=8),
              T("Огляд: найкращий метод залежить від поєднання кроків → порівнювати разом.\n"
                "Спроєктовано конвеєр із трьома змінними кроками і 9 конфігурацій, що відрізняються одним кроком.\n"
                "Зібрано корпус 1 188 статей 12 видань, синтетичний набір і розмітник; розмітка триває.\n"
                "Навчено класифікатор пар (LightGBM), реалізовано Leiden і токенізатор у .NET; донавчено e5 (1 041 трійка).\n"
                "Порівняно 9 конвеєрів: події B³-F1 0,947–0,984; теми NMI 0,87 проти 0,279 у 2025 р.\n"
                "Застосунок: 10 сторінок, 144 тести, відповідь 2–7 мс, тиждень за 6–7 с.", size=24, num=True)]),
       (0, [T("**За гіпотезами**", gap=8),
            Tb([["№", "Висновок"], ["1", "{neg|не підтверджено} на синтетиці (+0,8 в. п. замість 5); реальних даних немає"],
                ["2", "{neg|не розрізняється} на синтетиці; потрібні реальні пари"],
                ["3", "{pos|попередньо підтверджено}: NMI +0,59, ДІ не перетинаються"],
                ["4", "{neg|не перевірено} — немає профілю full"]], [10, 90], title="Підсумок перевірки гіпотез")])],
      main="Створено працюючу систему, що структурує потік українських новин у події й теми на слабкому сервері, і "
           "методику вибору алгоритмів вимірюванням. Доведено: жадібне групування 2025 р. з e5 непридатне, HDBSCAN і Leiden — придатні.",
      notes="Висновки за задачами коротко, гіпотези — по кожній: що заявлено і що отримано. Новизна: конвеєр зі змінними "
            "кроками для українських новин, власні Leiden і токенізатор у .NET, класифікатор пар з ознаками сутностей і часу.")

def add_references():
    """Наскрізна нумерація джерел за першою згадкою в презентації."""
    for s in SLIDES:
        for key in s["src"]:
            if key not in REF_ORDER:
                REF_ORDER.append(key)
    return  # джерела показуються на слайдах, де на них посилаються (ДСТУ 8302:2015)
    items = [f"{n}. {dstu(k)}" for n, k in enumerate(REF_ORDER, 1)]
    pages, cur, h = [], [], 0
    for it in items:
        ih = est_lines(it, 20, R - L) * 20 * 1.2 + 6
        if cur and h + ih > 760:
            pages.append(cur)
            cur, h = [], 0
        cur.append(it)
        h += ih
    pages.append(cur)
    for p, page in enumerate(pages, 1):
        title = "Список використаних джерел" + (f" ({p}/{len(pages)})" if len(pages) > 1 else "")
        SLIDES.insert(len(SLIDES) - 1, dict(
            id=f"refs{p}", nav=7, kicker="Джерела · ДСТУ 8302:2015", title=title,
            cols=[(0, [T(it, size=20, gap=4) for it in page])], main=None, src=(),
            notes="Список джерел, на які є посилання в презентації; оформлено за ДСТУ 8302:2015.", chain=None,
            special=None))


slide("future", 7, "Перспективи", "Концепція подальшого розвитку застосунку",
      [(0, [Row([Box("**1. Дані й наука** (найближчі місяці)\n• безперервний збір ≥ 3 тижнів\n• розмітка ≥ 1 500 пар, "
                     "κ ≥ 0,8\n• перенавчання e5 і класифікатора на реальних парах\n• експерименти 1–5 → "
                     "перевірка гіпотез 1–3 і вибір активного конвеєра", border=STEP["A"], size=24),
                 Box("**2. Масштаб і надійність**\n• профіль `full`: PostgreSQL + pgvector, Redis Streams, .NET Aspire, "
                     "окремі воркери\n• розгортання через Docker Compose\n• перевірка гіпотези 4 на сервері 4 ядра / 4 ГБ\n"
                     "• наскрізні тести інтерфейсу (Playwright, axe)", border=STEP["B"], size=24),
                 Box("**3. Продукт для читача**\n• 15–30 джерел і повний текст статей\n• семантичний пошук за змістом\n"
                     "• розділення надто широких тем на підтеми\n• опційні стислі вижимки тем мовною моделлю (вимкнені "
                     "за замовчуванням)\n• інтеграція з мобільною «Хронікою»", border=STEP["C"], size=24)]),
            Fig(Flow([("Зараз", "lite, 12 джерел, синтетика + описово реальні дані"),
                      ("Етап 1", "реальна розмітка, перенавчені моделі, перевірені гіпотези"),
                      ("Етап 2", "профіль full, кілька процесів, моніторинг"),
                      ("Етап 3", "більше джерел, пошук, вижимки, мобільний клієнт")], color=BLUE, size=22),
                "Етапи розвитку «Хроніки 2.0»")])],
      main="Архітектура вже розрахована на розвиток: кожен новий метод чи сховище — це ще один адаптер порту з тими самими "
           "контрактними тестами, тому система росте без переписування ядра.",
      notes="Порядок важливий: спершу дані й перевірка гіпотез (наукова частина), потім масштаб, потім нові можливості для "
            "читача. Мовна модель — лише як опційний адаптер, не в основному конвеєрі.")

slide("thanks", None, "", "", [], special=thanks, notes="Подякувати й перейти до питань.")
add_references()


# =================================================================================================== ЗБИРАННЯ
def main():
    prs = Presentation()
    prs.slide_width, prs.slide_height = px(W), px(H)
    report = []
    NUM.update(fig=0, tab=0)
    import build_speech
    say = {n: text for n, _, text in build_speech.SLIDES}
    for i, s in enumerate(SLIDES, 1):
        s["say"] = say.get(i)
        build_slide(prs, i, s, len(SLIDES), report)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    prs.save(OUT)
    print("слайдів:", len(SLIDES), "->", OUT)
    for r in report:
        print("ПЕРЕВІРИТИ", r)
    if "--render" in sys.argv:
        render()


def render():
    """PPTX → PDF (LibreOffice) → PNG кожного слайда для візуальної перевірки."""
    import fitz
    RENDER.mkdir(exist_ok=True)
    for old in RENDER.glob("*"):
        old.unlink()
    soffice = r"C:\Program Files\LibreOffice\program\soffice.exe"
    subprocess.run([soffice, "--headless", "--convert-to", "pdf", "--outdir", str(RENDER), str(OUT)], check=True,
                   capture_output=True)
    pdf = RENDER / (OUT.stem + ".pdf")
    doc = fitz.open(pdf)
    for i, page in enumerate(doc, 1):
        page.get_pixmap(dpi=96).save(RENDER / f"{i:02d}_{SLIDES[i - 1]['id']}.png")
    print("PNG:", len(doc), "->", RENDER)


if __name__ == "__main__":
    main()
