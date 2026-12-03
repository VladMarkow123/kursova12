# Робочий список джерел «Хроніка 2.0» (для розділів 1–4)

> **Правило:** у записку потрапляє лише джерело зі статусом ✅ або 🔁 після того, як відкрито сам PDF / сторінку
> ACL Anthology / DOI і звірено авторів, назву, рік, місце, сторінки. Цифри з чужих робіт — **лише з PDF**
> (зберегти в `thesis/sources_pdf/<Ключ>.pdf`). Ключ (`[@Ключ]`) використовується в планах і тексті; у `.docx`
> замінюється номером за ДСТУ 8302:2015 у порядку першої згадки (`thesis/build/sources.yaml`).
>
> **Статуси:**
> - 🔁 — уже перевірено й оформлено в дипломі «ФАКТУМ» (`C:\Faktum-main\thesis\build\sources.yaml`) — скопіювати запис;
> - ✅ — перевірено для цієї роботи (дата, посилання);
> - 🟢 — широко відома робота, бібліографію звірити за DOI / ACL Anthology / arXiv;
> - ⚠️ — потрібна перевірка існування й деталей (не вносити, доки не перевірено).

## A. Виявлення подій і кластеризація потоку новин

| Ключ | Бібліографія (чернетка) | Статус | Де |
|---|---|---|---|
| Allan2002 | Allan J. (ed.) Topic Detection and Tracking: Event-based Information Organization. Boston : Kluwer Academic Publishers, 2002. | 🟢 | 1.2, 1.5 |
| Allan1998 | Allan J., Papka R., Lavrenko V. On-line New Event Detection and Tracking // Proc. SIGIR 1998. P. 37–45. | 🟢 (альтернатива / доповнення до Allan2002) | 1.5 |
| Miranda2018 | Miranda S., Znotiņš A., Cohen S. B., Barzdins G. Multilingual Clustering of Streaming News // Proc. EMNLP 2018. P. 4535–4544. | 🟢 | 1.5, 2.5 |
| Staykovski2019 | Staykovski T., Barrón-Cedeño A., Da San Martino G., Nakov P. Dense vs. Sparse Representations for News Stream Clustering // Text2Story Workshop @ ECIR 2019. | ⚠️ перевірити місце публікації | 1.4 |
| Saravanakumar2021 | Saravanakumar K. K., Ballesteros M., Chandrasekaran M. K., McKeown K. Event-Driven News Stream Clustering using Entity-Aware Contextual Embeddings // Proc. EACL 2021. | 🟢 (звірити авторів) | 1.5, 2.5 |
| Broder1997 | Broder A. Z. On the Resemblance and Containment of Documents // Proc. Compression and Complexity of Sequences 1997. P. 21–29. | 🟢 | 1.5, 2.4 |
| Leskovec2020mmds | Leskovec J., Rajaraman A., Ullman J. D. Mining of Massive Datasets. 3rd ed. Cambridge University Press, 2020. (розд. 3 — LSH) | 🟢 | 1.5, 2.4 |
| Kleinberg2002 | Kleinberg J. Bursty and Hierarchical Structure in Streams // Proc. KDD 2002. P. 91–101. | 🟢 | 1.6 |

## B. Подання тексту

| Ключ | Бібліографія (чернетка) | Статус | Де |
|---|---|---|---|
| SaltonBuckley1988 | Salton G., Buckley C. Term-weighting Approaches in Automatic Text Retrieval // Information Processing & Management. 1988. Vol. 24, No. 5. P. 513–523. | 🟢 | 1.4, 2.4 |
| Deerwester1990 | Deerwester S. et al. Indexing by Latent Semantic Analysis // JASIS. 1990. Vol. 41, No. 6. P. 391–407. | 🟢 | 1.4 |
| Vaswani2017 | Vaswani A. et al. Attention Is All You Need // NeurIPS 2017. | 🔁 | 1.4 |
| Devlin2019 | Devlin J. et al. BERT // NAACL 2019. | 🔁 | 1.4 |
| Reimers2019 | Reimers N., Gurevych I. Sentence-BERT // EMNLP-IJCNLP 2019. | 🔁 | 1.4 |
| Wang2022e5 | Wang L., Yang N., Huang X. et al. Text Embeddings by Weakly-Supervised Contrastive Pre-training. arXiv:2212.03533, 2022. | 🟢 | 1.4 |
| Wang2024e5 | Wang L. et al. Multilingual E5 Text Embeddings: A Technical Report. arXiv:2402.05672, 2024. | 🔁 | 1.4, 2.4 |
| Henderson2017 | Henderson M. et al. Efficient Natural Language Response Suggestion for Smart Reply. arXiv:1705.00652, 2017. | 🟢 | 1.4, 2.4 |
| Gururangan2020 | Gururangan S. et al. Don't Stop Pretraining: Adapt Language Models to Domains and Tasks // ACL 2020. P. 8342–8360. | 🟢 | 1.4 |
| Wang2022gpl | Wang K., Thakur N., Reimers N., Gurevych I. GPL: Generative Pseudo Labeling for Unsupervised Domain Adaptation of Dense Retrieval // NAACL 2022. | 🟢 | 1.4 |
| Jacob2018 | Jacob B. et al. Quantization and Training of Neural Networks for Efficient Integer-Arithmetic-Only Inference // CVPR 2018. | 🟢 | 1.4, 2.4 |
| Oord2018 | van den Oord A. et al. Representation Learning with Contrastive Predictive Coding (InfoNCE). arXiv:1807.03748. | 🔁 (за потреби) | 2.4 |

## C. Кластеризація, графи, тематичне моделювання

| Ключ | Бібліографія (чернетка) | Статус | Де |
|---|---|---|---|
| Campello2013 | Campello R. J. G. B., Moulavi D., Sander J. Density-Based Clustering Based on Hierarchical Density Estimates // PAKDD 2013. LNCS 7819. P. 160–172. | 🟢 | 1.5, 2.6 |
| McInnes2017hdbscan | McInnes L., Healy J., Astels S. hdbscan: Hierarchical density based clustering // JOSS. 2017. Vol. 2, No. 11. 205. | 🟢 | 1.5 |
| McInnes2018umap | McInnes L., Healy J., Melville J. UMAP: Uniform Manifold Approximation and Projection for Dimension Reduction. arXiv:1802.03426, 2018. | 🟢 | 1.5, 2.6 |
| Blondel2008 | Blondel V. D. et al. Fast Unfolding of Communities in Large Networks // J. Stat. Mech. 2008. P10008. | 🟢 | 1.5 |
| Traag2019 | Traag V. A., Waltman L., van Eck N. J. From Louvain to Leiden: Guaranteeing Well-Connected Communities // Scientific Reports. 2019. Vol. 9. 5233. | 🟢 | 1.5, 2.6, 4.3 |
| Newman2004 | Newman M. E. J., Girvan M. Finding and Evaluating Community Structure in Networks // Phys. Rev. E. 2004. Vol. 69. 026113. | 🟢 | 2.6 (модулярність) |
| Zachary1977 | Zachary W. W. An Information Flow Model for Conflict and Fission in Small Groups // J. Anthropological Research. 1977. Vol. 33. P. 452–473. | 🟢 | 4.5 (тест Leiden) |
| Blei2003 | Blei D. M., Ng A. Y., Jordan M. I. Latent Dirichlet Allocation // JMLR. 2003. Vol. 3. P. 993–1022. | 🟢 | 1.5 |
| Grootendorst2022 | Grootendorst M. BERTopic: Neural Topic Modeling with a Class-based TF-IDF Procedure. arXiv:2203.05794, 2022. | 🟢 | 1.5, 2.6 |
| Ke2017 | Ke G. et al. LightGBM: A Highly Efficient Gradient Boosting Decision Tree // NeurIPS 2017. | 🟢 | 1.5, 2.5 |

## D. Оцінювання

| Ключ | Бібліографія (чернетка) | Статус | Де |
|---|---|---|---|
| Bagga1998 | Bagga A., Baldwin B. Algorithms for Scoring Coreference Chains // LREC 1998 Workshop on Linguistic Coreference. | 🟢 | 1.6, 2.7 |
| Amigo2009 | Amigó E., Gonzalo J., Artiles J., Verdejo F. A Comparison of Extrinsic Clustering Evaluation Metrics Based on Formal Constraints // Information Retrieval. 2009. Vol. 12. P. 461–486. | 🟢 | 1.6, 2.7 |
| Strehl2002 | Strehl A., Ghosh J. Cluster Ensembles — A Knowledge Reuse Framework for Combining Multiple Partitions // JMLR. 2002. Vol. 3. P. 583–617. | 🟢 | 1.6, 2.7 |
| Hubert1985 | Hubert L., Arabie P. Comparing Partitions // Journal of Classification. 1985. Vol. 2. P. 193–218. | 🟢 | 1.6, 2.7 |
| Cohen1960 | Cohen J. A Coefficient of Agreement for Nominal Scales // Educational and Psychological Measurement. 1960. Vol. 20, No. 1. P. 37–46. | 🟢 | 3.2 |
| Efron1979 | Efron B. Bootstrap Methods: Another Look at the Jackknife // Annals of Statistics. 1979. Vol. 7, No. 1. P. 1–26. | 🔁 | 2.7 |
| Pedregosa2011 | Pedregosa F. et al. Scikit-learn: Machine Learning in Python // JMLR. 2011. Vol. 12. P. 2825–2830. | 🟢 | 4.5 (еталон метрик) |

## E. Архітектура, інженерія, UI

| Ключ | Бібліографія (чернетка) | Статус | Де |
|---|---|---|---|
| Cockburn2005 | Cockburn A. Hexagonal Architecture (Ports and Adapters). 2005. URL. | 🔁 | 2.8 |
| Martin2017 | Martin R. C. Clean Architecture. Prentice Hall, 2017. | 🔁 | 2.8 |
| Gamma1994 | Gamma E. et al. Design Patterns. Addison-Wesley, 1994. | 🔁 | 2.8 (Strategy, Adapter) |
| OMG_UML | OMG Unified Modeling Language 2.5.1, 2017. | 🔁 | 2.8 |
| MS_Blazor | Microsoft. ASP.NET Core Blazor render modes (.NET 10). learn.microsoft.com. | ⚠️ дата звернення | 4.1 |
| ONNXRuntime | ONNX Runtime. URL: https://onnxruntime.ai | ⚠️ | 4.3 |
| MLNET | Ahmed Z. et al. Machine Learning at Microsoft with ML.NET // KDD 2019. | 🟢 | 4.3 |
| WCAG22 | W3C. Web Content Accessibility Guidelines (WCAG) 2.2. 2023. | 🟢 | 4.4 |
| Nielsen1994 | Nielsen J. 10 Usability Heuristics for User Interface Design. NN/g, 1994 (оновл. 2024). URL. | 🟢 | 4.4 |
| Bruls2000 | Bruls M., Huizing K., van Wijk J. J. Squarified Treemaps // Data Visualization 2000. P. 33–42. | 🟢 | 4.4 (treemap) |
| DSTU8302 | ДСТУ 8302:2015. Бібліографічне посилання. | 🔁 | оформлення |

## F. Українські медіа й агрегатори (електронні ресурси, табл. 1.2)

| Ключ | Що | Статус |
|---|---|---|
| GoogleNews | Google News — «Повне висвітлення» (довідка Google) | ⚠️ відкрити, дата звернення |
| GroundNews | Ground News — про сервіс | ⚠️ |
| UkrNet | ukr.net — розділ новин | ⚠️ |
| Internews2024 | USAID-Internews. Ставлення населення до ЗМІ та споживання різних типів медіа, 2024 | ⚠️ лише якщо потрібне число в 1.1 |
| Khronika2025 | Попередня курсова «Хроніка» (2025) — як власна робота автора | ⚠️ оформити як неопубліковану роботу або не включати |

**Цільова кількість:** 20–30 джерел у записці; ≥ 50 % — 2019–2026 рр. (зараз класика переважає — додати 3–5 робіт
2023–2026 з кластеризації новин / доменної адаптації ембедінгів після пошуку на ACL Anthology).
