# 验收与实测记录

> 本文只记「跑过什么、数字是多少、用哪个独立工具验的」。**API 支持范围以 `README.md` 为准**，保留策略的理由见 `layout-tables.md`，待办与计划见 `../TODO.md`。
>
> 新记录追加在对应日期分组末尾，不要改写旧数字——历史数字记的是当时实现的状态，改了就是假证据。实现变了要写新条目，并注明与旧条目的差异原因。

## 基线（2026-12-07 之前）

- **fontTools 语义对照**：夹具 238 个字形全通过。比对项为 glyph 名、码位、advance、bbox、轮廓点，容差 1e-3；只做语义比对，不做 byte-diff（CFF 编码自由度高，byte-diff 必然失败）。
- **120 个系统 TTF 回归**：当时 Strict 模式 115/120 通过（95.8%），共比较 233,755 个字形，已支持字体的语义数据无差异。未通过的 4 个 Corbel 是目录搜索字段不规范，BSSYM7 只有符号 cmap；现已分别支持 Compatible 校验和符号 cmap 读取。未复制系统字体入库。
- **容器读取成功率**：本机 352 个 TTF，默认 `Compatible` 下容器读取与 `FontInfo.Read` 均为 351/352，唯一失败的 `mstmc.ttf` 签名不是有效 SFNT；显式 `Strict` 均为 347/352（另外拒绝 4 个目录搜索字段不规范的 Corbel）。
- **符号字体**：10 个符号字体的 1,436 条非零映射与 fontTools 的 `(3, 0)` 表逐条一致。符号码不代表 Unicode 语义。
- **WOFF2 体积**：`base.ttf` 37,100 字节 → WOFF2 19,003 字节；fontTools 同输入为 19,008 字节。

## 2026-12-07 独立复核

`dotnet test` 121 项全通过。用 `SangHand-Mono.otf` 编辑后生成 OTF/TTF/WOFF2，再由 fontTools 4.69.1 以 `checkChecksums=2` 打开：11 个产物 0 警告，84 项断言全过（字形名、cmap、advance、bbox、WOFF2 语义往返）。

复核中发现并修复两处：

1. `RenameFamily` 未同步 Macintosh（平台 1）记录与 nameID 3；
2. TTF 重建时显式写出全部 on-curve 点，导致未编辑往返点数 +39%、体积 37,100 → 51,788 字节。修复后点数 11,295、roundtrip 36,984 字节、坐标偏差 0.000。

随后按评审意见收口 Mac 名称处理：限定为编码 0 并补全 Mac Roman 码表，其他 Macintosh 编码按原字节保留。新增 5 个回归测试，共 126 项。遗留的复合字形展平见下方 2026-12-08 条目。

## 2026-12-07 名称与表级容错

Mac 中文简体名称（平台 1、编码 25）按 Apple `CHINSIMP.TXT` 映射解码，而不是 Windows 代码页 10008——实测 cp10008 与 Apple 在 6 个码位不同（`A1AB`→`U+301C` 而非 `U+FF5E`、`A1AD`→`U+22EF`、`A1E9`/`A1EA`/`A3A4`/`A3FE`）。

实现为「1,023 字节定义位图（8,178 格，Apple 定义 7,480 条）+ GBK 基础 + 18 条覆盖表」：

- 未定义码位一律 `InvalidText`，不再因为 GBK 能解就当文本（`AAA1` 曾得到 `U+E000`，现在整格 698 个未定义码位 0 误接受）；
- 10 个标点附带 `U+F87E` 竖排变体、`0x80` 附带 `U+F87F`；
- 制表符与换行、回车原样保留（`方正粗黑宋简体.ttf` 的 nameID 3 恢复，`Issues` 归零），其余不可见控制字符仍按无效文本跳过。

对 `CHINSIMP.TXT` 全表 7,611 条逐码点对拍：7,582 条完全一致（含双码点序列）、0 处不一致、29 条 C1 控制码（`0x83`–`0x9F`）按名称层策略丢弃。多行名称（CR/LF）保留，但仅限描述型 name ID（0/7–14/19）；标识型（1–6/16–18/20–22）任何控制字符仍拒（PostScript 名称必须单行）。本机 352 个 TTF 中描述型多行记录 201 条、nameID 6 含 0x21–0x7E 之外字符 13 条（多为中文或空格），只做控制字符限制、不做 ASCII 收紧以免误拒真实字体。上一轮「全表一致」只比了首字符，本轮改为逐码点比较。

`DSIG` 接受但不写回、`gasp` 原样保留（新增回归测试）。`Sang.Fonts.Baseline` 纳入 `SangFonts.slnx`——此前不在解决方案，正是它导致旧 DLL 跑出假结果。测试 183 项 × net10/net11 全通过，全量读取仍为 351/352。

## 2026-12-07 编辑覆盖实测（历史）

352 个系统 TTF 中 `FontEditor.From` 只有 2 个可用。按当时首个阻挡表分组：

| 首个阻挡表 | 字体数 |
| --- | --- |
| `LTSH` | 140 |
| `GDEF` | 119 |
| `cvt ` | 51 |
| `GSUB` | 16 |
| `EBDT` | 9 |
| `VDMX` | 5 |
| `GPOS` | 4 |
| `BASE` | 2 |
| `prep` | 1 |
| `meta` | 1 |
| `COLR` | 1 |

多个阻挡表可同时存在，分组数字不代表各表的总影响数。此表的「`GDEF` 119」是后面补 GDEF 的直接动因。

## 2026-12-08 A 档：表策略、`kern` 透传、提示丢弃

改动：`From` 保持拒绝行为；新增 `FromWithTablePolicy` 和带资源限制的 `From` 重载，支持 `Reject` / `Preserve` / `Drop`。

**覆盖率**（本机 352 个 TTF）：

| 模式 | 可导入并写出 |
| --- | --- |
| 默认 `Reject` | 2/352 |
| `Drop` | **182/352**（其中 178 个靠丢弃字形提示换来，另 1 个输入签名无效） |

此前约 197 的预测只查了表清单，未查字形指令、symbol cmap 或 `kern` 格式，不能视为覆盖率。放开提示后剩余 `Drop` 失败按首项归类：`GDEF` 126、`vhea` 17、symbol cmap 10、无序或重复 `kern` 对 5、`TSIV` 4、`GPOS` 4、`BASE` 2、`COLR` 1。

182 个产物全部经 fontTools `checkChecksums=2` 全表读取：0 警告、0 个仍带指令、0 个保留 `LTSH`、`head.flags` bit 4 全部清零、字形数与 cmap 条目数逐个与源字体一致；其中 85 个源字体带 `kern`，产物字节级原样保留。

放开提示同时暴露并修复两处旧缺陷：

1. 单点退化轮廓（无线段）过去在写出阶段抛 `A generated TrueType contour must contain at least one segment`，13 个字体因此建不出产物。现在读取保持原样（公开轮廓不变，左边距不被清成 0），改由 TrueType 写出时写成孤立 on-curve 点。
2. 复合字形的提示检测只看最后一个组件的 `WE_HAVE_INSTRUCTIONS` 标志，且把长度 0 的指令块当成有提示。现在按任一组件标志取并集，并要求指令长度大于 0。

**左边距修正**：过去一律把 `hmtx` `lsb` 改写成 `glyf` 头部 `xMin`，但静态 TrueType 允许两者不同（差值即首个 phantom 点 `pp1 = xMin - lsb`，只有 `head.flags` bit 1 置位时才要求相等），改写会让按 pp1 定位的 FreeType 把整字平移 `lsb - xMin`（`CASTELAR` 的 U+0109 在 48px 下墨迹左缘 1px → -5px）。现在 TrueType 输出照输入保留 `lsb`，头部 bbox 按实际几何写；182 个产物与源字体 `lsb` 逐字形相同（此前 21 个字体被改写，最大 256 单位），fontTools `checkChecksums=2` 复读 0 错误、0 警告，48px 下墨迹边界与源一致。

配套两处：

- `head.flags` bit 1（「每个字形的 pp1 为 0」）在编辑后若 `lsb ≠ xMin` 会被清掉。182 个产物中 155 个仍置位、且全部满足 `lsb == xMin`，0 个矛盾。
- CFF 与 TrueType 的渲染位置对齐：非 CFF 来源字形把 charstring 平移 `lsb - xMin`，`xMin` 按 TrueType 转换后的点算（三次曲线先转二次再取含控点下界，不能直接用三次控点，否则控点位置变化会让两边错开）；CFF 来源字形轮廓与 lsb 都未改时保持原坐标（`ReplaceGlyphOutline` 原样传回同一轮廓也算未改），此时 TrueType 输出的 lsb 取转换后头部 `xMin`（pp1 = 0），一旦 `SetGlyphMetrics` 改了 lsb 就按普通字形处理、两边一起按新 lsb 平移；`head` 与 CFF `FontBBox` 用未取整的点范围重算，不再小于实际轮廓；CFF 路径不再调用 `EncodeGlyph`，不继承 TrueType 的 65535 点上限（66,000 点轮廓 10 ms 写出）。

实测数值（CFF 测试字体，B 字形）：

- 无编辑往返：逐字形轮廓与源完全一致（B 的 31..1207 不变）；256px 下源/重建/原样传回三种 CFF 的 B 墨迹均 13..307px，不移动。
- 三次曲线（控点 x=-100、转换后头部 xMin=-22、lsb=0）100px 下 TTF 与 CFF 墨迹左缘均 0px，字面值 1.7 与 1.59 单位。
- 小数轮廓 -0.4..100.4：输出 head/FontBBox 覆盖到 0.6..101.4。
- `xMin=0, lsb=100`：100px 下两者墨迹都起于 10px。控点 `xMin=-100`、墨迹左缘 -25、`lsb=0` 的二次曲线，两者墨迹都起于 7px。

双目标框架各 241 项测试通过。

**后续定位修正（同日）**：上面的「lsb 改 400 → TTF 写 400」属于旧实现的历史记录。现在以导入时 `lsb` 为基准计算修改量；TTF 输出的 `lsb` 为转换后 `xMin` 加该修改量，可能不同于设置值。测试字体 B 的 `lsb` 从 52 改为 400 时，CFF 输出 400、TTF 输出 391，两者在 256px 下的墨迹左缘均为 102px；改回原值后恢复 13px。

## 2026-12-08 布局表透传推进

| 阶段 | `Drop` 可导入 | 其中带 `GPOS` | 验证方式 |
| --- | --- | --- | --- |
| 提示丢弃 + `kern` | 182/352 | — | fontTools `checkChecksums=2` |
| `GPOS` 单字形/字对 | 188 个导入并写出 | 6 | fontTools 验证 GDEF/GPOS 字节、cmap GID、全部水平度量 |
| `GDEF` 字形类别 + `GPOS` 单字/字对 | 189/351 | 7 | HarfBuzz 对 7 个字体各 4,764 条字符串，生成前后 glyph ID / cluster / advance / offset 一致 |
| `GDEF` 连字插入位置 | **226/351** | — | Candara、Comic Sans、PhagsPa 的 GDEF/GPOS 字节、cmap GID 及各 4,764 条 HarfBuzz 字符串全部一致 |

口径说明：182 与 188/189/226 的分母不同（352 含 1 个签名无效，351 为有效字体），且后三行记的是「可导入并写出」，跟「可导入」不是同一统计动作，跨行比较只取趋势，不要当精确增量。

12-08 17:18 之后提交的 `GPOS` 上下文 format 1/2/3、类型 9 extension、Device 数值、标记过滤集合与 `GDEF` 1.2 标记字形集合**没有重测覆盖率**——这些提交只做了合成字体验证，226 这个数字仍停在连字插入位置那次。复测排在 `../TODO.md` 的计划里。

其他验证细节：

- 空 `GSUB`：`NumberOnly.ttf` 可导入生成，fontTools 验证 GSUB/GPOS/GDEF 原字节、cmap GID 和全部水平度量不变。
- `GDEF` Device 连字插入位置：fontTools 独立解码三种合成 Device 记录，覆盖 TTF/CFF 保留与损坏输入；**未验证实际客户端光标绘制**。
- 标记字形集合：fontTools 解码合成的两种 coverage 和超过 16 位的偏移；未做排版客户端验证。
- 标记过滤集合：fontTools 解码合成的 lookup 标志、集合索引、成员和字对调整；未做排版客户端验证。本机 5 个字体同时含 `GDEF` 1.2 与 `GPOS` 标记过滤，但还含尚不支持的定位类型，不能据此声称可导入。
- `GPOS` 上下文（7/8 format 1/2/3、type 9 extension）：各用 HarfBuzz 对七组文本、`kern` 开关下源/TTF/OTF 的定位结果逐项对照；实测追加字形属于 class 0，可参与已有上下文规则并触发定位。

## 2026-12-08 复合 TrueType 字形结构保留

合成回归覆盖嵌套、点附着、2×2 变换、标志、重编号、修改、提示剥离、WOFF2 和生成预算。用 fontTools 对 Candara、Comic Sans、PhagsPa 的 **2,045 个复合字形**逐一核对组件、坐标、点序和度量，并独立重算 `maxp`，0 警告。双框架各 326 项测试通过。

## 资源上限实测

| 场景 | 现在 | 此前 |
| --- | --- | --- |
| 65,535 点字形生成 | < 2.5 MiB | ≈ 2.95 MiB |
| 百万段合成轮廓，TrueType 拒绝 | < 3 MiB | ≈ 24 MiB |
| 百万段合成轮廓，CFF 完整生成 | < 32 MiB | ≈ 52 MiB |
| 单条越界三次曲线，拒绝 | < 2 MiB | ≈ 5.9 MiB |
| CFF 2 MiB 重叠索引解析 | < 表长 + 256 KiB | 表长 × 数倍 |
| CFF 编辑导入（2 MiB 表） | < 表长 + 512 KiB | ≈ 表长 × 3 |
| format 13 全域 Unicode（1,112,064 条）超限拒绝 | < 128 KiB | — |

fuzz 回归：固定种子，5,000 个长度 0–256 字节的随机容器、5,000 个变异 cmap、9 类 TrueType 表各 500 个变异、1,000 个变异 CFF，检查结果或分类异常。CI 整个测试与打包任务限时 15 分钟。这不是对任意输入的证明。

## 2026-12-09 固定语料往返与复合标志回归

修复复合字形保留掩码：允许原实现误判的 `0x0010`，仍允许已支持的 `0x1000`，对 `0x2000` 未知位明确拒绝。双目标框架各 332 项测试通过。

新增 `python tests/coverage.py` 固定流水线，工具版本为 .NET SDK 11.0.100、Python 3.15、fontTools 4.69.1。语料使用仓库作者创作且授权源码测试分发的 `base.ttf`、`base.otf`、`fixture-cff.otf`，以 SHA-256 锁定；不读取本机系统字体。2026-12-09 实测 3/3 字体完成 `Drop` 导入、TTF 写出、Sang.Fonts 回读、fontTools `checkChecksums=2`、save/reload 及 glyph count、cmap→GID、advance、TrueType lsb、轮廓边界（容差 0.6 units）、布局表字节比对，共 238 个字形。CFF 转 TTF 的 lsb 按输出轮廓下界校验，不要求与 CFF 输入数值相同。

基线失败验证：将一个字体的 manifest SHA-256 故意改错后，脚本输出 2/3（66.7%）及具体 `manifest` 失败原因，并以退出码 1 结束。此固定语料规模有限，结果是回归基线，不代表系统字体覆盖率；系统字体只允许作为本机诊断。

可选本机诊断 `python tests/coverage.py --system-fonts C:\Windows\Fonts --csv <path>` 同日扫描 356 个 TTF/OTF 文件，226 个完成同样的写出、回读和 fontTools 比对；其中 1 个输入 SFNT 签名无效，故为 **226/355 个有效候选通过（63.7%）**。失败首因分布如下（不互斥影响，只记录每字体的第一个阻挡原因）：

| 首个失败原因 | 数量 |
| --- | ---: |
| `MERG` | 26 |
| `vhea` | 22 |
| GPOS extension lookup | 21 |
| GPOS lookup 类型或标志 | 11 |
| Windows symbol cmap | 10 |
| `kern` pair 数据截断 | 8 |
| `HVAR` | 6 |
| `kern` pair GID / 顺序非法 | 5 |
| `JSTF` / `PCLT` / `TSIV`（各） | 4 |
| `VORG` | 3 |
| `BASE` | 2 |
| `COLR` / `LTSH` / CFF subroutine / 无效 SFNT 签名（各） | 1 |

该扫描为本机 Windows 字体的临时诊断，不进入仓库语料或 CI；计数不表示丢弃某一表后可通过的字体数。基于这些结果暂不增加 `DropLayout` / `DropLegacy` API，理由与潜在语义损失见 `layout-tables.md`。

`RemoveGlyph` 边界决定：保留现有行为，含并保留 `GDEF`、`GPOS`、`GSUB` 或 `kern` 任一表时拒绝删除；`FontEditorTests` 已分别验证这些布局数据保留时删除会被拒绝。README 与 `layout-tables.md` 明确该限制，不实现隐式 GID 引用重映射。

真实字体表决策（仅记录本机文件名和表存在性，不分发字体）：`Deng.ttf` 含 `vhea`/`vmtx`；`Noto Sans SC (TrueType).otf` 含 `vhea`/`vmtx`/`VORG`；`BSSYM7.TTF` 使用 Windows symbol cmap；`seguiemj.ttf` 含 `COLR`/`CPAL`；`NotoSansSC-VF.ttf` 含 `BASE`/`fvar`/`HVAR`；`arial.ttf` 含 `kern`。决策为垂直表、symbol 编辑、颜色表和 `BASE` 显式拒绝；`kern` 仅保留已验证的 TTF format 0，需调用方选择 `Preserve` 或 `Drop`。85 个带 `kern` 的历史产物在 fontTools 验收中逐字节一致；坏 pair 则拒绝，见上方 2026-12-09 首因表。

## 2026-12-09 GPOS mark attachment

增加静态 GPOS lookup 4/5/6（MarkToBase、MarkToLigature、MarkToMark）及 extension 包装的结构校验，支持 subtable format 1、anchor format 1/2/3 和 Device format 1–3；校验 coverage 与数组数量、mark class、偏移和验证工作量。variation anchor、cursive lookup、上下文调用 mark lookup 及 `GDEF.AttachList` 仍不支持。

Format 2 的点索引以 TrueType 展开后的实际轮廓点数校验；CFF 输入遇到点索引锚点时拒绝。任何被非空 mark anchor 引用的字形都禁止改轮廓或度量；含点索引锚点的字体也禁止生成 CFF，避免锚点指向失效点序。

真实字体夹具为 Google Fonts Noto Sans Devanagari，OFL 1.1；从上游 revision `163f04bddc5a96fc523e4080466cac5c588f6594` 实例化 `wght=400`、`wdth=100`，移除 STAT、hinting 程序表和字形 hint 程序。文本 `अ़` 在 HarfBuzz/uharfbuzz 0.57.0、script `Deva`、language `hi` 下，对比源字体与重建 TTF：

| `blwm` | 源与重建均得到 `(gid, x_advance, x_offset, y_offset)` |
| --- | --- |
| 开启 | `(5, 764, 0, 0)`, `(104, 0, -199, 94)` |
| 关闭 | `(5, 764, 0, 0)`, `(104, 0, 0, 0)` |

两份字体在两种开关状态下的 glyph ID 和全部位置值完全一致；关闭 `blwm` 后 mark offset 归零，确认样本实际触发了 mark 定位。合成回归另覆盖 lookup 4/5/6、extension、三种 anchor、Device 与无效 point index。

改动后 `dotnet test .\SangFonts.slnx -f net10.0` 与 `dotnet test .\SangFonts.slnx -f net11.0` 各 **357/357** 通过；`python .\tests\coverage.py` 固定语料 **3/3**。本机 `C:\Windows\Fonts` 诊断为 **236/356（66.3%）**，相比先前 226/355 的候选集增加 1 个文件，不视为同一样本上的精确增量；不作为 CI 基线。系统字体中仍可见不支持的 GPOS context 调用类型与 extension 首因。fontTools 输出 3 条 `created timestamp seems very low` 警告，但未导致字体验收失败。

## 2026-12-09 GDEF AttachList

实现静态 `GDEF.AttachList` 保留与结构校验：coverage 与 AttachPoint 数量一致，偏移不落入 AttachList 头部，点索引严格递增并按 TrueType 展开后的实际轮廓点数检查。非空点列表引用的字形禁止改轮廓或度量；含点索引时要求 TrueType 输入并拒绝 CFF 输出。GDEF 其余未支持格式仍显式拒绝。

未找到原生含 AttachList 的可分发真实字体，因此不声称 Noto Sans Devanagari 上游字体原生包含该表。回归在 SIL OFL Noto Sans Devanagari 的真实轮廓上注入一个测试 AttachList：GID 5（`uni0905`）有 71 个展开点，索引 0 有效；fontTools 独立解码同样的 AttachList 字节布局并确认 glyph/point index。合成测试覆盖保护规则、错误 coverage/offset/count、无序/越界点索引及 CFF 输入/输出拒绝；未验证实际排版客户端的 AttachList 行为。

完成后 `dotnet test .\SangFonts.slnx -f net10.0` 与 `dotnet test .\SangFonts.slnx -f net11.0` 各 **360/360** 通过；`python .\tests\coverage.py` 固定语料仍为 **3/3**。Windows 字体扫描未重跑：此前 356 个样本中没有 AttachList，故不据此声称系统字体覆盖率变化。

## 2026-12-09 WOFF2 performance profile

对 `C:\Windows\Fonts\SIMLI.TTF` 做本机分段测量（9,221,160 bytes，SHA-256 `E5A3A1E2E2CB6FEE66D1E7F821B5C04F3AD7792F1E5B3CAC545C2E52173E908D`；不复制或分发字体）。环境为 Windows x64、.NET SDK 11.0.100、.NET 10.0.15；先预热一次，再测 5 次完整 `Woff2Codec.Encode`。分段计时只用于本次诊断，临时测量钩子已移除。

| 阶段 | 中位数 | 观测范围 |
| --- | ---: | ---: |
| TrueType `glyf/loca` 变换 | 0.138 s | 0.136–0.189 s |
| 其余验证、SFNT/WOFF2 组装 | 0.115 s | 0.114–0.123 s |
| Brotli Q11/window24 | 8.109 s | 8.066–8.841 s |
| 完整编码 | 8.364 s | 8.318–9.094 s |

Q11 产物为 2,793,118 bytes；Brotli 占完整编码时间约 97%，因此逐表并行不适用。对同一未压缩表流以 window 24 比较 Brotli 质量，每个质量预热后测 3 次；表中体积为压缩流本身（WOFF2 目录和头部另加相同的 92 bytes）：

| Quality | Brotli 中位数 | 压缩流大小 | 相对 Q11 |
| ---: | ---: | ---: | ---: |
| 5 | 0.151 s | 3,104,035 bytes | +11.14% |
| 7 | 0.425 s | 2,979,882 bytes | +6.69% |
| 9 | 1.102 s | 2,923,906 bytes | +4.69% |
| 10 | 4.545 s | 2,838,694 bytes | +1.63% |
| 11 | 8.074 s | 2,793,026 bytes | baseline |

WOFF2 Q7 与 Q10 产物均经 `Woff2Codec.Decode` 成功解码，TrueType 轮廓与 Q11 来源一致；压缩质量不改变字体语义，只改变耗时和体积。Q10 相比 Q11 的压缩耗时约少 44%，压缩流约增 45.7 KB；Q7 约少 95%，约增 186.9 KB。当前没有可接受体积增量或编码时限的产品预算，因此保留 Q11/window24、暂不增加公开参数；若后续明确偏好速度，可据此考虑提供可选质量。单字体、本机结果不外推为其他字体或机器的性能保证。
