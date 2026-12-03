"""Перегляд зібраного .docx: конвертує в PDF (LibreOffice) і складає сторінки в сітки PNG (_tmp/render)."""
import glob, subprocess, sys
from pathlib import Path
import pymupdf
from PIL import Image

docx = Path(sys.argv[1]).resolve()
out = Path(__file__).resolve().parent / "_tmp" / "render"
out.mkdir(parents=True, exist_ok=True)
for f in out.glob("*"):
    f.unlink()
subprocess.run([r"C:\Program Files\LibreOffice\program\soffice.exe", "--headless", "--convert-to", "pdf",
                "--outdir", str(out), str(docx)], check=True, capture_output=True)
pdf = next(out.glob("*.pdf"))
d = pymupdf.open(pdf)
pages = []
for i, p in enumerate(d):
    fn = out / f"p{i + 1:02d}.png"
    p.get_pixmap(dpi=int(sys.argv[2]) if len(sys.argv) > 2 else 60).save(fn)
    pages.append(fn)
for k in range(0, len(pages), 6):
    ims = [Image.open(f) for f in pages[k:k + 6]]
    w, h = ims[0].size
    m = Image.new("RGB", (w * 3, h * 2), "white")
    for i, im in enumerate(ims):
        m.paste(im, ((i % 3) * w, (i // 3) * h))
    m.save(out / f"grid{k // 6 + 1}.png")
print("сторінок:", len(d))
