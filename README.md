# ml/ — моделі Хроніки 2.0

Python використовується **лише для навчання й експорту**; інференс — у .NET (ONNX Runtime).

## A2 — базова модель e5-small (ONNX int8), без PyTorch

Офіційний репозиторій `intfloat/multilingual-e5-small` уже містить `onnx/model.onnx` (fp32), тож достатньо
квантизувати його (ADR-018) — команди в головному README. Скрипти:

| Скрипт | Що робить |
|---|---|
| `quantize_onnx.py` | fp32 ONNX → динамічна int8 + `tokenizer.json` + `model-card.md` |
| `parity_reference.py` | еталон ids токенізатора й ембедінгів для 20 контрольних рядків → `dotnet test --filter Category=Model` |

Залежності легкого шляху: `onnxruntime onnx tokenizers numpy` (Python 3.12–3.13).

## A3 — доменна адаптація на власних новинах (docs/04 §4.3.1)

Потрібні PyTorch і бібліотеки навчання (у `ml/.venv`, Python 3.13). Для відеокарти RTX 50-ї серії потрібна збірка з CUDA 12.8:

```powershell
ml/.venv/Scripts/python.exe -m pip install torch --index-url https://download.pytorch.org/whl/cu128
ml/.venv/Scripts/python.exe -m pip install "sentence-transformers>=3.0" "optimum[onnxruntime]>=1.21" datasets accelerate
```

1. Зібрати корпус зі всіх збережених копій бази (основна база тримає лише 7 днів; дублікати прибираються за Url):
   ```powershell
   python ml/export_corpus.py --db data/khronika.db --db data/_backup/khronika.db --out data/corpus/corpus.jsonl
   ```
2. Змайнити пари. `--exclude-after` відрізає найновіші статті (тестова частина, ADR-008); `--min-cos 0.90` залишає позитивні пари зі схожістю готової e5 не нижче 0,90. Без цієї умови значна частина «позитивних» пар стосується різних подій:
   ```powershell
   ml/.venv/Scripts/python.exe ml/mine_pairs.py --corpus data/corpus/corpus.jsonl --out data/pairs/pairs-v5.jsonl --exclude-after 2026-11-28 --min-cos 0.90
   ```
3. Переглянути вибірку пар (у розмітнику або очима): частка правильних позитивів має бути ≥ 0,85.
4. Навчити (власний цикл; один пакет не містить двох пар з однієї події; 10 % подій відкладено для перевірки; зберігається лише модель, що перевершила базову за AUC):
   ```powershell
   ml/.venv/Scripts/python.exe ml/train_embedder.py --pairs data/pairs/pairs-v5.jsonl --out ml/runs/e5-uk-news-ft-v1 --epochs 3
   ```
5. Експорт в ONNX int8, оригінальний `tokenizer.json` базової моделі й еталон паритету:
   ```powershell
   ml/.venv/Scripts/python.exe ml/export_onnx.py --model ml/runs/e5-uk-news-ft-v1 --out data/models/e5-uk-news-ft-v1
   Copy-Item data/models/e5-small-int8/tokenizer.json data/models/e5-uk-news-ft-v1/tokenizer.json -Force
   ml/.venv/Scripts/python.exe ml/parity_reference.py --model-dir data/models/e5-uk-news-ft-v1 --out data/parity/e5-uk-news-ft-v1.json
   ```
6. У .NET: `dotnet test --filter Category=Model`, потім `dotnet run --project src/Hosts/Khronika.Lab.Cli -- all --Khronika:DataSource=Rss` (підбір порогів і навчання B3 для A3, шкала схожості донавченої моделі інша) і перезапуск сайту.

Метрики перевірки в `training.json` обчислено на парах, відібраних тими самими правилами, що й навчальні, і з умовою на схожість готової e5; це контроль «модель не зіпсована», а не доказ якості. Доказ — розмітка реальних пар (`/lab/annotate`).
