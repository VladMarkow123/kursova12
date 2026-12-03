"""Коментар до відеодемонстрації «Хроніка 2.0» (.docx): таймкоди, що на екрані, субтитр і текст для озвучення.

Таймкоди, сцени й текст беруться з captions.json, який пише record_demo.py.  Запуск:  python build_commentary.py"""
import json
from datetime import date
from pathlib import Path

from docx import Document
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Mm, Pt, RGBColor

HERE = Path(__file__).resolve().parent
DIR = HERE.parents[1] / "docx" / "Відеодемонстрація"
OUT = DIR / "Коментар_до_відео.docx"
NAME = "Хроніка_2.0_демонстрація"

# Розділи відео: перша сцена розділу → назва розділу (для підзаголовків у таблиці)
SECTIONS = {
    "Огляд: шапка": "1. Огляд — головна сторінка",
    "Теми: таблиця": "2. Теми",
    "Тема: шапка": "3. Сторінка теми",
    "Подія: першоджерело": "4. Сторінка події — хто написав першим",
    "Пошук: порожній стан": "5. Пошук за змістом",
    "Джерела: таблиця": "6. Джерела",
    "Лабораторія: призначення": "7. Лабораторія — дослідницька частина",
    "Порівняння: дві карти тем": "8. Порівняння конвеєрів",
    "Розмітка пар": "9. Розмітка пар",
    "Налаштування": "10. Налаштування і тема оформлення",
}


def tc(t):
    return f"{int(t) // 60}:{int(t) % 60:02d}"


def set_font(style, size, bold=None, color=None):
    style.font.name = "Times New Roman"
    style.font.size = Pt(size)
    if color:
        style.font.color.rgb = color
    if bold is not None:
        style.font.bold = bold
    rpr = style.element.get_or_add_rPr()
    rf = rpr.find(qn("w:rFonts"))
    if rf is None:
        rf = OxmlElement("w:rFonts")
        rpr.append(rf)
    for a in ("w:ascii", "w:hAnsi", "w:cs", "w:eastAsia"):
        rf.set(qn(a), "Times New Roman")


def shade(cell, fill):
    sh = OxmlElement("w:shd")
    sh.set(qn("w:val"), "clear")
    sh.set(qn("w:color"), "auto")
    sh.set(qn("w:fill"), fill)
    cell._tc.get_or_add_tcPr().append(sh)


def repeat_header(row):
    trpr = row._tr.get_or_add_trPr()
    el = OxmlElement("w:tblHeader")
    el.set(qn("w:val"), "true")
    trpr.append(el)


data = json.loads((HERE / "captions.json").read_text(encoding="utf-8"))
caps, total = data["caps"], data["total"]

doc = Document()
s = doc.sections[0]
s.page_width, s.page_height = Mm(210), Mm(297)
s.left_margin = s.right_margin = Mm(16)
s.top_margin = s.bottom_margin = Mm(15)
set_font(doc.styles["Normal"], 12)
set_font(doc.styles["Title"], 17, True, RGBColor(0, 0, 0))
doc.add_paragraph("Коментар до відеодемонстрації «Хроніка 2.0»", style="Title")
p = doc.add_paragraph()
r = p.add_run(f"Відео: {NAME}.mp4, {tc(total)} хв, 1600×900, субтитри вшиті в кадр (окремо — {NAME}.srt). "
              f"Дані — реальні RSS 12 українських медіа станом на {date.today():%d.%m.%Y}. "
              f"Стовпець «Що говорити» — текст для озвучення під час показу; його можна читати замість субтитрів.")
r.italic = True
r.font.size = Pt(10.5)

# Короткий зміст: розділи з часом початку
doc.add_paragraph().add_run("Зміст відео").bold = True
for a, _z, _t, scene, _say in caps:
    if scene in SECTIONS:
        q = doc.add_paragraph(f"{tc(a)} — {SECTIONS[scene]}")
        q.paragraph_format.space_after = Pt(0)
        q.paragraph_format.left_indent = Mm(5)
doc.add_paragraph()

t = doc.add_table(rows=1, cols=3)
t.style = "Table Grid"
t.alignment = WD_TABLE_ALIGNMENT.CENTER
widths = [Mm(19), Mm(62), Mm(97)]
hdr = t.rows[0]
repeat_header(hdr)
for c, txt, w in zip(hdr.cells, ["Час", "Що на екрані / субтитр", "Що говорити"], widths):
    c.width = w
    c.paragraphs[0].add_run(txt).bold = True
    shade(c, "E8ECF1")
for a, z, sub, scene, say in caps:
    if scene in SECTIONS:
        sec = t.add_row()
        m = sec.cells[0].merge(sec.cells[2])
        m.paragraphs[0].add_run(SECTIONS[scene]).bold = True
        shade(m, "DCE6F5")
    row = t.add_row().cells
    for c, w in zip(row, widths):
        c.width = w
    row[0].paragraphs[0].add_run(f"{tc(a)}–{tc(z)}")
    row[1].paragraphs[0].add_run(scene).bold = True
    rr = row[1].add_paragraph().add_run(sub)
    rr.font.size = Pt(10)
    rr.italic = True
    row[2].paragraphs[0].add_run(say)
    shade(row[2], "EEF3FB")
for row in t.rows:
    for c in row.cells:
        for par in c.paragraphs:
            par.paragraph_format.space_after = Pt(0)

doc.add_paragraph()
doc.add_paragraph("Як перезаписати відео: запустити сайт у режимі rss (dotnet run --project src/Hosts/Khronika.Web "
                  "--launch-profile rss), потім python record_demo.py і python build_commentary.py у теці "
                  "thesis/presentation/video.")
doc.save(OUT)
print(OUT)
