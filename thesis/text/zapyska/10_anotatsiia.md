::: {custom-style="Заголовок без змісту"}
АНОТАЦІЯ
:::

Пояснювальна записка: {{PAGES}} с., {{FIGURES}} рис., {{TABLES}} табл., {{SOURCES_UK}}, {{APPENDICES_UK}}.

Мета роботи – побудувати вебсистему, яка автоматично структурує потік українських новин в ієрархію «подія, тема, підтема», визначає тренди тем і першоджерело новин, та емпірично обґрунтувати вибір алгоритмів порівнянням кількох підходів.

У першому розділі проаналізовано системи агрегації новин і методи подання тексту, виявлення подій, групування в теми та оцінювання якості; сформульовано мету, задачі й чотири гіпотези з кількісними критеріями.

У другому розділі спроєктовано конвеєр зі змінними кроками: подання тексту (TF-IDF, модель e5, донавчена e5), рішення про подію (поріг, поріг із часовим спадом, класифікатор LightGBM) і групування в теми (жадібний, UMAP + HDBSCAN, Leiden), метрики B-cubed F1 і NMI та гексагональну архітектуру.

У третьому розділі описано корпус з 12 RSS-стрічок (1 188 статей за тиждень), синтетичний набір з відомою істиною й порівняння конвеєрів: алгоритм попередньої версії зводить 26 тем до 2 (NMI 0,279), а HDBSCAN і Leiden досягають NMI 0,869 і 0,866; конвеєр із донавченою e5 досягає NMI 0,925 на синтетичних даних.

У четвертому розділі описано реалізацію на .NET 10 в одному процесі, вебінтерфейс із «Лабораторією», 144 автоматичні тести і швидкодію: перерахунок тижня новин за 6–7 с на сервері без графічного прискорювача.

Ключові слова: КЛАСТЕРИЗАЦІЯ НОВИН, ВИЯВЛЕННЯ ПОДІЙ, ТЕМАТИЧНИЙ АНАЛІЗ, ВЕКТОРНЕ ПОДАННЯ ТЕКСТУ, E5, HDBSCAN, LEIDEN, LIGHTGBM, ГЕКСАГОНАЛЬНА АРХІТЕКТУРА, BLAZOR.

\newpage

::: {custom-style="Заголовок без змісту"}
ANNOTATION
:::

Explanatory note: {{PAGES}} pages, {{FIGURES}} figures, {{TABLES}} tables, {{SOURCES_EN}}, {{APPENDICES_EN}}.

The aim of the work is to build a web system that automatically structures the Ukrainian news stream into an "event, topic, subtopic" hierarchy, detects topic trends and the original source of news, and to justify the choice of algorithms empirically by comparing several approaches.

The first chapter analyses news aggregators and methods of text representation, event detection, topic clustering and quality assessment; the aim, the tasks and four hypotheses with quantitative criteria are formulated.

The second chapter designs a pipeline with interchangeable steps: text representation (TF-IDF, the e5 model, fine-tuned e5), the event decision (a threshold, a threshold with time decay, a LightGBM classifier) and topic clustering (greedy, UMAP + HDBSCAN, Leiden), the B-cubed F1 and NMI metrics and the hexagonal architecture.

The third chapter describes a corpus from 12 RSS feeds (1,188 articles per week), a synthetic dataset with known ground truth and the pipeline comparison: the previous version's algorithm merges 26 topics into 2 (NMI 0.279), while HDBSCAN and Leiden reach NMI 0.869 and 0.866; the pipeline with the fine-tuned e5 reaches NMI 0.925 on synthetic data.

The fourth chapter describes the implementation on .NET 10 in a single process, the web interface with a "Laboratory", 144 automated tests and performance: a week of news is recomputed in 6–7 s on a server without a graphics accelerator.

Keywords: NEWS CLUSTERING, EVENT DETECTION, TOPIC ANALYSIS, TEXT EMBEDDINGS, E5, HDBSCAN, LEIDEN, LIGHTGBM, HEXAGONAL ARCHITECTURE, BLAZOR.

\newpage

{{TOC}}
