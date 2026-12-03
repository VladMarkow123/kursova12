# Збирання пояснювальної записки «Хроніка 2.0» у .docx

Перенесено з «ФАКТУМ» (`C:\Faktum-main\thesis\build`). Python — `C:\prizma\.venv\Scripts\python.exe`
(`python-docx`, `PyYAML`, `matplotlib`, `pymupdf`); також потрібні pandoc, Graphviz, Java 21 + PlantUML (`tools/`), LibreOffice.

| Що | Де |
|---|---|
| Текст розділів (Markdown, частини збираються за алфавітом) | `thesis/text/chN/*.md` |
| Список джерел (ДСТУ 8302:2015), ключі `[@Ключ]` | `build/sources.yaml` |
| Шаблон стилів Word | `build/styles/khronika_reference.docx` (`make_reference.py`, інтервал 1,5) |
| Вихідні коди рисунків | `thesis/figures/src/chN/` → `thesis/figures/chN/` |
| PDF джерел (не в git) | `thesis/sources_pdf/` |
| Результат | `thesis/docx/Записка/` |

```
python make_reference.py                                   # шаблон стилів
python render_figures.py ch1                               # рисунки розділу
python build_docx.py ch1 --out "../docx/Записка/Розділ_1_Аналіз_предметної_області.docx"
python render_preview.py "../docx/Записка/Розділ_1_….docx" 70      # сторінки → _tmp/render/grid*.png
python build_bibliography.py                               # єдиний список джерел (після всіх розділів)
python build_zapyska.py                                    # повна записка: титул, завдання, план, анотація, зміст, вступ, розділи, висновки, джерела, додатки (+ PDF)
```

Правки — лише в Markdown; ручні правки у Word зникнуть при перезбиранні.
