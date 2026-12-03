"""Перемальовує рисунки розділу: Graphviz (.dot), PlantUML (.puml), matplotlib (.py) → PNG (300 dpi) і SVG.

Запуск:  python render_figures.py ch2            (вихідні коди — thesis/figures/src/ch2, результат — thesis/figures/ch2)
"""
import glob, os, subprocess, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
FIG = HERE.parent / "figures"
DOT = r"C:\Program Files\Graphviz\bin\dot.exe"
JAVA = glob.glob(r"C:\Program Files\Eclipse Adoptium\jre-21*\bin\java.exe")[0]
PUML = sorted((HERE / "tools").glob("plantuml-*.jar"))[-1]

ch = sys.argv[1]
src, out = FIG / "src" / ch, FIG / ch
out.mkdir(parents=True, exist_ok=True)
only = set(sys.argv[2:])
env = dict(os.environ, GRAPHVIZ_DOT=DOT)
for f in sorted(src.iterdir()):
    if only and f.stem not in only:
        continue
    if f.suffix == ".dot":
        for fmt in ("png", "svg"):
            subprocess.run([DOT, f"-T{fmt}", "-o", str(out / f"{f.stem}.{fmt}"), str(f)], check=True,
                           capture_output=True)
    elif f.suffix == ".puml":
        for fmt in ("png", "svg"):
            r = subprocess.run([JAVA, "-Djava.awt.headless=true", "-jar", str(PUML), f"-t{fmt}", "-charset", "UTF-8",
                                "-o", str(out), str(f)], env=env, capture_output=True, text=True)
            if r.returncode:
                print(r.stdout, r.stderr)
    elif f.suffix == ".py":
        subprocess.run([sys.executable, str(f)], check=True)
    else:
        continue
    print("ok", f.name)
