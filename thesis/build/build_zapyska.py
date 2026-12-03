"""Збирає повну пояснювальну записку в один .docx (і PDF для перегляду).

Склад (за зразком курсової кафедри): титульний аркуш → завдання → календарний план → анотація (укр./англ.)
→ зміст → перелік скорочень → вступ → розділи 1–4 → висновки → список використаних джерел → додатки.

Джерела тексту:
  text/zapyska/titul.yaml       — дані титулу, завдання й календарного плану ([..] — заповнити, виділяються жовтим);
  text/zapyska/1x–3x_*.md       — анотація, скорочення, вступ;  text/chN/*.md — розділи;
  text/zapyska/9x_*.md          — висновки, джерела, додатки ({{LISTING:шлях}} — лістинг файлу репозиторію).
Посилання [@Ключ] нумеруються наскрізно за першою згадкою; списки «джерел до розділу N» у записку не входять.
Зміст — поле Word із готовими пунктами (номери сторінок — за версткою LibreOffice; у Word оновлюються F9).
Числа {{PAGES}}, {{FIGURES}}, {{TABLES}}, … підставляються за результатами першого проходу.

Запуск:  python build_zapyska.py [--no-pdf]
Результат: ../docx/Записка/Хроніка_2.0_пояснювальна_записка.docx (+ .pdf)
"""
import argparse
import re
import subprocess
import sys
import tempfile
from pathlib import Path

import yaml
from docx import Document
from docx.enum.style import WD_STYLE_TYPE
from docx.enum.text import (WD_ALIGN_PARAGRAPH, WD_BREAK, WD_COLOR_INDEX, WD_TAB_ALIGNMENT,
                            WD_TAB_LEADER)
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Pt

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_docx as bd  # noqa: E402

HERE = Path(__file__).resolve().parent
THESIS = HERE.parent
ROOT = THESIS.parent
Z = THESIS / "text" / "zapyska"
OUT = THESIS / "docx" / "Записка" / "Хроніка_2.0_пояснювальна_записка.docx"
SOFFICE = r"C:\Program Files\LibreOffice\program\soffice.exe"
LO_PY = r"C:\Program Files\LibreOffice\program\python.exe"
CHAPTERS = ["ch1", "ch2", "ch3", "ch4"]
V2_EXCLUDE = {"3_01_korpus.png"}
PAGEBREAK = '```{=openxml}\n<w:p><w:r><w:br w:type="page"/></w:r></w:p>\n```'


# ---------------------------------------------------------------- українські числівники
def plural(n: int, one: str, few: str, many: str) -> str:
    if n % 10 == 1 and n % 100 != 11:
        w = one
    elif 2 <= n % 10 <= 4 and not 12 <= n % 100 <= 14:
        w = few
    else:
        w = many
    return f"{n} {w}"


WORDS = {1: "одного", 2: "двох", 3: "трьох", 4: "чотирьох", 5: "п'яти", 6: "шести", 7: "семи", 8: "восьми"}


# ---------------------------------------------------------------- Markdown тіла записки
def body_markdown() -> str:
    parts = [Z / "10_anotatsiia.md", Z / "20_skorochennia.md", Z / "30_vstup.md"]
    md = [p.read_text(encoding="utf-8") for p in parts]
    for ch in CHAPTERS:
        text = "\n\n".join(p.read_text(encoding="utf-8") for p in sorted((THESIS / "text" / ch).glob("*.md")))
        text = re.sub(r"\n#\s+СПИСОК ВИКОРИСТАНИХ ДЖЕРЕЛ ДО РОЗДІЛУ \d+\s*\n+\{\{BIBLIOGRAPHY\}\}\s*", "\n", text)
        md.append(text)
    md += [p.read_text(encoding="utf-8") for p in sorted(Z.glob("9*.md"))]
    md = "\n\n".join(md)

    def listing(m):
        code = (ROOT / m.group(1)).read_text(encoding="utf-8-sig").rstrip()
        return "```\n" + code.replace("—", "–").replace("→", "->") + "\n```"

    md = re.sub(r"\{\{LISTING:([^}]+)\}\}", listing, md)

    # покращені чорно-білі рисунки (figures_v2/bw), якщо є; 3_01_korpus — лише оригінал, бо v2 будується
    # з поточної бази, а не з корпусу 20–27.10.2026, описаного в тексті
    def figure(m):
        ch, name = m.group(1), m.group(2)
        v2 = f"figures_v2/bw/{ch}/{name}"
        if name not in V2_EXCLUDE and (THESIS / v2).exists():
            return f"]({v2})"
        return m.group(0)

    md = re.sub(r"\]\(figures/(ch\d)/([^)\s]+\.png)\)", figure, md)
    return md.replace("\\newpage", PAGEBREAK)


def stats(md: str, n_sources: int, pages: int) -> dict:
    figs = len(re.findall(r"^Рисунок [0-9А-ЯҐЄІЇ]+\.\d+ –", md, re.M))
    tabs = len(re.findall(r"^Таблиця [0-9А-ЯҐЄІЇ]+\.\d+ –", md, re.M))
    apps = len(re.findall(r"^# ДОДАТОК ", md, re.M))
    return {
        "PAGES": str(pages), "FIGURES": str(figs), "TABLES": str(tabs),
        "SOURCES_UK": plural(n_sources, "джерело", "джерела", "джерел"),
        "SOURCES_UK_NAMES": plural(n_sources, "найменування", "найменування", "найменувань"),
        "SOURCES_EN": f"{n_sources} references",
        "APPENDICES_UK": plural(apps, "додаток", "додатки", "додатків"),
        "APPENDICES_EN": f"{apps} appendices",
        "APPENDICES_COUNT_WORD": f"{WORDS.get(apps, apps)} {'додатка' if apps == 1 else 'додатків'}",
    }


# ---------------------------------------------------------------- титул, завдання, календарний план
class Front:
    """Абзаци й таблиці першої частини; додаються в кінець і потім переносяться на початок документа."""

    def __init__(self, doc):
        self.doc = doc

    def p(self, text="", align="center", bold=False, size=14, italic=False, indent_cm=0.0, space_after=0,
          underline_values=False, keep=False):
        par = self.doc.add_paragraph(style="Normal")
        f = par.paragraph_format
        f.first_line_indent = Cm(0)
        f.left_indent = Cm(indent_cm)
        f.space_before, f.space_after = Pt(0), Pt(space_after)
        f.line_spacing = 1.15
        f.keep_with_next = keep
        par.alignment = {"center": WD_ALIGN_PARAGRAPH.CENTER, "left": WD_ALIGN_PARAGRAPH.LEFT,
                         "right": WD_ALIGN_PARAGRAPH.RIGHT, "justify": WD_ALIGN_PARAGRAPH.JUSTIFY}[align]
        # «Мітка {значення}» — значення в фігурних дужках підкреслюється
        for chunk in re.split(r"(\{[^}]*\})", text):
            if not chunk:
                continue
            is_val = chunk.startswith("{") and chunk.endswith("}")
            self.run(par, chunk[1:-1] if is_val else chunk, bold=bold, size=size, italic=italic,
                     underline=is_val or underline_values)
        return par

    @staticmethod
    def run(par, text, bold=False, size=14, italic=False, underline=False):
        for piece in re.split(r"(\[[^\]]*\])", text):
            if not piece:
                continue
            r = par.add_run(piece)
            r.bold, r.italic, r.underline = bold or None, italic or None, underline or None
            r.font.size = Pt(size)
            if piece.startswith("[") and piece.endswith("]"):
                r.font.highlight_color = WD_COLOR_INDEX.YELLOW
        return par

    def blank(self, n=1):
        for _ in range(n):
            self.p("")

    def page_break(self):
        par = self.p("")
        par.add_run().add_break(WD_BREAK.PAGE)

    def table(self, rows, widths_cm, borders=False, size=14, header=False, aligns=None):
        t = self.doc.add_table(rows=len(rows), cols=len(widths_cm))
        t.autofit = False
        tblPr = t._tbl.tblPr
        b = OxmlElement("w:tblBorders")
        for side in ("top", "left", "bottom", "right", "insideH", "insideV"):
            e = OxmlElement(f"w:{side}")
            e.set(qn("w:val"), "single" if borders else "nil")
            if borders:
                e.set(qn("w:sz"), "4"); e.set(qn("w:color"), "000000")
            b.append(e)
        tblPr.append(b)
        # фіксовані ширини (LibreOffice ігнорує лише w:tcW без сітки й tblLayout)
        tw = OxmlElement("w:tblW"); tw.set(qn("w:w"), str(int(sum(widths_cm) * 567))); tw.set(qn("w:type"), "dxa")
        old = tblPr.find(qn("w:tblW"))
        if old is not None:
            tblPr.remove(old)
        tblPr.append(tw)
        lay = OxmlElement("w:tblLayout"); lay.set(qn("w:type"), "fixed"); tblPr.append(lay)
        grid = t._tbl.tblGrid
        for gc, w in zip(grid.findall(qn("w:gridCol")), widths_cm):
            gc.set(qn("w:w"), str(int(w * 567)))
        for i, row in enumerate(rows):
            for j, val in enumerate(row):
                cell = t.cell(i, j)
                cell.width = Cm(widths_cm[j])
                par = cell.paragraphs[0]
                par.style = self.doc.styles["Normal"]
                f = par.paragraph_format
                f.first_line_indent, f.space_after, f.line_spacing = Cm(0), Pt(0), 1.0
                al = (aligns[j] if aligns else "left")
                par.alignment = WD_ALIGN_PARAGRAPH.CENTER if al == "center" else WD_ALIGN_PARAGRAPH.LEFT
                small = isinstance(val, tuple)
                text = val[0] if small else str(val)
                self.run(par, text, bold=(header and i == 0), size=10 if small else size, italic=small)
        return t


def build_front(doc, d: dict):
    f = Front(doc)
    st, sv = d["student"], d["supervisor"]
    fem = st.get("gender") == "f"

    # --- титульний аркуш
    for line in ("МІНІСТЕРСТВО ОСВІТИ І НАУКИ УКРАЇНИ", d["university"], d["university2"]):
        f.p(line, bold=True)
    f.blank()
    f.p(d["institute"], bold=True)
    f.p(d["department"], bold=True)
    f.blank(5)
    f.p(d["topic"], bold=True, size=16)
    f.blank()
    f.p("Курсова робота", bold=True)
    f.p(d["level"], bold=True)
    f.blank(4)
    ind = 9.0
    f.p("Виконала:" if fem else "Виконав:", align="left", bold=True, italic=True, indent_cm=ind)
    group = f", {d['group']} групи" if d.get("group") else ""
    f.p(f"{'студентка' if fem else 'студент'} {d['course']} курсу{group}", align="left", indent_cm=ind)
    f.p(st["name"], align="left", indent_cm=ind)
    f.blank()
    f.p("Керівник:", align="left", bold=True, italic=True, indent_cm=ind)
    f.p(f"{sv['degree']},", align="left", indent_cm=ind)
    f.p(sv["position"], align="left", indent_cm=ind)
    f.p(sv["short"], align="left", indent_cm=ind)
    f.blank(6)
    f.p(d["city_year"], bold=True)
    f.page_break()

    # --- завдання
    f.p(d["university_full"], bold=True, space_after=6)
    f.p("Інститут {" + d["institute"] + "}", align="left")
    f.p("Кафедра {" + d["department_short"] + "}", align="left")
    f.p("Спеціальність {" + d["specialty"] + "}", align="left")
    f.p("Освітній ступінь {" + d["degree"] + "}", align="left")
    group = "   група {" + d["group"] + "}" if d.get("group") else ""
    f.p("Форма навчання {" + d["study_form"] + "}   курс {" + d["course"] + "}" + group,
        align="left", space_after=6)
    f.p("ЗАТВЕРДЖУЮ", align="left", bold=True, indent_cm=9.0)
    f.p("Завідувач кафедри ____________ " + d["head_of_department"], align="left", indent_cm=9.0)
    f.p(d.get("approved") or "«____» ______________ " + d["year"] + " р.", align="left", indent_cm=9.0, space_after=6)
    f.p("ЗАВДАННЯ", bold=True)
    f.p("НА КУРСОВУ РОБОТУ " + ("СТУДЕНТКИ" if fem else "СТУДЕНТА"), bold=True)
    f.p("{" + st["name_genitive"] + "}")
    f.p("(прізвище, ім'я, по батькові)", size=10, italic=True, space_after=6)
    items = [
        ("1. Тема роботи: ", "{" + d["topic"] + "}", d["protocol"]),
        ("2. Термін подання студентом закінченої роботи: ", d["deadline"], None),
        ("3. Вхідні дані до роботи: ", "{" + d["input_data"] + "}", None),
        ("4. Зміст розрахунково-пояснювальної записки (перелік питань, які треба розробити): ",
         "{" + "; ".join(d["contents"]) + "}", None),
        ("5. Перелік графічного, наочного матеріалу: ", "{" + d["graphics"] + "}", None),
        ("6. Консультант(и) курсової роботи: ", d["consultants"], None),
        ("7. Дата видачі завдання: ", d["issued"], None),
    ]
    for label, value, extra in items:
        par = f.p(label + value, align="justify")
        if extra:
            f.p(extra, align="left")

    f.page_break()
    # --- календарний план
    f.p("КАЛЕНДАРНИЙ ПЛАН ВИКОНАННЯ КУРСОВОЇ РОБОТИ", bold=True, space_after=6)
    rows = [["№", "Назва етапів курсової роботи", "Термін виконання етапів роботи", "Примітки"]]
    rows += [[str(i), *row] for i, row in enumerate(d["plan"], 1)]
    f.table(rows, [1.0, 9.5, 3.5, 2.5], borders=True, size=12, header=True,
            aligns=["center", "left", "center", "center"])
    f.blank()
    f.table([["Студентка" if fem else "Студент", "____________", st["short"]],
             ["", ("(підпис)",), ""],
             ["Науковий керівник", "____________", sv["short"]],
             ["", ("(підпис)",), ""],
             [d.get("signed") or "«____» ______________ " + d["year"] + " р.", "", ""]],
            [6.0, 4.5, 6.0], aligns=["left", "center", "left"])
    f.page_break()


def move_front_to_start(doc, n_before: int):
    body = doc.element.body
    children = [c for c in body.iterchildren() if c.tag != qn("w:sectPr")]
    new = children[n_before:]
    for i, el in enumerate(new):
        body.remove(el)
        body.insert(i, el)


# ---------------------------------------------------------------- зміст, стилі допоміжних абзаців
def toc_style(doc, level: int):
    """Стиль «toc N»: ліворуч без вирівнювання по ширині, номер сторінки праворуч із крапками."""
    name = f"toc {level}"
    try:
        st = doc.styles[name]
    except KeyError:
        st = doc.styles.add_style(name, WD_STYLE_TYPE.PARAGRAPH)
    st.base_style = doc.styles["Normal"]
    f = st.paragraph_format
    f.alignment = WD_ALIGN_PARAGRAPH.LEFT
    f.first_line_indent, f.left_indent, f.right_indent = Cm(0), Cm(0.5 * (level - 1)), Cm(1.0)
    f.space_before, f.space_after = Pt(0), Pt(0)
    s = doc.sections[0]
    width = s.page_width - s.left_margin - s.right_margin
    f.tab_stops.clear_all()
    f.tab_stops.add_tab_stop(width, WD_TAB_ALIGNMENT.RIGHT, WD_TAB_LEADER.DOTS)
    return st


def field_char(kind: str):
    r = OxmlElement("w:r")
    fc = OxmlElement("w:fldChar"); fc.set(qn("w:fldCharType"), kind); r.append(fc)
    return r


def field_instr(text: str):
    r = OxmlElement("w:r")
    it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve"); it.text = text; r.append(it)
    return r


def text_run(text=None):
    r = OxmlElement("w:r")
    if text is None:
        r.append(OxmlElement("w:tab"))
    else:
        t = OxmlElement("w:t"); t.set(qn("xml:space"), "preserve"); t.text = text; r.append(t)
    return r


def insert_toc(doc, pages: list):
    """Поле TOC із готовими пунктами (посилання + PAGEREF): зміст видно одразу, F9 його оновлює."""
    marker = next((p for p in doc.paragraphs if p.text.strip() == "{{TOC}}"), None)
    if marker is None:
        sys.exit("Не знайдено {{TOC}}")
    headings = []
    for p in doc.paragraphs:
        m = re.fullmatch(r"Heading ([1-3])", p.style.name)
        if m and p.text.strip():
            headings.append((p, int(m.group(1))))
    if pages and len(pages) != len(headings):
        sys.exit(f"Зміст: номерів сторінок {len(pages)}, а заголовків {len(headings)}")
    styles = {level: toc_style(doc, level) for level in (1, 2, 3)}

    for r in list(marker.runs):
        r._r.getparent().remove(r._r)
    marker.style = doc.styles["Normal"]
    marker.alignment = WD_ALIGN_PARAGRAPH.CENTER
    marker.paragraph_format.first_line_indent = Cm(0)
    marker.add_run("ЗМІСТ").bold = True

    last = marker._p
    for i, (heading, level) in enumerate(headings):
        anchor = f"_Toc{i + 1:06d}"
        start = OxmlElement("w:bookmarkStart"); start.set(qn("w:id"), str(9000 + i)); start.set(qn("w:name"), anchor)
        end = OxmlElement("w:bookmarkEnd"); end.set(qn("w:id"), str(9000 + i))
        ppr = heading._p.pPr
        ppr.addnext(start)
        heading._p.append(end)

        entry = doc.add_paragraph(style=styles[level])._p
        if i == 0:
            for el in (field_char("begin"), field_instr('TOC \\o "1-3" \\h \\z \\u'), field_char("separate")):
                entry.append(el)
        link = OxmlElement("w:hyperlink"); link.set(qn("w:anchor"), anchor); link.set(qn("w:history"), "1")
        title = " ".join(heading.text.split())
        number = str(pages[i]) if pages else "0"
        for el in (text_run(title), text_run(), field_char("begin"), field_instr(f" PAGEREF {anchor} \\h "),
                   field_char("separate"), text_run(number), field_char("end")):
            link.append(el)
        entry.append(link)
        if i == len(headings) - 1:
            entry.append(field_char("end"))
        last.addnext(entry)
        last = entry


def style_helpers(doc):
    for p in doc.paragraphs:
        name = p.style.name
        if name == "Заголовок без змісту":
            p.alignment = WD_ALIGN_PARAGRAPH.CENTER
            p.paragraph_format.first_line_indent = Cm(0)
            p.paragraph_format.space_after = Pt(12)
            for r in p.runs:
                r.bold = True
        elif name == "Скорочення":
            p.alignment = WD_ALIGN_PARAGRAPH.LEFT
            p.paragraph_format.first_line_indent = Cm(0)
        elif name.startswith("Heading 1") and p.text.startswith("ДОДАТОК"):
            pass
    # «Ключові слова:» — жирним
    for p in doc.paragraphs:
        if p.text.startswith(("Ключові слова:", "Keywords:", "Пояснювальна записка:", "Explanatory note:")):
            first = p.runs[0]
            label, _, rest = first.text.partition(":")
            first.text = rest
            lr = OxmlElement("w:r")
            rpr = OxmlElement("w:rPr"); rpr.append(OxmlElement("w:b")); lr.append(rpr)
            t = OxmlElement("w:t"); t.text = label + ":"; lr.append(t)
            first._r.addprevious(lr)


def update_fields_on_open(doc):
    settings = doc.settings.element
    u = OxmlElement("w:updateFields"); u.set(qn("w:val"), "true")
    settings.append(u)


# ---------------------------------------------------------------- PDF через LibreOffice з оновленим змістом
LO_SCRIPT = r'''
import sys, time, subprocess, uno
from com.sun.star.beans import PropertyValue
def prop(n, v):
    p = PropertyValue(); p.Name = n; p.Value = v; return p
src, pdf, soffice = sys.argv[1], sys.argv[2], sys.argv[3]
proc = subprocess.Popen([soffice, "--headless", "--invisible", "--norestore",
                         "--accept=pipe,name=khronika_zap;urp;"])
ctx = None
local = uno.getComponentContext()
resolver = local.ServiceManager.createInstanceWithContext("com.sun.star.bridge.UnoUrlResolver", local)
for _ in range(60):
    try:
        ctx = resolver.resolve("uno:pipe,name=khronika_zap;urp;StarOffice.ComponentContext"); break
    except Exception:
        time.sleep(0.5)
desktop = ctx.ServiceManager.createInstanceWithContext("com.sun.star.frame.Desktop", ctx)
doc = desktop.loadComponentFromURL(uno.systemPathToFileUrl(src), "_blank", 0, (prop("Hidden", True),))
idx = doc.getDocumentIndexes()
for i in range(idx.getCount()):
    idx.getByIndex(i).update()
doc.refresh()
idx = doc.getDocumentIndexes()
for i in range(idx.getCount()):
    idx.getByIndex(i).update()
doc.storeToURL(uno.systemPathToFileUrl(pdf), (prop("FilterName", "writer_pdf_Export"),))
with open(sys.argv[4], "w", encoding="utf-8") as fh:
    fh.write(idx.getByIndex(0).getAnchor().getString())
doc.close(True)
try:
    desktop.terminate()
except Exception:
    pass
proc.wait(timeout=30)
'''


def render_pdf(docx: Path, pdf: Path) -> tuple[int, list]:
    """Повертає кількість сторінок і номери сторінок пунктів змісту (за версткою LibreOffice)."""
    with tempfile.TemporaryDirectory() as tmp:
        script = Path(tmp) / "lo_toc.py"
        script.write_text(LO_SCRIPT, encoding="utf-8")
        index = Path(tmp) / "toc.txt"
        subprocess.run([LO_PY, str(script), str(docx), str(pdf), SOFFICE, str(index)], check=True, timeout=600)
        toc = [int(n) for n in re.findall(r"\t(\d+)[ \r]*(?=\n|$)", index.read_text(encoding="utf-8"))]
    import pymupdf
    return len(pymupdf.open(pdf)), toc


# ---------------------------------------------------------------- збирання
def build(numbers: dict, out: Path):
    sources = yaml.safe_load(bd.SOURCES.read_text(encoding="utf-8"))
    md = body_markdown()
    md, order = bd.cite_numbers(md, sources)
    md = bd.typography(md)
    md = md.replace("{{BIBLIOGRAPHY}}", bd.bibliography_md(order, sources))
    nums = stats(md, len(order), numbers.get("PAGES", 0))
    for k, v in nums.items():
        md = md.replace("{{" + k + "}}", v)

    tmp_md = HERE / "_tmp" / "zapyska.md"
    tmp_md.parent.mkdir(exist_ok=True)
    tmp_md.write_text(md, encoding="utf-8")
    raw = HERE / "_tmp" / "zapyska_raw.docx"
    subprocess.run([bd.PANDOC, str(tmp_md), "-f",
                    "markdown+pipe_tables+grid_tables+tex_math_dollars+fenced_divs+raw_attribute-implicit_figures",
                    "-t", "docx", "--reference-doc", str(bd.REF), "--resource-path", str(THESIS),
                    "--syntax-highlighting=none", "-o", str(raw)], check=True)

    doc = Document(raw)
    bd.fix_headings(doc)
    bd.fix_formulas(doc)
    bd.fix_figures(doc)
    bd.fix_tables(doc)
    bd.fix_lists(doc)
    style_helpers(doc)
    insert_toc(doc, numbers.get("TOC", []))

    n_before = len([c for c in doc.element.body.iterchildren() if c.tag != qn("w:sectPr")])
    build_front(doc, yaml.safe_load((Z / "titul.yaml").read_text(encoding="utf-8")))
    move_front_to_start(doc, n_before)

    bd.page_numbers(doc)
    doc.sections[0].different_first_page_header_footer = True  # без номера на титулі
    update_fields_on_open(doc)
    out.parent.mkdir(parents=True, exist_ok=True)
    doc.save(out)
    return nums


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--no-pdf", action="store_true", help="не рендерити PDF (числа сторінок не оновлюються)")
    a = ap.parse_args()
    nums = build({}, OUT)
    if a.no_pdf:
        print(f"OK: {OUT}  ({nums})"); return
    pdf = OUT.with_suffix(".pdf")
    pages, toc = render_pdf(OUT, pdf)
    nums = build({"PAGES": pages, "TOC": toc}, OUT)
    pages2, toc2 = render_pdf(OUT, pdf)
    if (pages2, toc2) != (pages, toc):
        sys.exit("Верстка змінилася між проходами: запустіть збирання ще раз і перевірте зміст")
    print(f"OK: {OUT}\n    {pdf}\n    сторінок: {pages2} (у тексті: {pages}); рисунків {nums['FIGURES']}, "
          f"таблиць {nums['TABLES']}, {nums['SOURCES_UK']}, {nums['APPENDICES_UK']}")


if __name__ == "__main__":
    main()
