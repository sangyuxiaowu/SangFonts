# 布局表与附加表的保留策略

> **API 上的支持范围以 `README.md` 的「支持范围」为准**，本文记的是「为什么要这样卡」——改这些判断前先看这里的理由，数字与验证过程在 `acceptance-log.md`。

## 三档表策略

`FontEditor.From`（默认）、`FromWithTablePolicy` 三档行为差异只在「允许哪些附加表进来」和「带指令的 TrueType 要不要接受」，核心表范围三档相同。

| 表 | `Reject` | `Preserve` | `Drop` | 处理方式 |
| --- | --- | --- | --- | --- |
| `head` `hhea` `hmtx` `maxp` `cmap` `name` `post` `OS/2` | 允许 | 允许 | 允许 | 重建 |
| `glyf` `loca` / `CFF ` | 允许 | 允许 | 允许 | 重建（未修改字形尽量保持原状） |
| `gasp` | 允许 | 允许 | 允许 | 原样保留 |
| `GDEF` `GPOS` `GSUB` | 允许（受限子集） | 同左 | 同左 | 校验后原样保留 |
| `LTSH` | 允许（受限） | 同左 | 同左 | 按当前字形数重建，阈值全 1 |
| `kern` | 拒绝 | 允许 | 允许 | 原样保留（仅 OpenType version 0 / format 0） |
| `DSIG` | 接受 | 接受 | 接受 | **不写回** |
| `VDMX` `hdmx` `EBDT` `EBLC` `meta` `cvt ` `fpgm` `prep` | 拒绝 | 拒绝 | 丢弃 | 计入 `DroppedTables` |
| 其余所有表 | 拒绝 | 拒绝 | 拒绝 | 报 `NotSupportedException`，不做静默透传 |

### 为什么默认拒绝，而不是「不认识就丢掉」

静默丢一张排版相关的表，产物会「打开成功、排出来是错的」——最难查的一类问题。拒绝至少把决定权交给调用方，并逼着每次放行都写清代价。`DSIG` 是唯一例外：任何改动都会让签名失效，留一个失效签名只会误导校验，所以接受但不写回。

### 为什么 `LTSH` 能重建而 `VDMX` 只能丢

- `LTSH` 是按 GID 索引的逐字形线性阈值，内容等价于「这个字形在该字号以下不做线性缩放」，重建为全 1 是有据的保守值；
- `VDMX` 存的是预先算好的各字号高度表，和字形数、顺序、度量强绑定，重算等于重新做网格拟合，不是「重建表」而是「重新设计」，所以只允许丢。

### `DropLayout` / `DropLegacy` 评估（2026-12-09）

目前**不新增**这两种公开策略，既有 `Reject` / `Preserve` / `Drop` 行为保持不变。固定 CI 语料只有三个作者测试字体，不含可代表真实布局表组合的样本；本机 Windows 字体只作诊断，不足以证明广泛丢表后的排版正确。

- 不采用 `DropLayout`：若将来新增，`GDEF`、`GPOS`、`GSUB`、`kern` 必须作为一个原子组丢弃并逐项列入 `DroppedTables`，不能只删触发失败的那张表。`GPOS` 依赖 `GDEF` 的类别/标记集合，GSUB/GPOS 负责替换、标记附着和定位；丢弃会改变连字、重音、字距、标记过滤与连写定位。单字体首个失败表并不能反映这些组合损失。
- 暂不采用统一 `DropLegacy`：`MERG`、`PCLT`、`JSTF`、`TSIV`、`VORG`、`vhea`、`vmtx` 语义不同；其中丢弃 `vhea`/`vmtx`/`VORG` 会破坏垂直排版度量，丢 `JSTF` 会失去 justification 数据，`TSIV` 语义未在当前项目中得到独立验证。后续若有需求，应拆成可理解的明确选项并说明每张表的损失，而不是一次性静默放行。
- 本机扫描中 `MERG`、`vhea`、`GPOS` 类型/extension、symbol cmap、损坏 `kern` 等均是首个拒绝原因；数量是首因分组，字体可能还含其他阻挡项，不可相加为各表的总影响或推断启用某策略后的成功率。完整首因与通过率见 `acceptance-log.md`。

## 特定表的编辑决策

| 表 / 能力 | 决策 | 兼容性与语义影响 |
| --- | --- | --- |
| `vhea` / `vmtx` / `VORG` | 拒绝，不自动丢弃 | 库的度量 API 只提供水平度量；删除垂直 advance、bearing 或 CFF vertical origin 会改变纵排。真实 `Deng.ttf` 含 `vhea`/`vmtx`，`Noto Sans SC (TrueType).otf` 同时含三表。 |
| Windows symbol `cmap` | 只读解析；编辑拒绝 | 符号码不等价于 Unicode，不能安全合并进当前 Unicode 编辑映射。`BSSYM7.TTF` 是真实样本；读取 API 可报告 symbol mappings，但 `FontEditor` 不接受它。 |
| `COLR` / `CPAL` | 拒绝，不丢弃 | 当前轮廓模型没有颜色层或 paint graph；仅保存 outline 会令彩色字形退化或消失。`seguiemj.ttf` 同时含 `COLR` 与 `CPAL`。 |
| `BASE` | 拒绝，不丢弃 | baseline table 参与脚本/字体的对齐定位，当前没有重建或编辑模型；丢弃可能改变混排基线。`NotoSansSC-VF.ttf` 含 `BASE`，同时是可变字体，本库另行拒绝其变体表。 |
| `kern` | 仅 `Preserve` / `Drop` 显式允许 TTF OpenType version 0 / format 0；子表长度必须覆盖 pair 数声明，非法 GID、无序/重复 pair、格式不支持及 CFF 均拒绝 | 不修复声明长度与 pair 数不一致的表；本机诊断发现 8 个此类字体，另有 5 个 pair 无序或重复，保持显式拒绝。有效表字节原样透传，可追加但不能删除字形；默认 `Reject` 的行为不改。2026-12-08 的独立验收对 85 个带 `kern` 的产物确认逐字节保留。 |

以上拒绝项不属于 `Drop` 的现有丢弃清单；要放行必须新增明确的调用方选择、在 `DroppedTables` 中报告，并验证相应的水平/垂直排版损失，不能扩大现有 `Drop` 的含义。

## `GDEF`

支持 1.0 / 1.2：

- `GlyphClassDef`（字形类别）与 `MarkAttachClassDef`（标记附着类别）原样保留；校验格式、范围、排序、类别值；
- `AttachList`（附着点列表）校验 coverage 与数组数量、严格递增的点索引，并按 TrueType 展开轮廓验证索引；
- `MarkGlyphSets`（1.2）格式 1，32 位 coverage 偏移；
- `LigCaretList` 的 `CaretValue` **format 1（坐标）** 和 **format 3（Device 像素调整）**，含三种像素调整编码；
- 追加字形属于默认 class 0；**禁止删除字形**。

拒绝：

- `CaretValue` format 2（点索引插入位置）；
- 任何 `VariationIndex`；
- 非 1.0/1.2 版本。

**保护规则**：被非空 `AttachList` 或 `LigCaretList` 引用的字形禁止修改轮廓或度量（度量不变时允许重复设置同一值），其他字形照常编辑。`AttachList` 点索引要求 TrueType 轮廓；这类字体不能生成 CFF 输出。

## `GPOS`

允许的 lookup 类型：**1（SinglePos）、2（PairPos）、4（MarkToBase）、5（MarkToLigature）、6（MarkToMark）、7（上下文）、8（链式上下文）、9（extension）**，且 9 只能转到这些定位类型。子表格式：

- SinglePos format 1/2、PairPos format 1/2；
- 上下文 7/8 的 format 1（字形序列）、2（类别）、3（coverage）；
- MarkToBase / MarkToLigature / MarkToMark subtable format 1，锚点 format 1（坐标）、2（轮廓点索引）、3（坐标 + `Device`）；
- `Device` 数值及锚点调整 format 1–3，含可为空的偏移、字对集合相对偏移、类别矩阵；
- lookup 标志里的 `USE_MARK_FILTERING_SET` 需要 `GDEF` 1.2 的标记字形集合，缺集合或索引越界即拒绝。

上下文 7/8 仍只允许调用 SinglePos / PairPos（类型 1/2），不允许嵌套调用 mark lookup。任何非空 mark 锚点引用的字形都禁止修改轮廓或度量；未被锚点引用的字形仍可编辑。format 2 的点索引会对照 TrueType 轮廓点数验证；该格式要求 TrueType 输入，且不能生成 CFF 输出。extension、coverage/array 数量、mark class、设备表边界和总验证工作量均会检查。

拒绝：**3（cursive）** 与锚点里的 variation 值。静态 OFL Noto Sans Devanagari 样本和合成边界用例已验证 mark lookup 保留；固定文本 `अ़` 用 HarfBuzz 对拍源字体和重建 TTF 的 glyph ID、advance、offset。对照 `blwm` 关闭时 mark offset 从 `(-199, 94)` 变为 `(0, 0)`，确认样本实际触发了 mark 定位；样本来源、变体实例化与剥除 hinting 的处理见测试夹具 [NOTICE.txt](../tests/Sang.Fonts.Tests/Fixtures/gpos/NOTICE.txt)。

## `GSUB`

只保留静态 1.0 里「已知 lookup 类型和格式」，校验 lookup/子表类型、格式与读取边界；script/feature 等内部数据不做完整校验（限制验证工作量）。允许长度恰为 10 字节、三个列表偏移全零的空表（真实字体里有）。**禁止删除字形**，追加字形可参与既有上下文替换。

已知边界：只检查结构和读取边界，不证明行为正确；要证明排版没变，只能靠 HarfBuzz 对拍（做法见 `acceptance-log.md`）。

## 为什么「GID 和字形顺序都没变」也会错位

这是所有布局表透传的核心约束，不要只看 GID：

- `GDEF.AttachList` 引用轮廓**点索引**，替换轮廓后点序变了，附着点就会指到别处，所以被引用字形禁止编辑；
- `GDEF.LigCaretList` 与 `GPOS` anchor format 1/3 用**字体单位坐标**，轮廓或 `lsb` 一变，位置就可能不对；`GPOS` format 2 则直接引用轮廓点索引；
- `LTSH` 按 GID 逐字形存阈值，字形数或顺序变化即失效；
- `VDMX` 存预计算高度，度量一变即失效；
- `cvt `、`fpgm`、`prep` **不能**按「字形没有指令就没影响」处理：`prep` 能通过 `SCANCTRL` / `SCANTYPE` 改变 dropout，进而改变小字号渲染。

所以本库的策略是「要么原样保留 + 限制会破坏它的编辑动作，要么显式拒绝」，没有中间态。

## 丢弃提示的代价

`Drop` 档会接受带字形指令的 TrueType 字体，但输出不写任何指令：

- `hmtx` 的 advance 值本身不变，**但小字号的推进来自 grid-fitting**。实测 8px 下抽样 60 个产物，46 个字体与源字体差 ±1px，因此**断行结果可能变化**，不能当纯观感差异；
- 输出清掉 `head.flags` bit 4，不再写 `LTSH`，`HintingRemoved` 置 `true`；
- CFF 的 hint 算子仍然拒绝，不做等价丢弃。

## 已评估、明确不做

- **CFF2 / 可变字体**：需要先定语义——是「保留各轴并支持编辑」，还是「由调用方先实例化成静态字体」。当前工作室 5 个 OTF 全是 CFF1、无 `fvar`/`gvar`/`HVAR`/`VVAR`/`MVAR`/`avar`/`STAT`/`GDEF`/`GPOS`/`GSUB`，没有真实需求驱动；不静默丢变体。
- **布局表重建、TTC 写出、渲染与排版**：不在库的职责内。
- **通用子集化**：不引入子集引擎。`RemoveGlyph` 仅在没有保留 `GDEF` / `GPOS` / `GSUB` / `kern` 的字体上可用；存在这些表时显式拒绝，避免 GID 引用失效。工作室唯一的子集用法是 `app/routers/studio.py` 的删字形接口（按 Unicode 保留集重建 base font），仍需确认其输入字体是否落在本库支持边界内。

要重新开启其中任何一项，验收输入必须是**可分发的代表性字体 + 明确的操作语义**（保留哪些 lookup、是否允许删字形、锚点怎么处理），并用独立排版器验证，不是「跑通就行」。
