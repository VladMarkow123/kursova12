"""Генерує покращені академічні рисунки (чорно-білий і кольоровий варіанти) в окрему теку thesis/figures_v2/.

Оригінальну теку thesis/figures/ не змінює.

Запуск:
  python render_figures_v2.py                 # усі розділи (ch1, ch2, ch3), обидва варіанти (bw, color)
  python render_figures_v2.py ch2             # лише розділ 2, обидва варіанти
  python render_figures_v2.py all --only bw   # усі розділи, лише чорно-білий варіант
"""
from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
THESIS = HERE.parent
SRC = THESIS / "figures" / "src"
OUT_ROOT = THESIS / "figures_v2"

SCRIPTS: dict[str, list[Path]] = {
    "ch1": [SRC / "ch1" / "build_ch1.py"],
    "ch2": [SRC / "ch2" / "build_ch2.py"],
    "ch3": [SRC / "ch3" / "build_ch3_diagrams.py", SRC / "ch3" / "build_ch3_charts.py"],
}


def main() -> None:
    p = argparse.ArgumentParser(description="Render v2 academic figures (bw + color) into thesis/figures_v2/")
    p.add_argument("chapter", nargs="?", default="all", choices=["all", "ch1", "ch2", "ch3"])
    p.add_argument("--only", choices=["bw", "color", "both"], default="both")
    args = p.parse_args()

    chapters = ["ch1", "ch2", "ch3"] if args.chapter == "all" else [args.chapter]
    variants = ["bw", "color"] if args.only == "both" else [args.only]

    for ch in chapters:
        for var in variants:
            out_dir = OUT_ROOT / var / ch
            out_dir.mkdir(parents=True, exist_ok=True)
            for script in SCRIPTS[ch]:
                subprocess.run([sys.executable, str(script), var, str(out_dir)], check=True)

    print(f"\nГотово! Усі рисунки збережено в {OUT_ROOT}")


if __name__ == "__main__":
    main()
