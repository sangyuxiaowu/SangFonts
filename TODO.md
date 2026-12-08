# Sang.Fonts 开发清单

**目标**：用 .NET 取代 Python 版工作室的字体栈（net10.0、net11.0）。本库负责字体文件层：读写 TTF/OTF/WOFF2、解析 `glyf` 与 CFF1 轮廓、编辑字形后重建字体。Python 侧 `lib/` 里的 fontTools 路径是要被换掉的对象，不是长期依赖；工作室其余能力（切分、OCR、描摹、存储、HTTP API）归谁做见下方计划。

**当前状态（2026-12-08 21:30 实测）**：`src/` 41 个 .cs / 8,864 行，`tests/` 17 个文件 / 5,827 行；双框架各 326 项测试通过；`dotnet pack` 可出 274 KB 包（自用验证，不发 NuGet）；工作室（Python）仍全走 fontTools 4.69.1，本库零引用；`Drop` 档真实字体可导入 **226/351**（数字停在 12-08 17:18，之后 8 个 `GPOS`/`GDEF` 提交未复测）。

**文档分工**：

| 文件 | 记什么 |
| --- | --- |
| `README.md` | API 契约（支持范围、已知取舍）。改行为先改这里 |
| `docs/acceptance-log.md` | 验收与实测数字，只追加不改写 |
| `docs/layout-tables.md` | 表保留策略、保护规则、为什么这样卡 |
| 本文件 | 状态、清单勾选、计划 |

## 下一步计划

| 优先级 | 事项 | 验收 |
| --- | --- | --- |
| P1 | 逐模块对照 Python `lib/` 的 35 个 .py：已覆盖 / 待补 / 不迁 | 对照表落 docs，每个缺口有明确归属 |
| P1 | `GPOS` 标记附着 lookup 4/5/6，锚点 format 1→2→3 | HarfBuzz 对拍 mark offset + 覆盖率复测 |
| P1 | `GDEF.AttachList` 点索引附着 | 同上 |
| P1 | 覆盖率复测流水线（现在靠手记，数字必过期） | 一条命令出 CSV，粘进 acceptance-log |
| P1 | `vhea`/symbol cmap/`COLR`/`BASE`/`kern` 乱序 逐个定性 | 每张表一行结论进 README |
| P2 | 替代边界：OpenCV 切分、potrace 描摹、`skia-pathops` 布尔、OCR 留 Python 还是 .NET 重做 | 每项结论与理由写进 docs |
| P2 | 提示丢弃的断行影响量化（8px ±1px 只有抽样） | 可复现命令 + 对照表 |
| P2 | `FontEditorTests.cs` 2,925 行拆分（低优先） | 下次动它时顺手拆 |

## 已完成

### 0. 容器基础

- [x] 读 SFNT 字体表，识别 TTF/`glyf`、OTF/CFF。
- [x] 写表，重算目录与校验和。
- [x] 格式校验、异常输入处理、数据所有权。
- [x] 真实 TTF/OTF 与独立工具验证读写结果。
- [x] 表访问零拷贝（`ReadOnlyMemory` 视图）、checksum 大端直读、`Read(Stream)` 单次读取。

### 1. 字体信息读取

- [x] `head`/`hhea`/`maxp`/`hmtx`：单位、字形数、行高、字宽。
- [x] `cmap` 格式 4/12/13，含非 BMP；不支持格式显式报错。
- [x] `name` 的 Unicode/Windows 记录（含中文）、`OS/2`、`post` 公共度量。
- [x] `post` format 1/2/2.5/3 字形名；CFF1 自定义/预定义 charset（CID-keyed 不提供名称）。
- [x] 字体信息与字形列表公开 API（GID、Unicode 映射、水平度量）。
- [x] cmap 惰性化：保留段数组 + 二分，不展开字典。
- [x] TTC（`ttcf`）读取，单字体 API 引导使用 `ReadCollection`。
- [x] Mac 中文简体（平台 1、编码 25）按 Apple `CHINSIMP` 解码，非 cp10008；`RenameFamily` 只动平台 1 编码 0，其他 Mac 编码按原字节保留。

### 2. 字形轮廓读取

- [x] 轮廓/点/直线/二次/三次曲线模型。
- [x] `glyf`/`loca` 简单字形。
- [x] 复合字形（组件变换、隐含点、点附着）。
- [x] CFF1 Type 2 CharString 索引与解析（flex、局部/全局 subr、hintmask）；schema 递归深度与子程序索引均校验。
- [x] 空字形、闭合规则、精确曲线包围盒、通用仿射变换。
- [x] `GlyphOutline.DeclaredWidth` 与 `hmtx` 交叉校验，CFF writer `nominalWidthX` 同步。
- [x] 单字形工作量上限：TTF 1,000,000 节点 / 4,000,000 展开点；CFF 1,000,000 数字或操作符。

### 3. 对照基线

- [x] fontTools 逐字对照 238 个字形（名称/码位/advance/bbox/轮廓点，容差 1e-3；只做语义比对，不做 byte-diff）。
- [x] 120 个系统 TTF 回归：Strict 115/120，233,755 字形语义无差异。

### 4. 编辑与生成

- [x] 增/改/删字形与 Unicode 映射；删字后 `cmap`/`hmtx`/charset/`post` 同步重编号。
- [x] 改字宽、字体名与必要元数据。
- [x] 从零建字体、基于现有字体重生成。
- [x] 写 OTF/CFF1：`charset` + `Private`（宽度语义一致）+ `CharStrings` + TopDICT 必填项。
- [x] 写 TTF/`glyf`/`loca`：`otRound`、int16 钳制、越界明确失败。
- [x] 写 `head`/`hhea`/`maxp`/`OS/2`（bbox 并集、`numberOfHMetrics` 压缩、Unicode Range）。
- [x] 三次转二次，误差 ≤0.6 font unit。
- [x] 不支持的字体特性显式报错，不静默丢数据。
- [x] 复合 TrueType 结构保留：未修改字形保组件引用、变换、点附着、bbox、`ROUND_XY_TO_GRID`/`USE_MY_METRICS` 标志，删字后重编号；组件被改/删时受影响字形按导入轮廓展开，CFF 始终展开。
- [x] 新增字形自动名避让 `post` 与 CFF 字符串；TTF→CFF 按 `post` 建 charset，字形 0 非 `.notdef` 时拒绝。
- [x] 编辑 `post` format 1/2/2.5（写出为 format 2）。
- [x] 编辑 `name` format 1：保留语言标签顺序、未引用标签、不可解码记录的原始字节。
- [x] 渲染位置对齐：TrueType 保留输入 `lsb`（`pp1 = xMin - lsb`，`lsb ≠ xMin` 时清 `head.flags` bit 1）；CFF 来源按导入 `lsb` 的修改量平移。
- [x] 未编辑字形重建不膨胀：省略中点 on-curve 点、`REPEAT_FLAG` 压缩。

### 5. WOFF2 / WOFF

- [x] WOFF2 解码：header + 表目录 + `transformLength`；null transform 与 TrueType `glyf`/`loca` transform，CFF 走 null。
- [x] WOFF2 编码：Brotli + TrueType transform，去失效 `DSIG`，置 `head.flags`。
- [x] 纯托管，不链 `libwoff2`。
- [x] WOFF1 读：zlib 逐表解压，压缩/原样存储均支持，复用 SFNT 校验。
- [x] 体积回归 37,100 → 19,003 字节（fontTools 基线 19,008）。
- [x] 不做：TTC 内嵌 WOFF2、`hmtx` transform，遇到显式报错。

### 6. 布局表保留（当前阶段）

- [x] 表策略 `Reject`/`Preserve`/`Drop`；`DroppedTables` 上报实际丢弃项，含失效 `DSIG`。
- [x] `kern` version 0 / format 0 透传；带 `kern` 禁止生成 CFF；`Preserve` 档才放行。
- [x] 静态 `GDEF` 1.0/1.2：字形类别、标记附着类别、`MarkGlyphSets`、`LigCaretList` 的 `CaretValue` format 1（坐标）与 format 3（Device）。
- [x] 静态 `GPOS` 1.0：SinglePos/PairPos（含 extension）、上下文 7/8 的 format 1/2/3、类型 9 extension、Device 数值、标记过滤集合。
- [x] 静态 `GSUB` 1.0 已知 lookup 类型与格式透传；长度 10 字节、三偏移全零的空表兼容。
- [x] `LTSH` 受限重建（阈值全 1，要求 version 0、长度与字形数匹配）。
- [x] 追加允许、删除禁止（追加字形属 class 0，可能参与既有规则）。
- [x] 被非空 `LigCaretList` 引用的字形禁止改轮廓/度量，其他字形可编辑。

### 7. 安全与资源上限

- [x] 同 face 重叠表在复制前拒绝；TTC 单份输入快照；分块累加校验和；流入口可选 `maxInputBytes`（默认不限）。
- [x] `name` 引用字符串字节合计默认 16 MiB 上限，可单独调整。
- [x] `FontEditor.From` 可选整字体轮廓工作预算；`BuildTrueTypeWithWorkLimit` / `BuildOpenTypeCffWithWorkLimit` 按字形、轮廓、线段、转换曲线计工作。
- [x] 点/轮廓数上限（65,535 点、32,767 轮廓）；编码副本削减；CFF 快照复用与 SID 解码缓存（分配数字见 acceptance-log）。
- [x] 固定种子 fuzz：5,000 随机容器（0–256 B）、5,000 变异 cmap、9 类 TrueType 各 500、1,000 变异 CFF。
- [x] CI 整个测试与打包任务限时 15 分钟。以上均不是进程总内存或执行时间上限。

### 8. 项目验收

- [x] 现有 OTF 编辑后重生成 OTF/TTF/WOFF2，fontTools `checkChecksums=2` 复读。
- [x] 中文、标点、空格、复合字形、异常字体覆盖。
- [x] `SfntValidationLevel`：默认 `Compatible`（351/352），`Strict` 额外校验目录搜索字段（347/352）。
- [x] 公开 API 文档、示例、支持范围、已知取舍。
- [x] 打包可用（README、logo、LICENSE 入包，仅自用验证）。

### 9. 评估结论

- [x] CFF2 / 可变字体：暂不做。工作室 5 个 OTF 全为 CFF1，无 `fvar`/`gvar`/`HVAR`/`VVAR`/`MVAR`/`avar`/`STAT`/布局表；要开须先定「保留各轴并支持编辑」还是「调用方先实例化」，并用可分发字体验收。
- [x] 更复杂的 GPOS/GSUB：现为受限透传，不等于布局表重建，也不代表任意字体可编辑。

## 明确不做

CFF2/可变字体（无需求驱动）、布局表重建、通用子集化（按 Unicode 删字形由 `FontEditor.RemoveGlyph` 覆盖，`studio.py` 当前的 subset 用法即此，不需要引入子集引擎）、TTC 写出、渲染与排版。要重开任何一项，验收输入必须是「可分发代表性字体 + 明确操作语义 + 独立排版器验证」。
