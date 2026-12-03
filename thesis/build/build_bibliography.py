"""Єдиний список використаних джерел записки (ДСТУ 8302:2015) і таблиця відповідності номерів.

Номери присвоюються за порядком першої згадки в тексті розділів 1 → 4 (вступ і висновки посилань не містять).
У файлах окремих розділів джерела пронумеровано в межах розділу; таблиця відповідності показує, який номер
у розділі відповідає номеру в єдиному списку (для перенумерації посилань під час об'єднання записки).

Запуск:  python build_bibliography.py
Результат: ../docx/Записка/Список_використаних_джерел.docx, ../docx/Записка/Відповідність_номерів_джерел.md
"""
import re
import sys
from pathlib import Path

import yaml

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_docx as bd  # noqa: E402

HERE = Path(__file__).resolve().parent
THESIS = HERE.parent
CHAPTERS = ["ch1", "ch2", "ch3", "ch4"]


def keys_in_order(md: str) -> list[str]:
    order = []
    for m in re.finditer(r"\[(@[^\]]+)\]", md):
        for k in m.group(1).split(";"):
            k = k.strip().lstrip("@")
            if k not in order:
                order.append(k)
    return order


def main() -> None:
    sources = yaml.safe_load(bd.SOURCES.read_text(encoding="utf-8"))
    unified, per_chapter = [], {}
    for ch in CHAPTERS:
        md = "\n\n".join(p.read_text(encoding="utf-8") for p in sorted((THESIS / "text" / ch).glob("*.md")))
        order = keys_in_order(md)
        per_chapter[ch] = order
        for k in order:
            if k not in unified:
                unified.append(k)
    missing = [k for k in unified if k not in sources]
    if missing:
        sys.exit(f"Немає в sources.yaml: {missing}")

    # docx: заголовок + нумерований список (ті самі стилі, що й у розділах)
    md = "# СПИСОК ВИКОРИСТАНИХ ДЖЕРЕЛ\n\n" + bd.bibliography_md(unified, sources)
    tmp = HERE / "_tmp" / "bibliography"
    tmp.mkdir(parents=True, exist_ok=True)
    (tmp / "00.md").write_text(md, encoding="utf-8")
    out = THESIS / "docx" / "Записка" / "Список_використаних_джерел.docx"
    import subprocess
    raw = HERE / "_tmp" / "bibliography_raw.docx"
    subprocess.run([bd.PANDOC, str(tmp / "00.md"), "-f", "markdown+fenced_divs", "-t", "docx",
                    "--reference-doc", str(bd.REF), "-o", str(raw)], check=True)
    from docx import Document
    doc = Document(raw)
    bd.page_numbers(doc)
    doc.save(out)

    # таблиця відповідності
    lines = ["# Відповідність номерів джерел: розділ → єдиний список", "",
             f"Єдиний список: {len(unified)} джерел (порядок першої згадки, розділи 1 → 4).", ""]
    for ch in CHAPTERS:
        lines += [f"## Розділ {ch[-1]}", "", "| № у розділі | № у єдиному списку | Ключ |", "|---|---|---|"]
        lines += [f"| {i} | {unified.index(k) + 1} | `{k}` |" for i, k in enumerate(per_chapter[ch], 1)]
        lines.append("")
    (THESIS / "docx" / "Записка" / "Відповідність_номерів_джерел.md").write_text("\n".join(lines), encoding="utf-8")
    print(f"OK: {out} — {len(unified)} джерел; по розділах: "
          + ", ".join(f"{c}: {len(v)}" for c, v in per_chapter.items()))


if __name__ == "__main__":
    main()
