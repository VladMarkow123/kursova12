# ДОДАТОК А | ЛІСТИНГ АЛГОРИТМУ LEIDEN

Власна реалізація алгоритму Leiden, що використовується для групування подій у теми (підрозд. 2.6.1, 4.3). Файл `src/Adapters/Khronika.Adapters.Clustering/Leiden.cs`.

{{LISTING:src/Adapters/Khronika.Adapters.Clustering/Leiden.cs}}

# ДОДАТОК Б | ЛІСТИНГ ВИЯВЛЕННЯ ПЕРЕДРУКІВ

Виявлення передруків методом MinHash з LSH (підрозд. 2.4.1). Файл `src/Adapters/Khronika.Adapters.Dedup/MinHashDuplicateDetector.cs`.

{{LISTING:src/Adapters/Khronika.Adapters.Dedup/MinHashDuplicateDetector.cs}}

# ДОДАТОК В | ЛІСТИНГ КЛАСИФІКАТОРА ПАР

Навчений класифікатор «та сама подія?» на основі ML.NET LightGBM (підрозд. 2.5.2, 3.4). Файл `src/Adapters/Khronika.Adapters.Ml.Classic/LightGbmPairMatcher.cs`.

{{LISTING:src/Adapters/Khronika.Adapters.Ml.Classic/LightGbmPairMatcher.cs}}

# ДОДАТОК Г | ІНСТРУКЦІЯ ЗАПУСКУ ТА РОЗГОРТАННЯ

Для запуску потрібен .NET SDK 10. Python 3.12–3.13 потрібен лише для навчання й квантування моделей (тека `ml/`).

Запуск на синтетичному наборі даних (працює офлайн і без моделей), вебінтерфейс – `http://localhost:5291`:

```
dotnet run --project src/Hosts/Khronika.Web --launch-profile fixtures
```

Запуск на реальних новинах (12 RSS-стрічок, збір кожні 15 хв, перерахунок тем кожні 30 хв), вебінтерфейс – `http://localhost:5292`:

```
dotnet run --project src/Hosts/Khronika.Web --launch-profile rss
```

Експерименти з командного рядка (підбір порогів, навчання класифікатора пар, порівняння конвеєрів):

```
dotnet run --project src/Hosts/Khronika.Lab.Cli -- all
```

Основні команди «Лабораторії» наведено в табл. Г.1.

::: {custom-style="Назва таблиці"}
Таблиця Г.1 – Команди консольного застосунку Khronika.Lab.Cli
:::

| Команда | Призначення |
|---|---|
| `tune` | підбір порогів схожості на валідаційному наборі |
| `train-matcher` | навчання класифікатора пар для кожного доступного подання тексту |
| `experiments` | порівняння всіх конвеєрів на тестовому наборі: B-cubed F1, NMI з 95 % ДІ, швидкість, пам'ять |
| `inspect --pipeline classic` | аналіз помилок: склад кожної теми порівняно з істиною |
| `fetch`, `backfill`, `export` | збір RSS, історія з архівів стрічок, експорт корпусу для донавчання моделі e5 |
| `bench`, `scale --articles 5000` | швидкість подань і навантаження «тиждень новин» |

Модель e5 завантажується з репозиторію Hugging Face (`intfloat/multilingual-e5-small`, формат ONNX) у теку `data/models/e5-small-fp32` і квантується до int8 (113 МБ) скриптом `ml/quantize_onnx.py`. Без моделі e5 працюють конвеєри на основі TF-IDF.

Розгортання на сервері (4 ядра, 4 ГБ):

```
dotnet publish src/Hosts/Khronika.Web -c Release -o publish
```

На сервері задається `ASPNETCORE_ENVIRONMENT=Production` (збір RSS і обчислення лише активного конвеєра), поруч копіюється тека `data/models/`, застосунок запускається командою `dotnet publish/Khronika.Web.dll` за зворотним проксі-сервером (nginx або Caddy). Перевірка стану – запит `/health/ready`. Автоматичні тести запускаються командою `dotnet test`.
