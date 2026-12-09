# Sang.Fonts

<img src="logo.png" alt="Sang.Fonts logo" width="128">

**纯托管 .NET 字体库：读写 TTF / OTF（SFNT），读 WOFF、读写 WOFF2，解析 `glyf` 与 CFF1 Type 2 轮廓，编辑字形后重新生成 TrueType 或 OpenType CFF 字体。**

`Sang.Fonts` **零 NuGet 依赖、零原生库**：不链 FreeType、libwoff2 或 fontTools，Windows / Linux / macOS 行为一致。它不负责渲染和排版，只负责把字体文件拆开、改掉、再拼回去。

> Pure-managed .NET font library: read/write TTF/OTF (SFNT), decode WOFF, encode & decode WOFF2, parse `glyf` and CFF1 Type 2 charstrings, edit glyphs and rebuild TrueType/OpenType fonts. No native dependencies.

## 引用

直接安装：

```powershell
dotnet add package Sang.Fonts
```

按项目引用：

```powershell
dotnet add reference src\Sang.Fonts\Sang.Fonts.csproj
```

目标框架为 `net10.0` 和 `net11.0`；版本 0.2.0，API 仍可能调整。

## 按需求查入口

| 我想…… | 用这个 |
| --- | --- |
| 打开字体、列出表、取原始表字节 | `SfntFont.Read` / `TableTags` / `GetTable` / `TryGetTable` |
| 替换表内容并重算目录与校验和 | `SfntFont.WithTable` / `SfntFont.Create` / `Write` |
| 批量替换或删除字体表 | `SfntFontBuilder` |
| 读 UPM、字形数、行高、单字形字宽与左边距 | `FontMetrics.Read` |
| 查字符映射到哪个字形（含非 BMP） | `CharacterMap.Read` |
| 列出字形名、码位、度量 | `FontInfo.Read` |
| 取字形轮廓点（直线 / 二次 / 三次） | `TrueTypeGlyphReader` / `CffGlyphReader` |
| 算轮廓面积、精确包围盒、展平、反转或变换 | `GlyphGeometry` / `GlyphTransforms` |
| 按误差上界把轮廓中的三次曲线转二次曲线 | `CubicCurveConverter.ConvertContour` |
| 打开 TTC 字体集 | `SfntFont.ReadCollection` |
| 新增 / 替换 / 删除字形 | `FontEditor.AddGlyph` / `ReplaceGlyphOutline` / `RemoveGlyph` |
| 改字符映射、字宽、家族名、子族名 | `FontEditor.MapCharacter` / `SetGlyphMetrics` / `RenameFamily` / `RenameSubfamily` |
| 写字体版本、OS/2 编码页范围与选择标志 | `FontEditor.SetFontRevision` / `SetVersionString` / `SetCodePageRanges` / `SetFontSelectionFlags` |
| 从零造一个字体 | `FontEditor.Create` + `BuildTrueType()` / `BuildOpenTypeCff()` |
| 把 CFF 轮廓的 OTF 转成 TTF（三次转二次） | `FontEditor.From(otf).BuildTrueType()` |
| 读 WOFF / WOFF2 | `Woff1Codec.Decode` / `Woff2Codec.Decode` |
| 导出 WOFF2（Web 字体） | `Woff2Codec.Encode` |

## 支持范围

| 项目 | 支持情况 |
| --- | --- |
| 容器 | TTF `0x00010000`、OTF `OTTO`、TTC 1.0/2.0（读）、WOFF（读）、WOFF2（读 + 写） |
| 轮廓 | `glyf` 简单与复合字形（含隐含点、组件变换）；CFF1 Type 2（flex、局部/全局 subr、hintmask）；CFF2 仅识别轮廓表，不解析 |
| 表 | `head` / `hhea` / `maxp` / `hmtx` / `cmap`(4、12、13) / `name` / `post` / `OS/2`；编辑时 `gasp` 和受支持的静态 `GSUB` / `GPOS` / `GDEF` 原样保留，受支持的 `LTSH` 重建，`DSIG` 接受但不写回；显式选择 `Drop` 时可透传受支持的 `kern`、有损丢弃指定可选表并丢弃字形提示指令，其他表拒绝 |
| 编辑输出 | TrueType 或 OpenType CFF1，含基础轮廓、度量、名称、`cmap`、`OS/2` |
| 不做 | 渲染与排版、字体子集化、布局表重建、可变字体、hinting 指令保留、TTC 写出 |

已知取舍：编辑现有字体时，带不支持的布局表、变体、Windows symbol `cmap` 或其他未支持表的字体**会显式拒绝**，避免静默丢数据；编辑 API 仅处理水平度量，因此带 `vhea` / `vmtx` / `VORG` 的字体也拒绝，不会静默丢失纵排数据。`COLR` / `CPAL` 颜色层和 `BASE` 对齐表没有编辑模型，均拒绝。`DSIG` 属于例外——它会被接受但不写回，因为任何改动都会让签名失效，保留一个失效签名只会误导校验；`gasp` 原样保留。静态 `GSUB` 1.0 的已知替换类型和格式可原样保留。静态 `GDEF` 1.0 和 1.2 支持字形类别、标记附着类别、标记字形集合、`AttachList` 点附着及坐标型连字插入位置（包括 Device 像素调整）；非空点列表或插入位置引用的字形禁止修改轮廓或度量（不变的度量可重复设置），其他字形仍可编辑。`AttachList` 点索引按 TrueType 展开轮廓校验，要求 TrueType 输入并禁止输出 CFF；`CaretValue` format 2、variation 值和其他 `GDEF` 版本仍拒绝。静态 `GPOS` 1.0 支持单字形、字对定位、mark-to-base/ligature/mark（lookup 4/5/6），以及字形、类别和 coverage 型上下文定位（类型 7/8 的 format 1、2、3）；extension、数值与锚点 Device（format 1–3）和有效的 `GDEF` 标记过滤集合也可保留。上下文 lookup 仍只允许调用单字形/字对定位（类型 1/2）。非空 mark 锚点引用的字形禁止修改轮廓或度量；锚点 format 2 会按真实 TrueType 轮廓验证点索引，且要求 TrueType 输入并禁止输出 CFF。GPOS variation 值、cursive 定位和其他未支持 lookup 仍拒绝。保留 `GSUB`、`GDEF`、`GPOS` 或 `kern` 的字体可在末尾追加字形，但 `RemoveGlyph` 会拒绝删除，以免 GID 引用失效；追加字形在原有类别定义中属于默认 class 0，可能参与原有上下文替换、上下文定位或字对定位。`GSUB` 只检查版本和 lookup 类型、格式及其读取边界；`GPOS` 检查 lookup、coverage、class 定义和数值记录边界，限制验证工作量，但不完整验证 script/feature 等内部数据。`RenameFamily` 同步 Unicode、Windows 与 Mac Roman（平台 1、编码 0）记录，其他 Macintosh 编码记录按原字节保留。无法解码的名称记录也按原字节保留；若其影响改名，改名操作会显式拒绝。

TrueType 输出现在保留未修改的复合字形结构、组件变换、点附着和 `ROUND_XY_TO_GRID` / `USE_MY_METRICS` 等标志，并在删除其他字形时重编号组件引用；先前版本会一律展开。为保持点附着索引，被保留复合字形引用的未修改简单字形保留原始点序。修改组件的轮廓或度量、或删除组件后，直接和间接受影响的复合字形按导入时展开的轮廓生成，其他复合字形仍保留结构；修改复合字形自身时也会展开。CFF 输出始终使用展开的轮廓。展开后的坐标会按 TrueType 规则取整，不能保留组件专有标志；`Drop` 下提示仍会丢失，因此不能保证所有字号的渲染完全一致。保留结构时遇到组件标志的保留位会显式拒绝 TrueType 输出。导入含复合字形的字体会保留一份完整 `glyf` 快照，直至编辑器释放。

此前 `GPOS` 一律以 `NotSupportedException` 拒绝；现在支持上述子集，已检查部分损坏时可能改抛 `InvalidDataException`。
兼容真实字体中长度恰为 10 字节、三个列表偏移均为零的空 `GSUB` 1.0，原样保留；为保持统一的布局表约束，仍禁止删除字形。

`FontEditorTablePolicy.Reject` 拒绝不支持的附加表，不主动丢弃提示或其他附加表。显式选择 `Preserve` 可以在 TrueType 中原样保留 OpenType version 0、format 0 的 `kern`；其他 `kern` 格式、无序或越界的字形对会拒绝。保留 `kern` 时可追加字形，但不能删除字形或生成 CFF（OpenType 不支持 CFF 字体使用 `kern`）。`Drop` 在支持上述 `kern` 的同时，有损丢弃 `VDMX`、`hdmx`、`EBDT`、`EBLC`、`meta`、`cvt `、`fpgm` 和 `prep`，并接受带字形提示指令的 TrueType 字体——轮廓重建后本来就不写指令，`Drop` 只是把这种丢弃显式化。`DroppedTables` 列出实际丢弃的来源表，包括失效的 `DSIG`，不包括格式转换时重建的轮廓表。丢弃提示后 `HintingRemoved` 为 `true`，输出清掉 `head.flags` 的 bit 4（指令可能改变 advance width），也不再写 `LTSH`。代价是小字号下的网格拟合、stem snapping 与 dropout 控制丢失。`hmtx` 里的推进值本身不变，但小字号的渲染推进来自 grid-fitting，实测 8px 下抽样 60 个产物有 46 个字体与源字体差 ±1px，因此**断行结果可能变化**，不能当作纯观感差异。CFF 的 hint 算子仍拒绝；一次本机 SIMLI CJK 转换写出的 CFF 为 36,556 KB，交付该字体应优先选 TTF，这一单字体结果不代表所有 CJK 字体的体积。不支持的 `GPOS`、`GDEF`、`BASE`、`COLR` 等未支持表仍拒绝。

只有一个点、没有线段的退化轮廓在部分老字体里真实存在：读取时按原样保留轮廓点与包围盒，TrueType 输出写成孤立 on-curve 点，不产生墨迹；`hmtx` 左边距按输入度量保留，不因这种轮廓改写（见下方 `hmtx` 规则），这种轮廓无法用 CFF 表示，转 CFF 时会报错。

编辑 `name` format 1 时保留语言标签及其原始顺序，包括未引用的标签和无法解码记录的标签引用；标签与名称记录重建后仍受 16 位表偏移限制。

`LTSH` 仅支持无字形提示指令的 TrueType 输入，且要求 version 0、字形数匹配、表长度准确并设置 `head.flags` bit 4。默认拒绝 `cvt `、`fpgm`、`prep`；显式选择 `Drop` 可丢弃它们，输出渲染可能变化。`Drop` 下带提示指令或有 `LTSH` 但未声明 bit 4 的字体不再拒绝，而是把 `LTSH` 一并丢弃（计入 `DroppedTables`）。输出 TrueType 时按当前字形数量重建，所有阈值为 1。带 `LTSH` 的来源暂不支持生成 CFF，避免静默丢失该表。

`SfntFont.Read` 和 `ReadCollection` 默认使用 `SfntValidationLevel.Compatible`，容忍 SFNT 目录中不一致的 `searchRange`、`entrySelector` 和 `rangeShift`；表边界、重叠、对齐与校验和仍会严格验证。可显式选择 `Strict` 校验这些搜索字段；WOFF 解码不使用此选项。

流入口默认不限制输入大小；处理不可信流时可使用带 `maxInputBytes` 的重载。该上限仅约束输入字节数，并非总内存或执行时间上限；超限检测可能读取额外一个字节。TTC 读取会复制一份完整输入快照并在各 face 间共享表范围，保留任一 face 可能使整份快照留在内存中。

`CharacterMap.Read` 优先选择 Unicode `cmap`；没有 Unicode 记录时支持 Windows symbol `(3, 0)` format 4，`IsSymbol` 为 `true`。符号码按表中原值读取（常见的 `0xF000 + 字符码`），不将其视为 Unicode 字符，也不自动添加低字节别名。`FontNames` 解码 Unicode、Windows 代码页和 Macintosh 编码的 `name` 记录；Mac 中文简体（平台 1、编码 25）按 Apple 的 `CHINSIMP` 映射解码，而不是直接用 Windows 代码页 10008。解码以 Apple 的定义为准：8,178 格双字节网格逐位校验（Apple 定义 7,480 条，其余 698 条拒绝，不会因为 GBK 能解就当成文本，例如 `AAA1` 会被判为无效文本而不是 `U+E000`）；131 条单字节码按 Apple 映射（其中 `0x83`–`0x9F` 是 C1 控制字符）；与 GBK 不同的 18 个码位用覆盖表修正（`A1AB` 得 `U+301C` 而不是 `U+FF5E`），其中 10 个标点附带 `U+F87E` 竖排变体，`0x80` 附带 `U+F87F`。名称文本中的制表符、换行与回车按原样保留（真实字体用制表符分隔厂商与字体名，版权与许可描述常为多行），其他控制字符仍按无效文本跳过。`FontNames.Issues` 列出因编码不支持或文本损坏而跳过的记录，原始数据仍可从 `name` 表获取；表结构错误仍会报错。

为限制名称记录重复引用造成的解码放大，名称记录和语言标签引用的字节长度合计默认最多 16 MiB；即使多个记录引用同一区域也分别计数。超限抛 `NotSupportedException`，因此极端但合法的字体也可能被拒绝；可通过 `FontNames.Read(font, maxReferencedStringBytes)` 或 `FontInfo.Read(font, maxReferencedNameBytes)` 调整。

`FontInfo.Read(font, maxReferencedNameBytes, maxCharacterMappings)` 可在展开字形列表前限制选中 `cmap` 中非零映射的数量，包括符号码；代理码位和映射到 glyph 0 的项不计入。原有重载不设置此上限。

CFF 字符串索引引用一份私有 CFF 表快照，避免不同索引引用重叠区域时反复复制；编辑器导入时在名称和轮廓读取之间复用该快照。持有解析器可能保留完整 CFF 表，包括未使用的数据。同一自定义 SID 缓存解码结果，轮廓读取直接使用内部 CharString 数据，而公开的 `GetCharString` 仍返回独立副本。这些措施不构成总内存上限。

## 示例

### 读取

```csharp
using Sang.Fonts;

using var input = File.OpenRead("font.otf");
var font = SfntFont.Read(input);

Console.WriteLine($"{font.ContainerKind}: {font.OutlineKind}");
var metrics = FontMetrics.Read(font);
Console.WriteLine($"Units/em: {metrics.UnitsPerEm}; glyphs: {metrics.GlyphCount}");
var map = CharacterMap.Read(font);
if (!map.IsSymbol && map.TryGetGlyphId('A', out var glyphId))
{
    Console.WriteLine($"A: glyph {glyphId}, advance {metrics.GetGlyphMetrics(glyphId).AdvanceWidth}");
}
if (!map.IsSymbol && font.OutlineKind == GlyphOutlineKind.Cff && map.TryGetGlyphId('A', out var id))
{
    var outline = new CffGlyphReader(font).ReadGlyph(id);
    Console.WriteLine($"A bounds: {GlyphGeometry.GetBounds(outline)}");
}
foreach (var tag in font.TableTags)
{
    Console.WriteLine($"{tag}: {font.GetTable(tag).Length} bytes");
}
```

需要严格检查 SFNT 或 TTC 的目录搜索字段时：

```csharp
var faces = SfntFont.ReadCollection(
    File.ReadAllBytes("collection.ttc"), SfntValidationLevel.Strict);
```

需要限制流输入大小时：

```csharp
using var input = File.OpenRead("collection.ttc");
var faces = SfntFont.ReadCollection(input, SfntValidationLevel.Compatible, 64 * 1024 * 1024);
```

### 轮廓几何

```csharp
var contour = new GlyphContour(new FontPoint(0, 0), [
    new CubicSegment(new FontPoint(0, 100), new FontPoint(100, 100), new FontPoint(100, 0))
]);
double area = GlyphGeometry.GetSignedArea(contour);
GlyphBounds bounds = GlyphGeometry.GetBounds(contour);
IReadOnlyList<FontPoint> polygon = GlyphGeometry.Flatten(contour, tolerance: 0.1);
GlyphContour reversed = GlyphGeometry.Reverse(contour);
QuadraticContourConversion converted = CubicCurveConverter.ConvertContour(contour, maximumError: 0.1);
```

坐标和误差使用调用方当前的单位；只有写入字体时才是字体单位。轮廓隐式闭合，
`CloseContour` 可显式补一条闭合直线；单点轮廓仍允许存在。面积为代数面积，
Y 向上时正值表示逆时针，不据此判断孔洞或拓扑。展平结果不重复起点，
误差是曲线到线段的控制凸包距离上界，不保证拓扑不变，点数限制为 100 万。
反转会将隐式闭合线显式化。变换使用 `x'=M11*x+M12*y+TranslateX`、
`y'=M21*x+M22*y+TranslateY`，矩阵系数和结果必须有限。

`ConvertContour` 的 `MaximumErrorBound` 是逐段欧氏距离控制凸包上界，不包含字体
整数坐标量化，也不保证拓扑不变；最多输出 100 万段。已有单段 `Convert` 按每个
坐标分量约束误差。TrueType 写入复用同一细分核心，但单独计算含整数舍入的分量误差，
默认上限为 0.6 字体单位；仅需生成 TTF 时可以直接交给 `FontEditor` 转换。

### 批量修改表

```csharp
using Sang.Fonts;

var original = SfntFont.Read(File.ReadAllBytes("source.ttf"));
var builder = new SfntFontBuilder(original);
builder.SetTable("TEST", new byte[] { 1, 2, 3 });
builder.RemoveTable("DSIG");
var updated = builder.Build();
File.WriteAllBytes("updated.ttf", updated.ToArray());
```

`SetTable` 会复制输入，`Build` 创建独立快照并共享未修改表的只读视图。原始表操作不自动维护其他表之间的语义依赖；修改字形请使用 `FontEditor`。写出要求存在有效长度的 `head` 表，且会重算校验和。

### 编辑并生成

```csharp
using Sang.Fonts;

var source = SfntFont.Read(File.ReadAllBytes("source.otf"));
var editor = FontEditor.From(source);
var glyphId = editor.AddGlyph(
    new GlyphOutline([
        new GlyphContour(new FontPoint(0, 0), [
            new LineSegment(new FontPoint(500, 0)),
            new LineSegment(new FontPoint(250, 700)),
            new LineSegment(new FontPoint(0, 0))
        ])
    ]),
    advanceWidth: 600,
    leftSideBearing: 0);
editor.MapCharacter(0x2605, glyphId);
editor.RenameFamily("Example Font");

var generated = editor.BuildOpenTypeCff();
using var output = File.Create("edited.otf");
generated.Write(output);
```

解析不可信字体时，可为整个编辑器导入设置轮廓工作预算和名称预算：

```csharp
var editor = FontEditor.From(source, maxGlyphWork: 10_000_000,
    maxReferencedNameBytes: 16 * 1024 * 1024, maxCharacterMappings: 100_000);
```

TrueType 工作单位为字形节点访问次数与展开点处理次数之和；CFF 工作单位为 Type 2 数字和操作符执行次数（含子程序）。字符映射上限只约束导入，不限制后续 `MapCharacter` 操作。超限抛 `NotSupportedException`；原有重载保持原有行为。上述预算不限制总内存、流输入大小、其他元数据处理或写出耗时。

生成时可另设轮廓工作预算：

```csharp
var ttf = editor.BuildTrueTypeWithWorkLimit(maxGlyphWork: 10_000_000);
var otf = editor.BuildOpenTypeCffWithWorkLimit(maxGlyphWork: 10_000_000);
```

每次生成分别计数：每个字形（含 `.notdef`）、每条轮廓及每个输入线段各一单位，生成过程中三次曲线转换出的每条二次曲线另计一单位。CFF 来源字形不需要做这项转换；其他字形生成 CFF 时为对齐位置仍需要转换。超限抛 `NotSupportedException`，无预算接口保持原有行为。此预算不限制元数据、输出字节数、总内存或执行时间；处理不可信输入仍应使用进程隔离。

明确接受有损丢弃时：

```csharp
var editor = FontEditor.FromWithTablePolicy(source, FontEditorTablePolicy.Drop);
foreach (var tag in editor.DroppedTables)
    Console.WriteLine($"Discarded: {tag}");
if (editor.HintingRemoved)
    Console.WriteLine("Glyph hinting was discarded; small-size grid fitting is lost.");
```

也可使用 `From(source, maxGlyphWork, maxReferencedNameBytes, maxCharacterMappings, FontEditorTablePolicy.Drop)` 同时设置导入预算。

### 导出 WOFF2

```csharp
using Sang.Fonts;

var font = SfntFont.Read(File.ReadAllBytes("font.ttf"));
var woff2 = Woff2Codec.Encode(font);          // 内置 Brotli + glyf/loca transform
File.WriteAllBytes("font.woff2", woff2);

var reopened = Woff2Codec.Decode(woff2);      // 读回同样可用 FontEditor 继续编辑
```

## 能力细节

容器与表：

- 枚举字体表，识别 `glyf`、CFF、CFF2 轮廓表；表访问返回只读视图，替换表时共享未修改的数据。
- 拒绝无效表标签、重复表、越界表和重叠表。
- 读取 `name` 中的 Unicode、Windows、ISO 和部分 Macintosh 编码，解析 format 1 语言标签，包括中文名称。
- 读取 `OS/2` 样式、字重与排版度量，以及 `post` 公共度量。
- `post` 格式 1、2、2.5、3 的字形名，CFF1 自定义与预定义 charset 字形名；CID-keyed CFF 不提供 glyph name。

轮廓：

- 简单与复合 TrueType 字形，支持隐含点与组件变换；不支持 cubic 点标志。
- CFF1 Type 2 CharString：声明宽度、flex、局部/全局子程序、hintmask，并校验宽度与 `hmtx` 一致；CID、显式字体矩阵、组合重音会显式报错。
- 单字形工作量上限：TrueType 最多访问 1,000,000 个字形节点（含根字形及组件）、累计处理 4,000,000 个展开点；CFF 最多执行 1,000,000 个 Type 2 数字或操作符（包括子程序）。超限抛 `NotSupportedException`，因此极复杂的合法字形也可能被拒绝。
- 直线、二次、三次贝塞尔曲线的精确包围盒，轮廓仿射变换。

编辑与生成：

- 新增、替换、删除字形，编辑 Unicode 映射、字宽、字体名称与基础度量；删字形后 `cmap` / `hmtx` / CFF `charset` / `post` 同步重建，glyph 0（`.notdef`）不可删。
- 新增字形的自动名称会避让已有 `post` 和 CFF 字符串中的名称。TTF 来源生成 CFF 时按可编辑的 `post` 名称建立 charset；字形 0 不是 `.notdef` 时显式拒绝。CFF 输出使用 `post` format 3。
- TrueType 来源的 `post` format 1、2、2.5、3 均可编辑；format 1 和 2.5 会转为 format 2，重复名称按 `FontInfo` 的唯一名称处理。format 2.5 的字形 0 非 `.notdef` 时拒绝。
- 三次曲线转二次曲线时，生成坐标每轴最大偏差 **≤ 0.6 font unit**，无法满足时明确失败。
- CFF Type 2 坐标按 16.16 定点数写出，相对增量以已编码的位置为基准，避免连续小数线段逐段累积舍入偏移；无法编码的增量会明确失败。
- 生成 TrueType 简单字形时在收集过程中拒绝超过 65,535 点或 32,767 个轮廓；保留复合结构时按 `maxp` 16 位字段限制展开点数和轮廓数。编码后只保留点数和轮廓数，不再复制点数组或保留所有已编码字形。生成 CFF 时只流式统计转换点范围，不为此保存完整 TrueType 点数组。生成过程流式处理三次曲线的转换结果，但公开的 `CubicCurveConverter.Convert` 仍返回完整列表；CFF 写出及生成过程本身也会分配内存，这些措施不构成输出或进程总资源上限。
- 渲染位置按输出格式各自对齐。TrueType 输出原样写入调用方（或源 TrueType 字体）的 `hmtx` 左边距，重建的 `glyf` 头部按实际点范围写包围盒，保留结构的字形沿用源包围盒：静态 TrueType 允许 `lsb ≠ xMin`，首个 phantom 点为 `pp1 = xMin - lsb`；只有 `head.flags` bit 1 置位时才要求相等（可变字体则必须相等）。编辑后若不相等，输出会清掉该位。TrueType 来源或新建字形生成 CFF 时，charstring 平移 `lsb - xMin`，其中 `xMin` 使用对应 TrueType 输出的包围盒下界。CFF 来源字形保留其坐标语义，左边距修改量以导入时的值为基准平移轮廓；改回原值时恢复原位置，替换轮廓也沿用这一基准。CFF 输出保留设置的 `lsb`；为使 TTF 和 CFF 位置一致，TTF 输出的 `lsb` 是转换后 `glyf` 的 `xMin` 加上左边距修改量，可能不同于设置值，因为 TrueType 包围盒包含控点。若换算后的 TTF 左边距超出 16 位范围，则明确失败。CFF 来源输出不需要先将轮廓转换为 TrueType；`head` 与 CFF `FontBBox` 按平移后未取整的点范围重算。本机 351 个系统 TTF 中有 19 个 `lsb ≠ xMin`（最大 986 单位），182 个 `Drop` 产物与源字体的 `lsb` 逐字形相同；这是 2026-12-08 的历史验收结果，不代表当前系统字体覆盖率。当前可复现回归基线为 3/3，系统字体诊断见 [验收记录](docs/acceptance-log.md)。若把 TrueType 来源的 `lsb` 改回 `xMin`，FreeType 会把整字平移 `lsb - xMin`（实测 `CASTELAR` 的 U+0109 在 48px 下墨迹左缘 1px → -5px，推进均为 25px）。
- TrueType 输出在「连续两个 off-curve 控点的中点」处省略 on-curve 点，连续相同标志按 `REPEAT_FLAG` 压缩：未编辑字形重建后点数与体积不膨胀。
- `RenameFamily` 同步写回 Unicode、Windows、Mac Roman（平台 1、编码 0）记录与唯一标识 nameID 3；Mac Roman 无法表示的字符丢弃对应 Mac 记录，其他 Macintosh 编码记录按原字节保留。
- 编辑时区分名称用途：描述型（`0`、`7`–`14`、`19`）保留制表符与换行/回车，版权与许可描述可多行；标识型（`1`–`6`、`16`–`18`、`20`–`22`）含任何控制字符即拒绝，PostScript 名称保持单行，生成的 `6` 号名称只保留 `[A-Za-z0-9-]`。

WOFF：

- WOFF1：zlib 逐表解压，支持压缩与原样存储表，解压后复用 SFNT 的目录与 checksum 校验。
- WOFF2：header + 表目录 + `transformLength`；TrueType 走 `glyf`/`loca` transform，CFF 走 null transform；编码端移除失效的 `DSIG` 并设置 `head.flags`。
- 解码默认限制解压后的表流和重建 SFNT 为 256 MiB，WOFF1 的解压元数据也受同一上限约束；可用 `Decode(data, maxDecompressedBytes)` 显式调整。此限制不是进程总内存上限。
- 本阶段不做：TTC 内嵌 WOFF2、`hmtx` transform，遇到时显式报错。

## 测试与打包

安装 .NET 11 SDK 及 .NET 10 和 11 运行时后，从本目录运行两个目标框架的测试：

```powershell
dotnet test SangFonts.slnx
```

CI 使用固定种子的容器和表变异输入以及针对资源放大的合成字形回归，整个测试与打包任务限时 15 分钟。TTC 校验使用分块累加，避免对跨 face 的大范围重复求和。测试不证明任意输入的安全性：SFNT 默认流入口不限制输入大小，`FontEditor.From` 默认不限制整个字体的轮廓工作量，也没有进程总内存上限。处理不可信字体时应设置相关预算，并使用独立进程与资源限制。

打包（输出 `src/Sang.Fonts/bin/Release/Sang.Fonts.<version>.nupkg`，包内含 README、logo 与 LICENSE）：

```powershell
dotnet pack src\Sang.Fonts -c Release
```

可选的 fontTools 独立语义对照需要单独安装 Python 的 `fonttools`；它不是库的运行时依赖：

```powershell
python tests\compare-fonttools.py
```

仓库内的开发文档不随包发布，放在 `docs/`：`acceptance-log.md` 记验收与实测数字，`layout-tables.md` 记布局表保留策略与理由；当前状态与清单见 `TODO.md`。

### 许可

源代码采用 Apache-2.0；测试字体仅获授权随本仓库分发及用于测试，不随任何包发布。

## 关键词

.NET 字体库 · 字体解析 · 字体编辑 · 字体生成 · TTF · OTF · SFNT · WOFF · WOFF2 · TTC · glyf · 复合字形 · CFF · Type2 CharString · charstring · 字形轮廓 · 字符映射 cmap · 字体名称表 name · OpenType · TrueType · font library · font parser · font editor · font builder

许可证：Apache-2.0。