"""Відеодемонстрація вебзастосунку «Хроніка 2.0» (~4 хв): усі сторінки, субтитри українською.

Потрібно: запущений сайт у режимі rss (http://localhost:5292, `dotnet run --project src/Hosts/Khronika.Web
--launch-profile rss`), Python з playwright (канал msedge), imageio-ffmpeg.
Результат: thesis/docx/Відеодемонстрація/ — Хроніка_2.0_демонстрація.mp4, .srt і captions.json
(для build_commentary.py).  Запуск:  python record_demo.py [http://localhost:5292]

Сцена розмітки ставить дві мітки й одразу скасовує їх (⌫), тож таблиця AnnotationPair лишається як була.
Підписи беруть числа з самих сторінок у момент запису, тому відповідають даним на день запису."""
import json
import re
import shutil
import subprocess
import sys
import time
from pathlib import Path

import imageio_ffmpeg
from playwright.sync_api import sync_playwright

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
OUT = ROOT / "thesis" / "docx" / "Відеодемонстрація"
RAW = HERE / "_raw"
BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5292").rstrip("/") + "/"
W, H = 1600, 900
NAME = "Хроніка_2.0_демонстрація"

# Субтитри + підсвічений курсор: шар на <html>, щоб Blazor його не перемальовував
OVERLAY = r"""
(() => {
  if (window.__kh) return; window.__kh = 1;
  const mk = () => {
    if (document.getElementById('kh-cap')) return;
    const cap = document.createElement('div'); cap.id = 'kh-cap';
    cap.style.cssText = 'position:fixed;left:50%;bottom:30px;transform:translateX(-50%);max-width:1280px;' +
      'background:rgba(15,23,42,.9);color:#fff;font:600 24px/1.35 Arial,sans-serif;padding:13px 24px;' +
      'border-radius:10px;border-left:6px solid #3b82f6;z-index:2147483647;pointer-events:none;' +
      'transition:opacity .35s;opacity:0;text-align:left';
    const cur = document.createElement('div'); cur.id = 'kh-cur';
    cur.style.cssText = 'position:fixed;left:-50px;top:-50px;width:22px;height:22px;border-radius:50%;' +
      'background:rgba(255,212,0,.55);border:2px solid #b45309;z-index:2147483647;pointer-events:none;' +
      'transform:translate(-50%,-50%);transition:width .15s,height .15s';
    document.documentElement.append(cap, cur);
    addEventListener('mousemove', e => { cur.style.left = e.clientX + 'px'; cur.style.top = e.clientY + 'px'; }, true);
    addEventListener('mousedown', () => { cur.style.width = cur.style.height = '34px'; }, true);
    addEventListener('mouseup', () => { cur.style.width = cur.style.height = '22px'; }, true);
  };
  if (document.readyState === 'loading') addEventListener('DOMContentLoaded', mk); else mk();
  window.__khCap = (t) => { mk(); const c = document.getElementById('kh-cap');
    if (!t) { c.style.opacity = 0; return; } c.textContent = t; c.style.opacity = 1; };
})();
"""

T0 = [0.0]
PAGE_T = [0.0]
CAPS = []  # [початок, кінець, субтитр, що на екрані, що говорити]


def now():
    return time.monotonic() - T0[0]


def close_cap():
    if CAPS and CAPS[-1][1] is None:
        CAPS[-1][1] = now()


def cap(pg, text, scene, say):
    """Показати субтитр і запам'ятати час, назву сцени й текст для озвучення."""
    close_cap()
    pg.evaluate("t => { if (!window.__khCap) { %s } window.__khCap(t); }" % OVERLAY.replace("\n", " "), text)
    CAPS.append([now(), None, text, scene, say])


def hide_cap(pg):
    close_cap()
    pg.evaluate("() => window.__khCap && window.__khCap('')")


def wait(pg, sec):
    pg.wait_for_timeout(int(sec * 1000))


def point(pg, loc, pause=0.4):
    loc.scroll_into_view_if_needed()
    # перший рядок елемента: у посилання, що переноситься на два рядки, центр рамки лежить між рядками
    b = loc.evaluate("e => { const r = e.getClientRects()[0] || e.getBoundingClientRect();"
                     " return {x: r.x, y: r.y, width: r.width, height: r.height}; }")
    x, y = b["x"] + b["width"] / 2, b["y"] + b["height"] / 2
    pg.mouse.move(x, y, steps=25)
    wait(pg, pause)
    return x, y


def move_click(pg, loc, pause=0.5):
    x, y = point(pg, loc, pause)
    pg.mouse.click(x, y)


def scroll(pg, dy, sec=1.6):
    pg.evaluate("d => window.scrollBy({top: d, behavior: 'smooth'})", dy)
    wait(pg, sec)


def top(pg, sec=1.0):
    pg.evaluate("window.scrollTo({top: 0, behavior: 'smooth'})")
    wait(pg, sec)


def settle(pg, sec=0.8):
    pg.wait_for_load_state("networkidle")
    wait(pg, sec)
    pg.evaluate(OVERLAY)


def nav(pg, href):
    """Перехід через бічне меню, як звичайний користувач."""
    hide_cap(pg)
    pg.evaluate("window.scrollTo(0, 0)")
    link = pg.locator(f'nav a[href="{href}"], aside a[href="{href}"], header a[href="{href}"]').first
    if link.count():
        move_click(pg, link, 0.3)
    else:
        pg.goto(BASE + href)
    settle(pg)


def text(pg, sel):
    return re.sub(r"\s+", " ", pg.locator(sel).first.inner_text()).strip()


def num(s):
    m = re.search(r"\d[\d\s  ]*", s)
    return m.group(0).strip() if m else "?"


def short(title, n=60):
    return title if len(title) <= n else title[:n].rsplit(" ", 1)[0] + "…"


def run():
    shutil.rmtree(RAW, ignore_errors=True)
    with sync_playwright() as pw:
        b = pw.chromium.launch(channel="msedge", headless=True)
        # прогрів: зібрати свіжі стрічки й перерахувати теми до запису (кнопка «Оновити зараз»)
        warm = b.new_page(viewport={"width": W, "height": H})
        warm.goto(BASE)
        warm.wait_for_load_state("networkidle")
        warm.get_by_role("button", name="Оновити зараз").click()
        warm.wait_for_timeout(1500)
        warm.get_by_role("button", name="Оновити зараз").wait_for(timeout=300000)
        for u in ("topics", "search?q=енергетика", "sources", "lab", "lab/compare?a=e5&b=baseline-2025", "lab/annotate"):
            warm.goto(BASE + u)
            warm.wait_for_load_state("networkidle")
        warm.close()

        ctx = b.new_context(viewport={"width": W, "height": H}, record_video_dir=str(RAW),
                            record_video_size={"width": W, "height": H}, locale="uk-UA", color_scheme="light")
        ctx.add_init_script(OVERLAY)
        pg = ctx.new_page()
        PAGE_T[0] = time.monotonic()
        pg.goto(BASE)
        settle(pg, 1.0)
        T0[0] = time.monotonic()
        pg.mouse.move(W / 2, H / 2)

        # 1. Огляд
        meta = text(pg, ".page-head__meta")  # «Дані на 22.11, 22:57 · 445 публікацій · 12 джерел»
        m = re.search(r"Дані на ([\d.]+), ([\d:]+) · (.+?) · (\d+) джерел", meta)
        day, hm, pubs, srcs = (m.groups() if m else ("?", "?", "?", "12"))
        cap(pg, f"«Хроніка 2.0» збирає новини з {srcs} українських RSS-стрічок і групує їх у події та теми. "
                f"Дані на {day}, {hm}: {pubs} за добу.",
            "Огляд: шапка",
            f"Це вебзастосунок «Хроніка 2.0». Він кожні 15 хвилин збирає новини з {srcs} українських RSS-стрічок, "
            f"склеює передруки і групує новини в події та теми. Дані актуальні на {day} о {hm}: за останню добу — {pubs}.")
        wait(pg, 6)
        tile = pg.locator('section[aria-labelledby="map-title"] a').first
        cap(pg, "Карта тем: площа плитки — кількість публікацій. Найбільші теми доби видно одразу.",
            "Огляд: карта тем (treemap)",
            "Головний елемент огляду — карта тем. Площа кожної плитки пропорційна кількості публікацій, "
            "тож найбільші теми доби видно з першого погляду. Наведення показує назву, кількість і тренд.")
        point(pg, tile, 1.5)
        pg.mouse.move(W * 0.45, H * 0.55, steps=30)
        wait(pg, 4)
        rising = pg.locator('aside[aria-labelledby="rising-title"]')
        cap(pg, "Праворуч — теми, що зростають: позначки «Росте», «Нова», «Пік» рахуються за динамікою публікацій.",
            "Огляд: «Зростають»",
            "Праворуч — список тем, що зростають. Статус тренду — «Росте», «Нова», «Пік», «Згасає» — система "
            "обчислює, порівнюючи кількість публікацій у поточному і попередньому вікні.")
        point(pg, rising, 1.0)
        wait(pg, 4.5)
        scroll(pg, 650, 1.8)
        cap(pg, "Нижче — останні події: час, заголовок, тема і скільки джерел про це написали.",
            "Огляд: «Останні події»",
            "Нижче — стрічка останніх подій: час, заголовок, тема, до якої належить подія, і кількість джерел, "
            "що про неї написали.")
        wait(pg, 4.5)

        # 2. Період 7 днів
        top(pg)
        hide_cap(pg)
        move_click(pg, pg.locator("a[title=\"7 днів\"]").first, 0.4)
        settle(pg)
        meta7 = text(pg, ".page-head__meta")
        m7 = re.search(r"· (.+?) · ", meta7)
        pubs7 = m7.group(1) if m7 else "?"
        cap(pg, f"Перемикач періоду: 24 години, 3 дні, 7 днів. За тиждень — {pubs7}, карта тем перебудовується.",
            "Огляд: період 7 днів",
            f"Угорі є перемикач періоду — 24 години, 3 дні або 7 днів. За тиждень у базі {pubs7}; "
            f"карта тем і тренди перераховуються під обраний період.")
        wait(pg, 5)
        refresh = pg.get_by_role("button", name="Оновити зараз")
        cap(pg, "«Оновити зараз» — позачерговий збір стрічок і перерахунок тем (автоматично — кожні 30 хв).",
            "Огляд: кнопка «Оновити зараз»",
            "Кнопка «Оновити зараз» запускає позачерговий збір стрічок і перерахунок тем; автоматично це "
            "відбувається кожні 30 хвилин, а статті старші за 7 днів видаляються.")
        point(pg, refresh, 1.0)
        wait(pg, 4)
        move_click(pg, pg.locator("a[title=\"24 години\"]").first, 0.3)
        settle(pg)

        # 3. Теми
        nav(pg, "topics")
        cnt = text(pg, ".page-head .meta")
        cap(pg, f"Сторінка «Теми»: {cnt}. Тренд, кількість публікацій і джерел, тональність, остання активність.",
            "Теми: таблиця",
            f"На сторінці «Теми» — таблиця: {cnt}. Для кожної теми — статус тренду, кількість публікацій і джерел, "
            f"середня тональність і час останньої активності. Під назвою — ключові слова теми.")
        wait(pg, 4)
        scroll(pg, 420, 1.6)
        wait(pg, 1.5)
        top(pg)
        move_click(pg, pg.locator('.segmented a').filter(has_text="Ростуть").first, 0.4)
        settle(pg)
        cnt_r = text(pg, ".page-head .meta")
        cap(pg, f"Фільтр за статусом «Ростуть» — {cnt_r}. Є також фільтр за назвою і сортування.",
            "Теми: фільтр «Ростуть»",
            f"Таблицю можна відфільтрувати за статусом. Наприклад, «Ростуть» — лишилось {cnt_r}. "
            f"Є також фільтр за назвою і сортування за кількістю публікацій чи свіжістю.")
        wait(pg, 4.5)
        move_click(pg, pg.locator('.segmented a').filter(has_text="Усі").first, 0.3)
        settle(pg)

        # 4. Сторінка теми (перша — найбільша)
        first_topic = pg.locator('table a[href^="topics/"]').first
        hide_cap(pg)
        move_click(pg, first_topic, 0.6)
        pg.wait_for_url(re.compile(r".*/topics/[^/?]+$"), timeout=20000)   # дочекатися переходу на сторінку теми
        settle(pg, 1.0)
        ttl = short(text(pg, "main h1"))
        tmeta = text(pg, "main .meta.num")
        cap(pg, f"Тема «{ttl}»: {tmeta}. Ключові слова — посилання на пошук.",
            "Тема: шапка",
            f"Відкриваю найбільшу тему — «{ttl}». У шапці — статус тренду, ключові слова, {tmeta}. "
            f"Кожне ключове слово — посилання на пошук.")
        wait(pg, 5)
        scroll(pg, 300, 1.6)
        cap(pg, "Графік активності: скільки публікацій виходило щогодини за останні 7 днів.",
            "Тема: графік активності",
            "Графік активності показує, скільки публікацій на цю тему виходило щогодини протягом тижня, "
            "і коли був пік.")
        wait(pg, 4)
        has_sub = pg.locator("#sub-title").count() > 0
        if has_sub:
            sub = pg.locator('section[aria-labelledby="sub-title"]')
            sub.scroll_into_view_if_needed()
            wait(pg, 0.6)
            cap(pg, "Підтеми: великі теми автоматично діляться на дрібніші — до двох рівнів.",
                "Тема: підтеми",
                "Великі теми система ділить на підтеми, до двох рівнів. Їх видно чипами з кількістю публікацій; "
                "кожна підтема має власну сторінку.")
            point(pg, sub.locator("a").first, 0.6)
            wait(pg, 3.5)
        pg.locator("#chrono-title").scroll_into_view_if_needed()
        scroll(pg, -80, 0.6)
        cap(pg, "Хронологія подій теми і праворуч — джерела: хто писав, хто був першим, тональність кожного.",
            "Тема: хронологія і джерела",
            "Ліворуч — хронологія подій теми, нові зверху, з першоджерелом кожної. Праворуч — джерела: "
            "скільки публікацій, скільки разів були першими і з якою тональністю писали.")
        wait(pg, 5)
        scroll(pg, 450, 1.6)
        cap(pg, "«Хто і де» — люди, організації й місця, що найчастіше згадуються; загальна тональність теми.",
            "Тема: сутності й тональність",
            "Нижче — блок «Хто і де»: люди, організації та місця, які найчастіше згадуються в темі, "
            "і загальна тональність теми за шкалою від мінус одного до плюс одного.")
        wait(pg, 4.5)

        # 5. Подія
        top(pg, 0.8)
        hide_cap(pg)
        ev = pg.locator('ol.timeline a[href^="events/"]').first
        move_click(pg, ev, 0.6)
        settle(pg, 1.0)
        orig = text(pg, "main")
        mo = re.search(r"Першоджерело (.+?) · ([\d.]+, [\d:]+) · (.+? публікаці\S*) · (\d+ джерел\S*)", orig)
        o_src, o_at, o_pubs, o_srcs = mo.groups() if mo else ("?", "?", "?", "?")
        cap(pg, f"Подія: першоджерело — {o_src}, {o_at}. Усього {o_pubs} у {o_srcs.replace('джерел', 'джерелах').replace('джерелаах','джерелах')}.",
            "Подія: першоджерело",
            f"Сторінка події відповідає на питання «хто написав першим». Тут першоджерело — {o_src}, "
            f"публікація о {o_at}; загалом про подію — {o_pubs}, {o_srcs}.")
        wait(pg, 5)
        spread = pg.get_by_text("Поширення від першої публікації").first
        spread.scroll_into_view_if_needed()
        scroll(pg, -60, 0.6)
        cap(pg, "Шкала поширення: коли кожне джерело підхопило новину відносно першої публікації.",
            "Подія: шкала поширення",
            "Шкала поширення показує, через скільки часу після першої публікації новину підхопило кожне "
            "наступне джерело — від хвилин до кількох годин.")
        wait(pg, 5)
        scroll(pg, 480, 1.8)
        cap(pg, "Публікації: оригінали й передруки (згорнуто), посилання ведуть на сайт видання.",
            "Подія: список публікацій",
            "Далі — усі публікації події. Майже дослівні передруки згорнуто під оригіналом, а кожне посилання "
            "відкриває статтю на сайті видання.")
        wait(pg, 4.5)

        # 6. Пошук
        nav(pg, "search")
        cap(pg, "Пошук за змістом, а не за словами: модель e5 порівнює смисл запиту і статей.",
            "Пошук: порожній стан",
            "Пошук працює за змістом, а не за точними словами: модель e5 перетворює запит і статті на "
            "вектори і порівнює їхній смисл. Під полем — приклади запитів.")
        box = pg.locator("#q-main")
        move_click(pg, box, 0.4)
        wait(pg, 1.0)
        pg.keyboard.type("енергетика", delay=110)
        wait(pg, 0.6)
        pg.keyboard.press("Enter")
        settle(pg, 1.2)
        res = text(pg, "main")
        mr = re.search(r"(\d+) результат\S* у (\d+) тем\S*", res)
        rs = f"{mr.group(1)} результатів у {mr.group(2)} темах" if mr else "результати"
        cap(pg, f"Запит «енергетика» — {rs}: знайдено й новини про відключення світла та атаки на ТЕС.",
            "Пошук: результати",
            f"Шукаю «енергетика». Маємо {rs}: результати згруповано за темами, і серед них — новини "
            f"про відключення світла та удари по ТЕС, хоча слова «енергетика» там може й не бути.")
        wait(pg, 4)
        scroll(pg, 420, 1.6)
        wait(pg, 2.5)

        # 7. Джерела
        nav(pg, "sources")
        cap(pg, "«Джерела»: скільки публікацій, як часто видання пише першим, оригінальність і затримка.",
            "Джерела: таблиця",
            "Сторінка «Джерела» порівнює видання: кількість публікацій за тиждень, частку подій, де видання "
            "було першим, оригінальність, тобто частку не-передруків, і середню затримку від першоджерела.")
        wait(pg, 5)
        scroll(pg, 380, 1.6)
        cap(pg, "Також — найчастіші теми кожного джерела і стан RSS-стрічки («Працює» / помилка).",
            "Джерела: теми і стан стрічки",
            "Для кожного джерела видно його найчастіші теми і стан RSS-стрічки — чи вдається її зчитати.")
        wait(pg, 4)

        # 8. Лабораторія
        nav(pg, "lab")

        def lab_to(sel, off=-90, sec=2.0):
            """Плавно прокрутити до блоку сторінки (з відступом під липку шапку)."""
            y = pg.locator(sel).first.bounding_box()["y"]
            scroll(pg, y + off, sec)

        cap(pg, "Лабораторія: перевіряємо, наскільки можна довіряти автоматичному групуванню новин у події й теми.",
            "Лабораторія: призначення",
            "Лабораторія — дослідницька частина роботи. Експеримент простий: беремо штучні новини, для яких відомо "
            "правильні події й теми, пропускаємо їх через різні конвеєри й порівнюємо результат з відповіддю. "
            "Дивимося на пари конвеєрів з однією відмінністю, щоб зрозуміти, який саме метод дав різницю.")
        wait(pg, 7)
        lab_to("#active")
        point(pg, pg.locator(".lab-choices").first, 0.4)
        cap(pg, "Тут обирається конвеєр, який показує сайт: за налаштуванням, автоматично або вручну.",
            "Лабораторія: який конвеєр показує сайт",
            "Тут обирається конвеєр, який формує сторінки «Огляд» і «Теми»: за налаштуванням застосунку, автоматично за "
            "найкращими метриками або вручну. Видно, який конвеєр активний зараз, чому і яка в нього оцінка. Автоматичний "
            "вибір подано з попередженням: метрики отримано на штучних даних, і вони можуть обрати хибного переможця.")
        wait(pg, 8)
        lab_to("#comp")
        cap(pg, "Конвеєр — три кроки: A — подання тексту, B — «та сама подія?», C — групування в теми.",
            "Лабораторія: кроки та методи",
            "Конвеєр складається з трьох кроків: A — подання тексту, B — рішення «та сама подія?», C — групування в "
            "теми. Для кожного кроку по три методи, і для кожного описано, як він працює, які має налаштування і коли "
            "доречний. Літера — це крок, цифра — лише номер варіанта, а не оцінка.")
        wait(pg, 7)
        scroll(pg, 420, 2.2)
        wait(pg, 4)
        lab_to("#params")
        cap(pg, "Пороги й параметри методів: поточні значення, що вони означають і як підібрані.",
            "Лабораторія: параметри методів",
            "Окрема таблиця показує числа, від яких залежить поведінка методів: порогів схожості, штраф за давність, "
            "поріг класифікатора, роздільність Leiden. Для кожного — поточне значення, що станеться при зміні й як "
            "його підібрано. Шкали TF-IDF і e5 різні, тому значення між ними порівнювати не можна.")
        wait(pg, 9)
        lab_to("#matrix")
        mt = ""
        try:
            mt = text(pg, "#matrix .lab-note")
        except Exception:
            pass
        mm = re.search(r"входить (\d+), оцінено (\d+)", mt)
        inset, tested = (mm.groups() if mm else ("9", "9"))
        cap(pg, f"З 27 можливих комбінацій у набір входить {inset}, оцінено {tested}; решта не входить у набір.",
            "Лабораторія: матриця комбінацій",
            f"Тут видно, чому перевіряється не все. Можливих комбінацій двадцять сім, у набір експерименту входить "
            f"{inset}, оцінено {tested}. Це базові варіанти для порівняння й пари, що відрізняються одним кроком; "
            f"повний перебір не робився.")
        wait(pg, 7)
        lab_to("#results")
        row = ""
        try:
            row = text(pg, "#results tbody tr")
        except Exception:
            pass
        cap(pg, "Результати на штучних новинах з відомою істиною: B³-F1 подій і NMI тем з 95 % інтервалами.",
            "Лабораторія: таблиця результатів",
            "Результати на тестовому наборі з відомою істиною: якість подій за B-cubed F1, якість тем за NMI з "
            "95-відсотковими інтервалами, швидкість і пам'ять. Помітка «на сайті» показує, який конвеєр зараз "
            "активний. Під таблицею — пояснення метрик і того, що означають помилки для аналітика: склеювання "
            "різних подій або розрив однієї.")
        wait(pg, 8)
        pairs = pg.get_by_text("Що дає заміна одного методу").first
        if pairs.count():
            y = pairs.bounding_box()["y"]
            scroll(pg, y - 90, 2.2)
            cap(pg, "Заміна одного методу: видно внесок кожного; якщо інтервали перетинаються, висновок невпевнений.",
                "Лабораторія: заміна одного методу",
                "Ось ключова таблиця: пари конвеєрів, що відрізняються рівно одним кроком, наприклад подання тексту "
                "TF-IDF проти e5. Видно, що саме дав окремий метод. Якщо інтервали перетинаються, впевнено казати, що "
                "один метод кращий, не можна.")
            wait(pg, 8)
        buttons = pg.get_by_text("Повторити експеримент").first
        if buttons.count():
            y = buttons.bounding_box()["y"]
            scroll(pg, y - 90, 2.0)
            cap(pg, "Кнопки підбирають пороги, навчають класифікатор і запускають експерименти; поруч — що кожна робить.",
                "Лабораторія: кнопки експериментів",
                "Кнопки вгорі підбирають пороги на окремому наборі, навчають класифікатор і запускають експерименти. "
                "Під кожною написано, що вона робить і що перезаписує. У відео я їх не натискаю, щоб не змінити "
                "збережені значення.")
            wait(pg, 6)
        lab_to("#live")
        cap(pg, "Пробний запуск на справжніх новинах: скільки подій і тем дає кожен конвеєр. Це не оцінка якості.",
            "Лабораторія: конвеєри на реальних даних",
            "Нижче — ті самі конвеєри на поточних реальних новинах: скільки подій і тем дає кожен. Це не оцінка якості: "
            "правильних відповідей для справжніх новин немає, тому більша чи менша кількість тем не означає кращий "
            "результат. Тут також можна зробити будь-який конвеєр активним.")
        wait(pg, 8)
        lab_to("#repro")
        cap(pg, "Відтворюваність: набори даних, місця збереження результатів і команда для командного рядка.",
            "Лабораторія: відтворюваність",
            "Унизу — відтворюваність: три незалежні штучні набори для навчання, підбору параметрів і оцінки, "
            "файли, де зберігаються результати, і команда для командного рядка, що робить те саме, що й кнопка.")
        wait(pg, 6)

        # 9. Порівняння
        hide_cap(pg)
        top(pg, 0.6)
        link = pg.locator('a[href^="lab/compare"]').first
        if link.count():
            move_click(pg, link, 0.5)
        else:
            pg.goto(BASE + "lab/compare?a=e5&b=baseline-2025")
        settle(pg, 1.0)
        cap(pg, "Порівняння двох конвеєрів на тих самих даних: найкращий за метриками проти алгоритму «Хроніки» 2025 року.",
            "Порівняння: дві карти тем",
            "Сторінка порівняння ставить два конвеєри поруч на тих самих даних. Тут найкращий за метриками проти "
            "відтворення алгоритму мобільної «Хроніки» 2025 року.")
        wait(pg, 3)
        scroll(pg, 160, 1.6)
        cap(pg, "Старий алгоритм зливає різні новини в одну величезну тему; новий розділяє їх.",
            "Порівняння: різниця карт",
            "Видно головну проблему старого алгоритму: різні новини злипаються в одну величезну тему, "
            "тоді як новий конвеєр розділяє їх на осмислені теми.")
        wait(pg, 5)
        y = pg.get_by_text("Розбіжності в подіях").first.bounding_box()["y"]
        scroll(pg, y - 90, 2.0)
        cap(pg, "Розбіжності: які саме статті один конвеєр об'єднав в одну подію, а інший — розділив.",
            "Порівняння: розбіжності в подіях",
            "Унизу — конкретні розбіжності: які статті один конвеєр об'єднав в одну подію, а інший розділив. "
            "Це допомагає аналізувати помилки.")
        wait(pg, 5)

        # 10. Розмітка
        hide_cap(pg)
        pg.goto(BASE + "lab/annotate")
        settle(pg, 1.2)
        cap(pg, "Розмітка пар: чи описують дві новини одну подію? Так збирається ручна істина для оцінки.",
            "Розмітка пар",
            "Сторінка розмітки потрібна, щоб зібрати ручну істину на реальних даних. Система показує пару новин "
            "і схожість за моделлю; людина вирішує, чи це одна подія.")
        wait(pg, 5)
        cap(pg, "Керування з клавіатури: J — одна подія, K — різні, L — не впевнений, ⌫ — назад.",
            "Розмітка: гарячі клавіші",
            "Розмічати можна з клавіатури: J — одна подія, K — різні, L — не впевнений, Backspace — повернутись. "
            "Кожна відповідь зберігається одразу, прогрес видно вгорі.")
        wait(pg, 1.5)
        pg.keyboard.press("j")
        wait(pg, 2.0)
        pg.keyboard.press("k")
        wait(pg, 2.0)
        pg.keyboard.press("Backspace")
        wait(pg, 1.5)
        pg.keyboard.press("Backspace")
        wait(pg, 2.0)

        # 11. Налаштування і темна тема
        nav(pg, "settings")
        cap(pg, "Налаштування: тема оформлення, активний конвеєр, розклад збору, список RSS-джерел.",
            "Налаштування",
            "У налаштуваннях — тема оформлення, джерело даних, активний конвеєр і розклад: збір кожні 15 хвилин, "
            "перерахунок кожні 30. Нижче — список RSS-джерел і форма додавання нового з перевіркою стрічки.")
        wait(pg, 4)
        scroll(pg, 520, 1.8)
        wait(pg, 2.5)
        top(pg, 0.8)
        dark = pg.locator('input[name=theme][value=dark]').first
        cap(pg, "Темна тема — ті самі дизайн-токени, контраст за WCAG 2.2 AA.",
            "Налаштування: темна тема",
            "Перемикаю на темну тему. Усі кольори задано дизайн-токенами, тож інтерфейс коректно виглядає "
            "в обох темах і відповідає контрасту WCAG 2.2 AA.")
        move_click(pg, dark, 0.5)
        wait(pg, 3.0)
        nav(pg, "./")  # «Огляд» у бічному меню
        cap(pg, "Огляд у темній темі. Інтерфейс адаптивний: 360, 768 і 1440 пікселів.",
            "Огляд: темна тема",
            "Так виглядає огляд у темній темі. Інтерфейс адаптивний — працює на телефоні, планшеті й десктопі.")
        wait(pg, 4.5)
        cap(pg, "«Хроніка 2.0» показує, про що пишуть, що зростає і хто написав першим — автоматично, щопівгодини.",
            "Підсумок",
            "Отже, «Хроніка 2.0» автоматично, щопівгодини показує, про що пишуть українські медіа, які теми "
            "зростають і хто першим повідомив про подію.")
        wait(pg, 5.5)
        # повернути світлу тему для наступних запусків
        hide_cap(pg)
        wait(pg, 0.8)
        total = now()
        try:
            pg.evaluate("localStorage.setItem('theme', 'system')")
        except Exception:
            pass
        video = pg.video.path()
        ctx.close()
        b.close()
    return Path(video), total


def srt_time(t):
    ms = int(round(t * 1000))
    return f"{ms // 3600000:02d}:{ms // 60000 % 60:02d}:{ms // 1000 % 60:02d},{ms % 1000:03d}"


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    video, total = run()
    skip = max(0.0, T0[0] - PAGE_T[0])  # відеозапис почався раніше за T0 — обрізаємо початок
    ff = imageio_ffmpeg.get_ffmpeg_exe()
    mp4 = OUT / f"{NAME}.mp4"
    subprocess.run([ff, "-y", "-ss", f"{skip:.2f}", "-i", str(video), "-t", f"{total:.2f}", "-c:v", "libx264",
                    "-pix_fmt", "yuv420p", "-preset", "medium", "-crf", "22", "-r", "30", "-movflags", "+faststart",
                    str(mp4)], check=True, capture_output=True)
    with open(OUT / f"{NAME}.srt", "w", encoding="utf-8") as f:
        for i, (a, z, t, *_ ) in enumerate(CAPS, 1):
            f.write(f"{i}\n{srt_time(a)} --> {srt_time(z)}\n{t}\n\n")
    (HERE / "captions.json").write_text(json.dumps({"total": total, "caps": CAPS}, ensure_ascii=False, indent=1),
                                        encoding="utf-8")
    shutil.rmtree(RAW, ignore_errors=True)
    print(f"{mp4}  тривалість ≈ {total:.0f} с, субтитрів: {len(CAPS)}")


if __name__ == "__main__":
    main()
