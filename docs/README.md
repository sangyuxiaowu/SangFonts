# Sang.Fonts 维护文档

仓库内的开发文档，**不随 NuGet 包发布**。面向要改这个库的人，不是 API 使用者。本库的定位是取代 Python 版工作室的字体栈，不是对外发布的独立产品。

| 文件 | 记什么 |
| --- | --- |
| `../README.md` | **API 契约唯一准绳**：支持范围、已知取舍、用法。改行为先改这里 |
| `acceptance-log.md` | 跑过什么、数字是多少、拿哪个独立工具验的。只增不改，新记录往日期后面加 |
| `layout-tables.md` | 布局表与附加表的保留策略、被引用字形的保护规则、为什么默认拒绝而不是静默丢 |

分工规矩：同一件事不要在两处写两套说法。契约写 README，数字与过程写 acceptance-log，理由写 layout-tables；状态、清单与计划在 `../TODO.md`，不另开计划文档。

固定语料覆盖率：安装 `tests/coverage-requirements.txt` 后运行 `python tests/coverage.py`。脚本校验 .NET SDK、Python/fontTools 版本和语料 SHA-256，执行 `Drop` 导入、TTF 写出、Sang.Fonts 回读、fontTools checksum/save/reload 及 cmap、度量、轮廓边界和布局表比对，输出 `coverage-results.csv`；未达到 `tests/coverage-corpus.json` 基线会失败。本机系统字体完整编辑诊断可运行 `python tests/coverage.py --system-fonts <目录> --csv <path>`，不会作为 CI 输入或覆盖率基线；只比较读取语义时仍可用 `tests/compare-fonttools.py --system-ttf <目录>`。
