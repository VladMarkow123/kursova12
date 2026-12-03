"""Збирає розділ пояснювальної записки з Markdown у .docx (стилі — styles/khronika_reference.docx).

Конвеєр: Markdown → (посилання на джерела, нерозривні пробіли) → pandoc → доопрацювання python-docx
(формули з нумерацією праворуч, таблиці з рамками, рисунки, списки з тире, нумерація сторінок).

Синтаксис у Markdown (thesis/text/chN/*.md, частини збираються за алфавітом назв файлів):
  [@Guo2022; @Nakov2021]        → [7, 8] — номери за порядком першої згадки (ДСТУ 8302:2015);
  {{BIBLIOGRAPHY}}              → список використаних джерел (з sources.yaml);
  ::: {custom-style="Формула"}  → $$ … $$ (1.1)  — формула по центру, номер праворуч;
  ::: {custom-style="Назва таблиці"} / {custom-style="Підпис рисунка"} — підписи;
  ![](figures/ch1/x.png){width=16cm} — рисунок (шлях від теки thesis/);
  # РОЗДІЛ 1 | НАЗВА — «|» стає розривом рядка в заголовку розділу.

Запуск:  python build_docx.py ch1 [--out ../docx/Записка/Розділ_1.docx]
"""
import argparse
import os
import re
import subprocess
import sys
from pathlib import Path

import yaml
from docx import Document
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Mm

HERE = Path(__file__).resolve().parent
THESIS = HERE.parent
REF = HERE / "styles" / "khronika_reference.docx"
SOURCES = HERE / "sources.yaml"
PANDOC = os.environ.get("PANDOC", str(Path(os.environ["LOCALAPPDATA"]) / "Pandoc" / "pandoc.exe"))
M = "http://schemas.openxmlformats.org/officeDocument/2006/math"
NBSP = " "


# ---------------------------------------------------------------- попередня обробка Markdown
def cite_numbers(md: str, sources: dict):
    order = []

    def repl(m):
        keys = [k.strip().lstrip("@") for k in m.group(1).split(";")]
        nums = []
        for k in keys:
            if k not in sources:
                sys.exit(f"Невідоме джерело: {k}")
            if k not in order:
                order.append(k)
            nums.append(order.index(k) + 1)
        return "[" + ", ".join(str(n) for n in sorted(nums)) + "]"

    md = re.sub(r"\[(@[^\]]+)\]", repl, md)
    return md, order


def bibliography_md(order, sources):
    out = []
    for i, k in enumerate(order, 1):
        out.append(f'::: {{custom-style="Джерело"}}\n{i}.{NBSP}{sources[k].strip()}\n:::\n')
    return "\n".join(out)


def typography(md: str) -> str:
    """Нерозривні пробіли: тисячі (84 401), числа з одиницями (73 %, 2022 р.), «рис. 1.1»."""
    lines, in_math = [], False
    for line in md.split("\n"):
        if line.strip().startswith("$$"):
            in_math = not in_math or line.strip().endswith("$$") and line.strip() != "$$"
        if not in_math and "$" not in line:
            line = re.sub(r"(?<=\d) (?=\d{3}\b)", NBSP, line)
            line = re.sub(r"(?<=\d) (?=(%|р\.|рр\.|с\.|млн|тис\.|млрд|ГБ|пп\.|в\. п\.))", NBSP, line)
            line = re.sub(r"\b(рис\.|табл\.|розд\.|підрозд\.|с\.|т\.|№) (?=\d)", r"\1" + NBSP, line)
        lines.append(line)
    return "\n".join(lines)


# ---------------------------------------------------------------- доопрацювання .docx
def style_id(doc, name):
    return doc.styles[name].style_id


def fix_formulas(doc):
    sid = style_id(doc, "Формула")
    # pandoc виносить текст після $$…$$ в окремий абзац — повертаємо номер у рядок формули
    prev = None
    for p in list(doc.paragraphs):
        if p.style.style_id == sid and re.fullmatch(r"\s*\(\d+\.\d+\)\s*", p.text) and prev is not None                 and prev.style.style_id == sid and prev._p.findall(f".//{{{M}}}oMathPara"):
            num = p.text.strip()
            r = OxmlElement("w:r"); t = OxmlElement("w:t"); t.text = num; r.append(t)
            prev._p.append(r)
            p._p.getparent().remove(p._p)
            continue
        prev = p
    for p in doc.paragraphs:
        if p.style.style_id != sid:
            continue
        el = p._p
        for omp in el.findall(f".//{{{M}}}oMathPara"):
            maths = omp.findall(f"{{{M}}}oMath")
            parent = omp.getparent()
            idx = parent.index(omp)
            parent.remove(omp)
            tab = OxmlElement("w:r"); tab.append(OxmlElement("w:tab"))
            parent.insert(idx, tab)
            for j, m in enumerate(maths):
                parent.insert(idx + 1 + j, m)
        # номер формули: перед «(N.N)» — табуляція вправо
        for r in el.findall(qn("w:r")):
            t = r.find(qn("w:t"))
            if t is not None and re.search(r"\(\d+\.\d+\)", t.text or ""):
                t.text = (t.text or "").strip()
                r.insert(list(r).index(t), OxmlElement("w:tab"))


def fix_headings(doc):
    h1 = style_id(doc, "Heading 1")
    for p in doc.paragraphs:
        if p.style.style_id != h1:
            continue
        for r in p.runs:
            if " | " in r.text:
                a, b = r.text.split(" | ", 1)
                r.text = a
                r._r.append(OxmlElement("w:br"))
                t = OxmlElement("w:t"); t.text = b
                t.set(qn("xml:space"), "preserve")
                r._r.append(t)


def fix_figures(doc):
    fig = doc.styles["Рисунок"]
    for p in doc.paragraphs:
        if p._p.findall(".//" + qn("w:drawing")):
            p.style = fig


def set_borders(tbl):
    tblPr = tbl._tbl.tblPr
    old = tblPr.find(qn("w:tblBorders"))
    if old is not None:
        tblPr.remove(old)
    b = OxmlElement("w:tblBorders")
    for side in ("top", "left", "bottom", "right", "insideH", "insideV"):
        e = OxmlElement(f"w:{side}")
        e.set(qn("w:val"), "single"); e.set(qn("w:sz"), "4"); e.set(qn("w:space"), "0"); e.set(qn("w:color"), "000000")
        b.append(e)
    tblPr.append(b)
    w = tblPr.find(qn("w:tblW"))
    if w is None:
        w = OxmlElement("w:tblW"); tblPr.append(w)
    w.set(qn("w:type"), "pct"); w.set(qn("w:w"), "5000")
    jc = tblPr.find(qn("w:jc"))
    if jc is None:
        jc = OxmlElement("w:jc"); tblPr.append(jc)
    jc.set(qn("w:val"), "center")
    mar = OxmlElement("w:tblCellMar")
    for side, v in (("left", 60), ("right", 60)):
        e = OxmlElement(f"w:{side}"); e.set(qn("w:w"), str(v)); e.set(qn("w:type"), "dxa"); mar.append(e)
    tblPr.append(mar)


def fix_tables(doc):
    body, head = doc.styles["Текст таблиці"], doc.styles["Заголовок таблиці"]
    for tbl in doc.tables:
        set_borders(tbl)
        for i, row in enumerate(tbl.rows):
            if i == 0:
                trPr = row._tr.get_or_add_trPr()
                h = OxmlElement("w:tblHeader"); trPr.append(h)
            cant = OxmlElement("w:cantSplit"); row._tr.get_or_add_trPr().append(cant)
            for cell in row.cells:
                tcPr = cell._tc.get_or_add_tcPr()
                va = OxmlElement("w:vAlign"); va.set(qn("w:val"), "center" if i == 0 else "top"); tcPr.append(va)
                for p in cell.paragraphs:
                    p.style = head if i == 0 else body
                    for r in p.runs:  # pandoc ставить жирний у заголовку власними розмітками
                        if i == 0:
                            r.bold = None


def fix_lists(doc):
    """Маркери списків — тире «–» (ДСТУ), нумерація — «1)»."""
    try:
        numbering = doc.part.numbering_part.element
    except Exception:
        return
    for lvl in numbering.iter(qn("w:lvl")):
        fmt = lvl.find(qn("w:numFmt"))
        txt = lvl.find(qn("w:lvlText"))
        if fmt is None or txt is None:
            continue
        ilvl = int(lvl.get(qn("w:ilvl")))
        if fmt.get(qn("w:val")) == "bullet":
            txt.set(qn("w:val"), "–")
            rpr = lvl.find(qn("w:rPr"))
            if rpr is None:
                rpr = OxmlElement("w:rPr"); lvl.append(rpr)
            for c in list(rpr):
                rpr.remove(c)
            rf = OxmlElement("w:rFonts")
            for a in ("w:ascii", "w:hAnsi", "w:cs"):
                rf.set(qn(a), "Times New Roman")
            rpr.append(rf)
        elif fmt.get(qn("w:val")) == "decimal" and ilvl == 0:
            txt.set(qn("w:val"), "%1)")
        # відступи: маркер на абзацному відступі 1,25 см
        ppr = lvl.find(qn("w:pPr"))
        if ppr is not None:
            ind = ppr.find(qn("w:ind"))
            if ind is not None:
                ind.set(qn("w:left"), str(709 + 360 * (ilvl + 1)))
                ind.set(qn("w:hanging"), "360")


def page_numbers(doc):
    for sec in doc.sections:
        sec.left_margin, sec.right_margin, sec.top_margin, sec.bottom_margin = Mm(30), Mm(15), Mm(20), Mm(20)
        hdr = sec.header
        p = hdr.paragraphs[0] if hdr.paragraphs else hdr.add_paragraph()
        p.style = doc.styles["Normal"]
        p.paragraph_format.first_line_indent = 0
        p.alignment = 2  # праворуч
        r = p.add_run()
        for kind, text in (("begin", None), (None, "PAGE"), ("end", None)):
            if kind:
                f = OxmlElement("w:fldChar"); f.set(qn("w:fldCharType"), kind); r._r.append(f)
            else:
                it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve"); it.text = text; r._r.append(it)


# ---------------------------------------------------------------- головна функція
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("chapter", help="тека з частинами розділу в thesis/text/, напр. ch1")
    ap.add_argument("--out", help="шлях до .docx")
    a = ap.parse_args()

    src_dir = THESIS / "text" / a.chapter
    parts = sorted(src_dir.glob("*.md"))
    md = "\n\n".join(p.read_text(encoding="utf-8") for p in parts)
    sources = yaml.safe_load(SOURCES.read_text(encoding="utf-8"))
    md, order = cite_numbers(md, sources)
    md = typography(md)
    md = md.replace("{{BIBLIOGRAPHY}}", bibliography_md(order, sources))

    tmp_md = HERE / "_tmp" / f"{a.chapter}.md"
    tmp_md.parent.mkdir(exist_ok=True)
    tmp_md.write_text(md, encoding="utf-8")
    out = Path(a.out) if a.out else THESIS / "docx" / "Записка" / f"{a.chapter}.docx"
    out.parent.mkdir(parents=True, exist_ok=True)
    raw = HERE / "_tmp" / f"{a.chapter}_raw.docx"
    cmd = [PANDOC, str(tmp_md), "-f", "markdown+pipe_tables+grid_tables+tex_math_dollars+fenced_divs-implicit_figures",
           "-t", "docx", "--reference-doc", str(REF), "--resource-path", str(THESIS),
           "--syntax-highlighting=none", "-o", str(raw)]
    subprocess.run(cmd, check=True)

    doc = Document(raw)
    fix_headings(doc)
    fix_formulas(doc)
    fix_figures(doc)
    fix_tables(doc)
    fix_lists(doc)
    page_numbers(doc)
    doc.save(out)
    print(f"OK: {out}  (частин: {len(parts)}, джерел: {len(order)})")


if __name__ == "__main__":
    main()
