using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReusesGlyphIdsWithoutReusingExistingGlyphNames(bool trueType)
    {
        var source = FontEditor.Create(1000, "Unique Glyph Names", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = trueType ? source.BuildTrueType() : source.BuildOpenTypeCff();
        var editor = FontEditor.From(font);

        editor.RemoveGlyph(1);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);
        editor.RemoveGlyph(1);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);

        var names = FontInfo.Read(editor.BuildTrueType()).Glyphs.Select(glyph => glyph.Name).ToArray();
        Assert.Equal(new[] { ".notdef", "gid00002_1", "gid00002_2" }, names);
        var cff = CffCharStrings.Read(editor.BuildOpenTypeCff());
        Assert.Equal(names, Enumerable.Range(0, cff.GlyphCount).Select(cff.GetGlyphName));
    }

    [Fact]
    public void PreservesTrueTypeGlyphNamesWhenGeneratingCff()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var editor = FontEditor.From(source);
        var expected = FontInfo.Read(source);

        var output = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var actual = FontInfo.Read(output);

        Assert.Equal(expected.Glyphs.Select(glyph => glyph.Name), actual.Glyphs.Select(glyph => glyph.Name));
        Assert.Equal(expected.Characters.Mappings, actual.Characters.Mappings);
        Assert.Equal(0x00030000u, BinaryPrimitives.ReadUInt32BigEndian(output.GetTable("post").Span));
        Assert.Equal(32, output.GetTable("post").Length);
    }

    [Fact]
    public void RejectsCffConversionWhenGlyphZeroHasAnotherName()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var post = source.GetTable("post").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(34), 1);
        var editor = FontEditor.From(source.WithTable("post", post));

        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditsTrueTypeWithLegacyPostNames(bool format25)
    {
        var source = FontEditor.Create(1000, "Legacy Names", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 650, 0);
        source.MapCharacter('A', 1);
        source.MapCharacter('B', 2);
        var font = source.BuildTrueType();
        var post = font.GetTable("post").Span[..32].ToArray();
        if (format25)
        {
            Array.Resize(ref post, 39);
            BinaryPrimitives.WriteUInt32BigEndian(post, 0x00025000);
            BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(32), 3);
            post[36] = 0xff;
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(post, 0x00010000);
        }

        font = font.WithTable("post", post);
        var expectedNames = FontInfo.Read(font).Glyphs.Select(glyph => glyph.Name).ToArray();
        Assert.Equal(format25 ? new[] { ".notdef", ".null", ".null.1" } :
            new[] { ".notdef", ".null", "nonmarkingreturn" }, expectedNames);

        var editor = FontEditor.From(font);
        editor.RemoveGlyph(1);
        var added = editor.AddGlyph(Box(), 700, 0);
        editor.MapCharacter('C', added);
        var ttf = SfntFont.Read(editor.BuildTrueType().ToArray());
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var names = new[] { expectedNames[0], expectedNames[2], "gid00002" };
        Assert.Equal(names, FontInfo.Read(ttf).Glyphs.Select(glyph => glyph.Name));
        Assert.Equal(names, FontInfo.Read(cff).Glyphs.Select(glyph => glyph.Name));
        Assert.Equal((ushort)1, CharacterMap.Read(ttf).Mappings['B']);
        Assert.Equal((ushort)2, CharacterMap.Read(cff).Mappings['C']);
        Assert.Equal(0x00020000u, BinaryPrimitives.ReadUInt32BigEndian(ttf.GetTable("post").Span));
    }

    [Fact]
    public void RejectsLegacyPostWithNonNotdefGlyphZero()
    {
        var font = FontEditor.Create(1000, "Legacy Names", 800, -200).BuildTrueType();
        var post = new byte[35];
        font.GetTable("post").Span[..32].CopyTo(post);
        BinaryPrimitives.WriteUInt32BigEndian(post, 0x00025000);
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(32), 1);
        post[34] = 1;

        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("post", post)));
    }

    [Fact]
    public void CreatesAndEditsGlyphsAndUnicodeMappings()
    {
        var editor = FontEditor.Create(1000, "Editor Test", 800, -200);
        var firstGlyph = editor.AddGlyph(Box(), 600, 10);
        var secondGlyph = editor.AddGlyph(new GlyphOutline([]), 500, 0);
        editor.MapCharacter('A', firstGlyph);
        editor.MapCharacter('B', secondGlyph);
        editor.ReplaceGlyphOutline(secondGlyph, Box());
        editor.SetGlyphMetrics(secondGlyph, 520, 8);
        editor.SetFontMetrics(750, -250, 20, 700, 7);
        editor.RenameFamily("Edited Font");
        editor.RemoveGlyph(firstGlyph);

        Assert.Equal("Edited Font", editor.FamilyName);
        Assert.False(editor.CharacterMappings.ContainsKey('A'));
        Assert.Equal(1, editor.CharacterMappings['B']);

        var font = SfntFont.Read(editor.BuildTrueType().ToArray());
        var info = FontInfo.Read(font);
        Assert.Equal("Edited Font", Assert.Single(info.Names.Records, record => record.NameId == 1).Value);
        Assert.Equal((ushort)520, info.Glyphs[1].Metrics.AdvanceWidth);
        // 左边距按 SetGlyphMetrics 传入的 8 保留：静态 TrueType 允许 lsb 与 xMin 不同。
        Assert.Equal((short)8, info.Glyphs[1].Metrics.LeftSideBearing);
        Assert.Equal(1, info.Characters.Mappings['B']);
        Assert.Equal((ushort)700, info.Os2.WeightClass);
        Assert.Equal((short)750, info.Metrics.Ascender);
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(font).ReadGlyph(1));
    }

    [Fact]
    public void GeneratesReadableTrueTypeAndCffFonts()
    {
        var editor = CreateFont();

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());

        Assert.Equal(GlyphOutlineKind.TrueType, trueType.OutlineKind);
        Assert.Equal(GlyphOutlineKind.Cff, cff.OutlineKind);
        Assert.Equal(1, CharacterMap.Read(trueType).Mappings['A']);
        Assert.Equal(1, CharacterMap.Read(cff).Mappings['A']);
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(trueType).ReadGlyph(1));
        AssertOutlineEqual(Box(), new CffGlyphReader(cff).ReadGlyph(1));
        Assert.Equal((ushort)600, FontMetrics.Read(trueType).GetGlyphMetrics(1).AdvanceWidth);
        Assert.Equal((ushort)600, FontMetrics.Read(cff).GetGlyphMetrics(1).AdvanceWidth);
    }

    [Fact]
    public void BuildsCffWithFullUnsignedAdvanceWidthRange()
    {
        var editor = FontEditor.Create(1000, "Wide Metrics", 800, -200);
        var zeroWidthGlyph = editor.AddGlyph(new GlyphOutline([]), 0, 0);
        var maximumWidthGlyph = editor.AddGlyph(new GlyphOutline([]), ushort.MaxValue, 0);

        var generated = editor.BuildOpenTypeCff();
        var metrics = FontMetrics.Read(generated);
        var reader = new CffGlyphReader(generated);

        Assert.Equal((ushort)0, metrics.GetGlyphMetrics(zeroWidthGlyph).AdvanceWidth);
        Assert.Equal(ushort.MaxValue, metrics.GetGlyphMetrics(maximumWidthGlyph).AdvanceWidth);
        Assert.Equal(0, reader.ReadGlyph(zeroWidthGlyph).DeclaredWidth);
        Assert.Equal((double)ushort.MaxValue, reader.ReadGlyph(maximumWidthGlyph).DeclaredWidth);
        Assert.Empty(reader.ReadGlyph(zeroWidthGlyph).Contours);
        Assert.Empty(reader.ReadGlyph(maximumWidthGlyph).Contours);
    }

    [Fact]
    public void RebuildsUnicodeRangesAndCompressesHorizontalMetrics()
    {
        var editor = FontEditor.Create(1000, "Metric Test", 800, -200);
        var latinGlyph = editor.AddGlyph(new GlyphOutline([]), 500, 0);
        var cjkGlyph = editor.AddGlyph(new GlyphOutline([]), 500, 0);
        editor.MapCharacter('A', latinGlyph);
        editor.MapCharacter(0x4E00, cjkGlyph);
        var font = editor.BuildTrueType();
        var os2 = font.GetTable("OS/2").Span;
        var hhea = font.GetTable("hhea").Span;
        var metrics = FontMetrics.Read(font);

        Assert.Equal(500, BinaryPrimitives.ReadInt16BigEndian(os2[2..]));
        Assert.Equal(0x41, BinaryPrimitives.ReadUInt16BigEndian(os2[64..]));
        Assert.Equal(0x4E00, BinaryPrimitives.ReadUInt16BigEndian(os2[66..]));
        Assert.Equal(1U, BinaryPrimitives.ReadUInt32BigEndian(os2[42..]) & 1);
        Assert.Equal(1U << 27, BinaryPrimitives.ReadUInt32BigEndian(os2[46..]) & (1U << 27));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(hhea[34..]));
        Assert.Equal(10, font.GetTable("hmtx").Length);
        Assert.Equal((ushort)500, metrics.GetGlyphMetrics(latinGlyph).AdvanceWidth);
        Assert.Equal((ushort)500, metrics.GetGlyphMetrics(cjkGlyph).AdvanceWidth);
    }

    [Fact]
    public void RoundsTrueTypeCoordinatesAwayFromNegativeInfinityAtHalfValues()
    {
        var editor = FontEditor.Create(1000, "Rounding Test", 800, -200);
        var glyphId = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0.5, 0), [
                new LineSegment(new FontPoint(-1.5, 1.5)),
                new LineSegment(new FontPoint(0.5, 0))
            ])
        ]), 500, 0);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var contour = new TrueTypeGlyphReader(generated).ReadGlyph(glyphId).Contours[0];

        Assert.Equal(new FontPoint(1, 0), contour.Start);
        Assert.Equal(new LineSegment(new FontPoint(-1, 2)), contour.Segments[0]);
    }

    [Theory]
    [InlineData("latin/base.ttf", GlyphOutlineKind.TrueType)]
    [InlineData("latin/fixture-cff.otf", GlyphOutlineKind.Cff)]
    public void EditsAndRegeneratesSupportedStaticFonts(string fileName, GlyphOutlineKind sourceKind)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        Assert.Equal(sourceKind, source.OutlineKind);
        var editor = FontEditor.From(source);
        var addedGlyph = editor.AddGlyph(Box(), 600, 0);
        editor.MapCharacter(0x1F600, addedGlyph);
        editor.SetGlyphMetrics(addedGlyph, 610, 3);

        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var generatedCff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());

        Assert.True(CharacterMap.Read(generated).TryGetGlyphId(0x1F600, out var glyphId));
        Assert.Equal((ushort)addedGlyph, glyphId);
        Assert.Equal((ushort)610, FontMetrics.Read(generated).GetGlyphMetrics(glyphId).AdvanceWidth);
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(generated).ReadGlyph(glyphId));
        Assert.True(CharacterMap.Read(generatedCff).TryGetGlyphId(0x1F600, out var cffGlyphId));
        Assert.Equal(glyphId, cffGlyphId);
        Assert.Equal((ushort)610, FontMetrics.Read(generatedCff).GetGlyphMetrics(cffGlyphId).AdvanceWidth);
        // CFF 的 charstring 坐标就是字形原点下的绝对位置，渲染器不会按 hmtx lsb 平移；
        // 为了让两种格式的墨迹都落在 lsb（这里是 3），CFF 输出把轮廓整体平移了 3。
        Assert.Equal((short)3, FontMetrics.Read(generatedCff).GetGlyphMetrics(cffGlyphId).LeftSideBearing);
        AssertOutlineTranslated(Box(), new CffGlyphReader(generatedCff).ReadGlyph(cffGlyphId), 3);
    }

    [Fact]
    public void ClearsLsbAtOriginFlagWhenEditedMetricsNoLongerMatchBounds()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var head = source.GetTable("head").ToArray();
        head[17] |= 0x02; // head.flags bit 1: 每个字形的 pp1 为 0，要求 lsb 等于 xMin
        var editor = FontEditor.From(source.WithTable("head", head));
        editor.SetGlyphMetrics(3, 500, 100);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        // 编辑后的 lsb 不再等于 glyf 头部 xMin，标志必须清掉，否则声明与实际内容矛盾。
        Assert.Equal(0, generated.GetTable("head").Span[17] & 0x02);
        Assert.Equal((short)100, FontMetrics.Read(generated).GetGlyphMetrics(3).LeftSideBearing);
        Assert.NotEqual(100, ReadGlyphHeader(generated, 3)!.Value.XMin);
    }

    [Fact]
    public void PositionsCffGlyphsAtDeclaredLeftSideBearing()
    {
        var editor = FontEditor.Create(1000, "Cff Bearings", 800, -200);
        var glyph = editor.AddGlyph(Box(), 600, 0);
        editor.SetGlyphMetrics(glyph, 650, 100);

        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var cffGlyph = new CffGlyphReader(cff).ReadGlyph(glyph);
        Assert.Equal(100d, GlyphGeometry.GetBounds(cffGlyph)!.Value.XMin, 0.02);
        Assert.Equal((short)100, FontMetrics.Read(cff).GetGlyphMetrics(glyph).LeftSideBearing);

        // TrueType 不改坐标：头部 xMin 仍是 0，pp1 = xMin - lsb = -100，墨迹左缘照样落在 lsb。
        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        Assert.Equal((short)0, ReadGlyphHeader(trueType, glyph)!.Value.XMin);
        Assert.Equal((short)100, FontMetrics.Read(trueType).GetGlyphMetrics(glyph).LeftSideBearing);
        // CFF 平移后字体包围盒随之更新，否则 head/FontBBox 会指向平移前的位置。
        var cffHead = cff.GetTable("head").Span;
        Assert.Equal((short)100, BinaryPrimitives.ReadInt16BigEndian(cffHead[36..]));
        Assert.Equal((short)600, BinaryPrimitives.ReadInt16BigEndian(cffHead[40..]));
    }

    [Fact]
    public void AlignsCffAndTrueTypeInkWhenControlPointsExceedInkBounds()
    {
        // 二次曲线的控点在 x=-100，实际墨迹左缘在 -25：TrueType 的 xMin 取全部点（含控点），
        // CFF 的渲染位置必须按同一个 xMin 平移，否则两边会差出「墨迹 - 控点」的距离。
        var curve = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(-100, 100), new FontPoint(200, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);
        var editor = FontEditor.Create(1000, "Curve", 800, -200);
        var glyph = editor.AddGlyph(curve, 400, 0);
        editor.MapCharacter('A', glyph);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        Assert.Equal((short)-100, ReadGlyphHeader(trueType, glyph)!.Value.XMin);
        Assert.Equal((short)0, FontMetrics.Read(trueType).GetGlyphMetrics(glyph).LeftSideBearing);

        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var ink = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!;
        // TrueType 渲染左缘 = 墨迹左缘(-25) - pp1(-100) = 75；CFF 必须同为 75。
        Assert.Equal(75d, ink.Value.XMin, 0.5);
        Assert.Equal((short)0, FontMetrics.Read(cff).GetGlyphMetrics(glyph).LeftSideBearing);
    }

    [Fact]
    public void ResavesCffSourceWithoutMovingOutlines()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var sourceReader = new CffGlyphReader(source);
        var generatedReader = new CffGlyphReader(generated);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            AssertOutlineEqual(sourceReader.ReadGlyph(glyphId), generatedReader.ReadGlyph(glyphId));
        }
    }

    [Fact]
    public void CffFontBoundsCoverFractionalOutlines()
    {
        var outline = new GlyphOutline([
            new GlyphContour(new FontPoint(-0.4, 0), [
                new LineSegment(new FontPoint(100.4, 0)),
                new LineSegment(new FontPoint(100.4, 50)),
                new LineSegment(new FontPoint(-0.4, 50)),
                new LineSegment(new FontPoint(-0.4, 0))
            ])
        ]);
        var editor = FontEditor.Create(1000, "Fraction", 800, -200);
        var glyph = editor.AddGlyph(outline, 200, 0);
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());

        // 包围盒不能小于实际轮廓：按未取整的点范围取 floor/ceil，而不是先取整再算。
        var ink = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!.Value;
        var head = cff.GetTable("head").Span;
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(head[36..]) <= ink.XMin);
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(head[40..]) >= ink.XMax);
    }

    [Fact]
    public void WritesCffOutlinesBeyondTrueTypePointLimit()
    {
        var segments = new List<OutlineSegment>(66000);
        for (var index = 1; index <= 66000; index++)
        {
            segments.Add(new LineSegment(new FontPoint(index % 500, index % 700)));
        }

        var editor = FontEditor.Create(1000, "Big", 800, -200);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        // CFF 没有 65535 点限制，写出不应该继承 TrueType 的点数检查。
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        Assert.Equal(2, CffCharStrings.Read(cff).GlyphCount);
        Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
    }

    [Fact]
    public void WritesAndResavesCffWithControlPointsOutsideTrueTypeRange()
    {
        var editor = FontEditor.Create(1000, "Cff Coordinates", 800, -200);
        var glyph = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(32767.6, 100), new FontPoint(0, 200)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 20000, 0);

        var cff = editor.BuildOpenTypeCff();
        Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        var original = new CffGlyphReader(cff).ReadGlyph(glyph);
        var rebuilt = FontEditor.From(cff).BuildOpenTypeCff();
        AssertOutlineEqual(original, new CffGlyphReader(rebuilt).ReadGlyph(glyph));
    }

    [Fact]
    public void AlignsCffAndTrueTypeInkWhenCubicControlPointsShiftOnConversion()
    {
        // 三次曲线的原始控点 x=-100，转成二次后控点位置会变；CFF 的平移量必须按
        // TrueType 转换后的点范围算，否则两边渲染位置会相差几十个单位。
        var curve = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new CubicSegment(new FontPoint(-100, 100), new FontPoint(200, 100), new FontPoint(200, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);
        var editor = FontEditor.Create(1000, "Cubic", 800, -200);
        var glyph = editor.AddGlyph(curve, 400, 0);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var trueTypeInk = GlyphGeometry.GetBounds(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph))!;
        // TrueType 的原始坐标要按 pp1 = 头部 xMin - lsb 平移才是渲染位置。
        var header = ReadGlyphHeader(trueType, glyph)!.Value;
        var renderedTrueTypeLeft = trueTypeInk.Value.XMin +
            (FontMetrics.Read(trueType).GetGlyphMetrics(glyph).LeftSideBearing - header.XMin);
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var cffInk = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!;

        // 允许二次近似的误差（TrueTypeCurveError = 0.6），但不能是控点口径错位那种整字级偏差。
        Assert.True(Math.Abs(cffInk.Value.XMin - renderedTrueTypeLeft) < 2,
            $"CFF ink {cffInk.Value.XMin} vs TrueType rendered ink {renderedTrueTypeLeft}");
    }

    [Fact]
    public void PreservesClosedCubicConversionAndCrossFormatPosition()
    {
        var start = new FontPoint(0, 0);
        var outline = new GlyphOutline([
            new GlyphContour(start, [
                new CubicSegment(new FontPoint(1200, 1600), new FontPoint(-1200, 1600), start)
            ])
        ]);
        var editor = FontEditor.Create(1000, "Closed Cubic", 800, -200);
        var glyph = editor.AddGlyph(outline, 1000, 100);

        var trueType = editor.BuildTrueType();
        var contour = Assert.Single(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph).Contours);
        Assert.True(contour.Segments.Count > 1);
        Assert.Equal(start, contour.Segments[^1].End);
        var header = ReadGlyphHeader(trueType, glyph)!.Value;
        var trueTypeBounds = GlyphGeometry.GetBounds(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph))!.Value;
        var cffBounds = GlyphGeometry.GetBounds(new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph))!.Value;
        Assert.True(Math.Abs(cffBounds.XMin - (trueTypeBounds.XMin + 100 - header.XMin)) < 2);
    }

    [Fact]
    public void KeepsCffSourcePositionWhenOutlineIsResubmittedUnchanged()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var sourceReader = new CffGlyphReader(source);
        var editor = FontEditor.From(source);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            editor.ReplaceGlyphOutline(glyphId, sourceReader.ReadGlyph(glyphId));
        }

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var generatedReader = new CffGlyphReader(generated);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            AssertOutlineEqual(sourceReader.ReadGlyph(glyphId), generatedReader.ReadGlyph(glyphId));
        }
    }

    [Fact]
    public void KeepsCffCoordinateSystemWhenReplacingOutline()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var glyph = editor.CharacterMappings['B'];
        var original = new CffGlyphReader(source).ReadGlyph(glyph);
        var replacement = GlyphTransforms.Apply(original, new GlyphTransform(1, 0, 0, 1, 0, 10));

        editor.ReplaceGlyphOutline(glyph, replacement);

        var generated = editor.BuildOpenTypeCff();
        AssertOutlineEqual(replacement, new CffGlyphReader(generated).ReadGlyph(glyph));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(348)]
    public void AppliesEditedMetricsToCffSourceGlyphs(int delta)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var glyph = editor.CharacterMappings['B'];
        var sourceMetrics = FontMetrics.Read(source).GetGlyphMetrics(glyph);
        var newBearing = checked((short)(sourceMetrics.LeftSideBearing + delta));
        editor.SetGlyphMetrics(glyph, sourceMetrics.AdvanceWidth, newBearing);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var trueTypeMetrics = FontMetrics.Read(trueType);
        var trueTypeInk = GlyphGeometry.GetBounds(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph))!;
        var header = ReadGlyphHeader(trueType, glyph)!.Value;
        Assert.Equal(header.XMin + delta, trueTypeMetrics.GetGlyphMetrics(glyph).LeftSideBearing);
        var renderedTrueTypeLeft = trueTypeInk.Value.XMin +
            (trueTypeMetrics.GetGlyphMetrics(glyph).LeftSideBearing - header.XMin);

        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        Assert.Equal(newBearing, FontMetrics.Read(cff).GetGlyphMetrics(glyph).LeftSideBearing);
        var cffInk = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!;
        Assert.True(Math.Abs(cffInk.Value.XMin - renderedTrueTypeLeft) < 2,
            $"CFF ink {cffInk.Value.XMin} vs TrueType rendered ink {renderedTrueTypeLeft}");
        var sourceInk = GlyphGeometry.GetBounds(new CffGlyphReader(source).ReadGlyph(glyph))!;
        Assert.Equal(sourceInk.Value.XMin + delta, cffInk.Value.XMin, 0.02);

        editor.SetGlyphMetrics(glyph, sourceMetrics.AdvanceWidth, sourceMetrics.LeftSideBearing);
        var restored = editor.BuildOpenTypeCff();
        AssertOutlineEqual(
            new CffGlyphReader(source).ReadGlyph(glyph),
            new CffGlyphReader(restored).ReadGlyph(glyph));
        var restoredTrueType = editor.BuildTrueType();
        Assert.Equal(ReadGlyphHeader(restoredTrueType, glyph)!.Value.XMin,
            FontMetrics.Read(restoredTrueType).GetGlyphMetrics(glyph).LeftSideBearing);
    }

    [Fact]
    public void RejectsCffBearingConversionOutsideTrueTypeRange()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var glyph = editor.CharacterMappings['B'];
        var advance = FontMetrics.Read(source).GetGlyphMetrics(glyph).AdvanceWidth;
        editor.SetGlyphMetrics(glyph, advance, short.MinValue);

        var error = Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        Assert.Contains("metric", error.Message);
    }

    [Theory]
    [InlineData("latin/fixture-cff.otf")]
    [InlineData("latin/base.ttf")]
    public void WritesTrueTypeBoundsConsistentWithLeftSideBearings(string fileName)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        var editor = FontEditor.From(source);
        editor.AddGlyph(Box(), 600, 40);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var metrics = FontMetrics.Read(generated);
        var sourceMetrics = FontMetrics.Read(source);
        var reader = new TrueTypeGlyphReader(generated);

        for (var glyphId = 0; glyphId < metrics.GlyphCount; glyphId++)
        {
            var header = ReadGlyphHeader(generated, glyphId);
            var lsb = metrics.GetGlyphMetrics(glyphId).LeftSideBearing;
            if (header is null)
            {
                continue;
            }

            // 静态 TrueType 不要求 lsb 等于 xMin：区别是 pp1 = xMin - lsb。
            // TrueType 来源保留输入左边距；CFF 来源的 lsb 不参与 CFF 摆放，转换时取头部
            // xMin（pp1 = 0），渲染位置与原 CFF 一致。
            if (glyphId < sourceMetrics.GlyphCount && source.OutlineKind == GlyphOutlineKind.Cff)
            {
                Assert.Equal(header.Value.XMin, lsb);
            }
            else if (glyphId < sourceMetrics.GlyphCount)
            {
                Assert.Equal(sourceMetrics.GetGlyphMetrics(glyphId).LeftSideBearing, lsb);
            }
            else
            {
                Assert.Equal((short)40, lsb);
            }

            var bounds = GlyphGeometry.GetBounds(reader.ReadGlyph(glyphId));
            Assert.NotNull(bounds);
            var ink = bounds!.Value;
            // 头部 bbox 覆盖全部点（含二次控点），必须能够容纳实际墨迹。
            Assert.True(header.Value.XMin <= ink.XMin && header.Value.XMax >= ink.XMax);
            Assert.True(header.Value.YMin <= ink.YMin && header.Value.YMax >= ink.YMax);

            if (glyphId < sourceMetrics.GlyphCount)
            {
                var sourceBounds = GlyphGeometry.GetBounds(source.OutlineKind == GlyphOutlineKind.Cff
                    ? new CffGlyphReader(source).ReadGlyph(glyphId)
                    : new TrueTypeGlyphReader(source).ReadGlyph(glyphId));
                if (sourceBounds is { } expected)
                {
                    Assert.Equal(expected.XMin, ink.XMin, 1.5);
                    Assert.Equal(expected.YMin, ink.YMin, 1.5);
                    Assert.Equal(expected.XMax, ink.XMax, 1.5);
                    Assert.Equal(expected.YMax, ink.YMax, 1.5);
                }
            }
        }
    }

    [Fact]
    public void RejectsInvalidUnicodeMappings()
    {
        var editor = FontEditor.Create(1000, "Editor Test", 800, -200);
        var glyphId = editor.AddGlyph(new GlyphOutline([]), 400, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MapCharacter(0xD800, glyphId));
        Assert.Throws<ArgumentException>(() => editor.MapCharacter('A', 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MapCharacter('A', 2));
    }

    [Fact]
    public void ConvertsCubicCurvesToQuadraticsWithinTheRequestedTolerance()
    {
        var curve = new CubicSegment(
            new FontPoint(100.0 / 3, 100.0 / 3),
            new FontPoint(200.0 / 3, 100.0 / 3),
            new FontPoint(100, 0));

        var converted = CubicCurveConverter.Convert(curve, new FontPoint(0, 0));

        Assert.Equal(new[] { new QuadraticSegment(new FontPoint(50, 50), curve.End) }, converted);
        var complexCurve = new CubicSegment(
            new FontPoint(0, 100), new FontPoint(100, 100), new FontPoint(100, 0));
        var pieces = CubicCurveConverter.Convert(complexCurve, new FontPoint(0, 0));
        Assert.True(pieces.Count > 1);
        Assert.Equal(0, pieces.Count & (pieces.Count - 1));

        for (var pieceIndex = 0; pieceIndex < pieces.Count; pieceIndex++)
        {
            var start = pieceIndex == 0 ? new FontPoint(0, 0) : pieces[pieceIndex - 1].End;
            for (var sample = 0; sample <= 100; sample++)
            {
                var localT = sample / 100.0;
                var source = EvaluateCubic(
                    new FontPoint(0, 0), complexCurve.Control1, complexCurve.Control2, complexCurve.End,
                    (pieceIndex + localT) / pieces.Count);
                var approximation = EvaluateQuadratic(start, pieces[pieceIndex].Control, pieces[pieceIndex].End, localT);
                Assert.InRange(Math.Abs(source.X - approximation.X), 0, 0.600001);
                Assert.InRange(Math.Abs(source.Y - approximation.Y), 0, 0.600001);
            }
        }

        var editor = FontEditor.Create(1000, "Curve Test", 800, -200);
        var glyphId = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                complexCurve,
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 600, 0);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var generatedCurve = new TrueTypeGlyphReader(generated).ReadGlyph(glyphId);
        var quadraticPieces = generatedCurve.Contours[0].Segments.OfType<QuadraticSegment>().ToArray();
        Assert.True(quadraticPieces.Length > 1);
        Assert.Equal(0, quadraticPieces.Length & (quadraticPieces.Length - 1));

        for (var pieceIndex = 0; pieceIndex < quadraticPieces.Length; pieceIndex++)
        {
            var start = pieceIndex == 0 ? new FontPoint(0, 0) : quadraticPieces[pieceIndex - 1].End;
            for (var sample = 0; sample <= 100; sample++)
            {
                var localT = sample / 100.0;
                var source = EvaluateCubic(
                    new FontPoint(0, 0), complexCurve.Control1, complexCurve.Control2, complexCurve.End,
                    (pieceIndex + localT) / quadraticPieces.Length);
                var approximation = EvaluateQuadratic(
                    start, quadraticPieces[pieceIndex].Control, quadraticPieces[pieceIndex].End, localT);
                Assert.InRange(Math.Abs(source.X - approximation.X), 0, 0.600001);
                Assert.InRange(Math.Abs(source.Y - approximation.Y), 0, 0.600001);
            }
        }
    }

    [Fact]
    public void OmitsOnCurvePointsThatMatchTheImpliedMidpoint()
    {
        var editor = FontEditor.Create(1000, "Implied Points", 800, -200);
        // 中段终点 (200,0) 正好是两个控点的中点：应省略该 on-curve 点。
        var implied = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(100, 0), new FontPoint(200, 0)),
                new QuadraticSegment(new FontPoint(300, 0), new FontPoint(400, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 500, 0);
        // 中段终点偏离中点 10 个单位：必须显式写出，不能当成隐含点。
        var explicitPoint = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(100, 0), new FontPoint(210, 0)),
                new QuadraticSegment(new FontPoint(300, 0), new FontPoint(400, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 500, 0);

        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        // start + 两个控点 + 末尾 on-curve 点。
        Assert.Equal(4, ReadPointCount(generated, implied));
        Assert.Equal(5, ReadPointCount(generated, explicitPoint));
        var reader = new TrueTypeGlyphReader(generated);
        Assert.Equal(3, reader.ReadGlyph(implied).Contours[0].Segments.Count);
        Assert.Equal(3, reader.ReadGlyph(explicitPoint).Contours[0].Segments.Count);
    }

    [Fact]
    public void RebuildingUneditedTrueTypeFontKeepsPointCountFromGrowing()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var editor = FontEditor.From(source);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        var sourcePoints = 0;
        var generatedPoints = 0;
        for (var glyphId = 0; glyphId < FontMetrics.Read(source).GlyphCount; glyphId++)
        {
            var sourceCount = ReadPointCount(source, glyphId);
            if (sourceCount > 0)
            {
                sourcePoints += sourceCount;
            }

            var generatedCount = ReadPointCount(generated, glyphId);
            if (generatedCount > 0)
            {
                generatedPoints += generatedCount;
            }
        }

        Assert.True(sourcePoints > 0);
        // 只有「中点隐含点」会被省略，不允许出现「显式写点」带来的膨胀。
        Assert.True(generatedPoints <= sourcePoints,
            $"generated {generatedPoints} points, source {sourcePoints} points");
    }

}
