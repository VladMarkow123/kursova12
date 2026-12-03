"""Свіжі скріншоти робочого застосунку для презентації: Playwright + Edge, вікно 1600×1000, масштаб 1,25.

Застосунок має бути запущений (профіль rss, бажано на копії бази).  Запуск:  python screenshots.py [http://localhost:5292]
Бічне меню обрізається; результат — img/scr_home.png, img/scr_event.png, img/scr_lab.png.
"""
import sys
from pathlib import Path

from PIL import Image
from playwright.sync_api import sync_playwright

BASE = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5292"
IMG = Path(__file__).resolve().parent / "img"
SCALE = 1.25


def shot(pg, url, name, wait_text=None, before=None, full=False):
    pg.goto(BASE + url)
    pg.wait_for_load_state("networkidle")
    if before:
        before(pg)
    if wait_text:
        pg.get_by_text(wait_text).first.wait_for(timeout=60000)
    pg.wait_for_timeout(1200)
    path = IMG / f"{name}.png"
    pg.screenshot(path=str(path), full_page=full)
    # обрізати бічне меню (ширина — за фактичним елементом навігації)
    left = pg.evaluate("""() => { const n = document.querySelector('.sidebar, nav.nav, body > div nav, aside.app-nav');
        if (!n) return 0; const r = n.getBoundingClientRect(); return r.left < 5 && r.height > 500 ? r.right : 0; }""")
    # обрізати поля до ширини контенту сторінки
    box = pg.evaluate("""() => { const h = document.querySelector('main h1'); const r = h.getBoundingClientRect();
        return [r.left, r.left + Math.min(1520, document.documentElement.clientWidth - 2 * r.left)]; }""")
    im = Image.open(path)
    x0 = max(int(left * SCALE), int(box[0] * SCALE) - 16)
    x1 = min(im.width, int(box[1] * SCALE) + 16)
    im.crop((x0, 0, x1, im.height)).save(path)
    print(name, url, "обрізано зліва:", left)


with sync_playwright() as p:
    b = p.chromium.launch(channel="msedge", headless=True)
    pg = b.new_page(viewport={"width": 1600, "height": 1000}, device_scale_factor=SCALE, color_scheme="light")
    shot(pg, "/", "scr_home")
    # подія з найбільшою кількістю джерел серед останніх подій головної сторінки
    pg.goto(BASE + "/topics")
    pg.wait_for_load_state("networkidle")
    links = pg.evaluate("""() => [...document.querySelectorAll('a[href^="topics/t-"]')].map(a => a.getAttribute('href'))""")
    best, best_n = None, -1
    for href in links[:12]:
        pg.goto(BASE + "/" + href)
        pg.wait_for_load_state("networkidle")
        for ev in pg.evaluate("""() => [...document.querySelectorAll('a[href^="events/"]')].map(a => a.getAttribute('href'))""")[:6]:
            pg.goto(BASE + "/" + ev)
            pg.wait_for_load_state("networkidle")
            n = pg.evaluate("() => document.querySelectorAll('main li, main tr').length")
            if n > best_n:
                best, best_n = ev, n
        if best_n > 12:
            break
    print("подія:", best, best_n)
    if best:
        # ілюстрацію події приховано, щоб у кадр помістився блок «Поширення»
        shot(pg, "/" + best, "scr_event",
             before=lambda q: q.evaluate("() => document.querySelectorAll('main figure, main img').forEach(e => e.style.display = 'none')"))

    def run_lab(q):
        q.get_by_role("button", name="Запустити експерименти").click()
        q.get_by_text("B³", exact=False).first.wait_for(timeout=300000)
        q.wait_for_load_state("networkidle")
        q.wait_for_timeout(2000)
        q.evaluate("() => document.querySelector('h2') && window.scrollTo(0, 0)")
    shot(pg, "/lab", "scr_lab", before=run_lab)
    b.close()
