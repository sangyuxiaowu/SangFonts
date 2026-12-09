using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class ProjectAcceptanceTests
{
    [Fact]
    public void EditsAnExistingOpenTypeFontAddsUnicodeGlyphsAndRegeneratesCff()
    {
        var source = LoadFont("base.otf");
        Assert.Equal(GlyphOutlineKind.Cff, source.OutlineKind);
        var editor = FontEditor.From(source);
        var addedGlyph = editor.AddGlyph(Box(), 620, 0);
        editor.MapCharacter(0x4E2D, addedGlyph);
        editor.MapCharacter(0x3001, addedGlyph);
        editor.RenameFamily("Acceptance Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var generatedTrueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var info = FontInfo.Read(generated);
        var trueTypeInfo = FontInfo.Read(generatedTrueType);

        Assert.Equal(GlyphOutlineKind.Cff, generated.OutlineKind);
        Assert.Contains(info.Names.Records, record => record.NameId == 1 && record.Value == "Acceptance Font");
        Assert.Equal(info.Glyphs.Select(glyph => glyph.Name), trueTypeInfo.Glyphs.Select(glyph => glyph.Name));
        Assert.Equal(info.Characters.Mappings, trueTypeInfo.Characters.Mappings);
        Assert.Equal((ushort)620, info.Glyphs[addedGlyph].Metrics.AdvanceWidth);
        Assert.Equal(info.Glyphs[addedGlyph].Metrics.AdvanceWidth, trueTypeInfo.Glyphs[addedGlyph].Metrics.AdvanceWidth);
        Assert.Contains(0x4E2D, info.Glyphs[addedGlyph].CodePoints);
        Assert.Contains(0x3001, info.Glyphs[addedGlyph].CodePoints);
        AssertOutlineEqual(Box(), new CffGlyphReader(generated).ReadGlyph(addedGlyph));
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(generatedTrueType).ReadGlyph(addedGlyph));
    }

    [Fact]
    public void GeneratesMatchingTrueTypeAndCffGlyphNamesMappingsWidthsAndContours()
    {
        var editor = FontEditor.Create(1000, "Cross Format", 800, -200);
        var space = editor.AddGlyph(new GlyphOutline([]), 250, 0);
        var punctuation = editor.AddGlyph(Box(), 600, 0);
        var ideograph = editor.AddGlyph(Box(), 700, 0);
        editor.MapCharacter(0x20, space);
        editor.MapCharacter(0x21, punctuation);
        editor.MapCharacter(0x4E2D, ideograph);
        editor.MapCharacter(0x3001, punctuation);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var trueTypeInfo = FontInfo.Read(trueType);
        var cffInfo = FontInfo.Read(cff);

        Assert.Equal(trueTypeInfo.Glyphs.Select(glyph => glyph.Name), cffInfo.Glyphs.Select(glyph => glyph.Name));
        Assert.Equal(trueTypeInfo.Characters.Mappings, cffInfo.Characters.Mappings);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            Assert.Equal(
                trueTypeInfo.Glyphs[glyphId].Metrics.AdvanceWidth,
                cffInfo.Glyphs[glyphId].Metrics.AdvanceWidth);
            AssertOutlineEqual(
                new TrueTypeGlyphReader(trueType).ReadGlyph(glyphId),
                new CffGlyphReader(cff).ReadGlyph(glyphId));
        }

        AssertWoff2Header(Woff2Codec.Encode(trueType));
        AssertWoff2Header(Woff2Codec.Encode(cff));
    }

    [Fact]
    public void PreservesCompositeGlyphOutlinesThroughEditingAndWoff2()
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), glyphId: 2, componentGlyphId: 3);
        var sourceReader = new TrueTypeGlyphReader(source);
        var expected = sourceReader.ReadGlyph(3);
        var composite = sourceReader.ReadGlyph(2);
        AssertOutlineEqual(expected, composite);

        var editor = FontEditor.From(source);
        var editedTrueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var editedCff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var decodedWoff2 = Woff2Codec.Decode(Woff2Codec.Encode(source));

        AssertBoundsClose(composite, new TrueTypeGlyphReader(editedTrueType).ReadGlyph(2), 1.5);
        // CFF 的 charstring 坐标不会被按 hmtx lsb 摆放，输出已把轮廓平移 lsb - 墨迹左缘，
        // 保证两种格式的墨迹左缘都落在 lsb。
        var cffOutline = new CffGlyphReader(editedCff).ReadGlyph(2);
        var cffLsb = FontMetrics.Read(editedCff).GetGlyphMetrics(2).LeftSideBearing;
        var inkLeft = GlyphGeometry.GetBounds(composite)!.Value.XMin;
        AssertBoundsClose(composite, cffOutline, 1.5, cffLsb - inkLeft);
        AssertOutlineEqual(composite, new TrueTypeGlyphReader(decodedWoff2).ReadGlyph(2));
    }

    [Fact]
    public void PreservesNestedCompositesAndRenumbersTheirComponents()
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 3, 4);
        source = AddCompositeGlyph(source, 2, 3);
        var expected = new TrueTypeGlyphReader(source).ReadGlyph(2);
        var editor = FontEditor.From(source);
        editor.RemoveGlyph(1);

        var output = SfntFont.Read(editor.BuildTrueType().ToArray());
        var first = GlyphData(output, 1);
        var second = GlyphData(output, 2);
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(first));
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(second));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(first[12..]));
        Assert.Equal(3, BinaryPrimitives.ReadUInt16BigEndian(second[12..]));
        AssertOutlineEqual(expected, new TrueTypeGlyphReader(output).ReadGlyph(1));
        AssertGlyphDataPreserved(source, 4, output, 3);

        var maxp = output.GetTable("maxp").Span;
        var simple = GlyphData(source, 4);
        var contourCount = BinaryPrimitives.ReadInt16BigEndian(simple);
        var points = BinaryPrimitives.ReadUInt16BigEndian(simple[(10 + (contourCount - 1) * 2)..]) + 1;
        Assert.Equal(points, BinaryPrimitives.ReadUInt16BigEndian(maxp[10..]));
        Assert.Equal((int)contourCount, BinaryPrimitives.ReadUInt16BigEndian(maxp[12..]));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(maxp[28..]));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(maxp[30..]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditingOrRemovingAComponentFlattensOnlyAffectedComposites(bool remove)
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 3, 4);
        source = AddCompositeGlyph(source, 2, 3);
        source = AddCompositeGlyph(source, 5, 6);
        var expected = new TrueTypeGlyphReader(source).ReadGlyph(2);
        var editor = FontEditor.From(source);
        if (remove)
        {
            editor.RemoveGlyph(4);
        }
        else
        {
            editor.ReplaceGlyphOutline(4, Box());
        }

        var output = SfntFont.Read(editor.BuildTrueType().ToArray());
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(GlyphData(output, 2)) >= 0);
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(GlyphData(output, 3)) >= 0);
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(GlyphData(output, remove ? 4 : 5)));
        AssertOutlineEqual(expected, new TrueTypeGlyphReader(output).ReadGlyph(2));
    }

    [Fact]
    public void PreservesPointAttachedComponentsAndTheirOriginalPointOrder()
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 2, 3);
        var head = source.GetTable("head").Span;
        var loca = source.GetTable("loca").Span;
        var glyf = source.GetTable("glyf").ToArray();
        var format = BinaryPrimitives.ReadInt16BigEndian(head[50..]);
        var start = ReadGlyphOffset(loca, 2, format);
        var end = ReadGlyphOffset(loca, 3, format);
        var composite = glyf.AsSpan(start, end - start);
        Assert.True(composite.Length >= 26);
        BinaryPrimitives.WriteUInt16BigEndian(composite[10..], 0x0023);
        BinaryPrimitives.WriteUInt16BigEndian(composite[18..], 0x0001);
        BinaryPrimitives.WriteUInt16BigEndian(composite[20..], 4);
        BinaryPrimitives.WriteUInt16BigEndian(composite[22..], 0);
        BinaryPrimitives.WriteUInt16BigEndian(composite[24..], 0);
        source = source.WithTable("glyf", glyf);
        var expected = new TrueTypeGlyphReader(source).ReadGlyph(2);

        var output = FontEditor.From(source).BuildTrueType();
        var result = GlyphData(output, 2);
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(result));
        Assert.Equal(0x0001, BinaryPrimitives.ReadUInt16BigEndian(result[18..]));
        AssertGlyphDataPreserved(source, 3, output, 3);
        AssertGlyphDataPreserved(source, 4, output, 4);
        AssertOutlineEqual(expected, new TrueTypeGlyphReader(output).ReadGlyph(2));
    }

    [Fact]
    public void ComponentMetricChangesFlattenDependentsAndGenerationBudgetStillApplies()
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 2, 3);
        var reader = new TrueTypeGlyphReader(source);
        var requiredWork = 0L;
        for (var id = 0; id < reader.GlyphCount; id++)
        {
            var outline = reader.ReadGlyph(id);
            requiredWork += 1 + outline.Contours.Count + outline.Contours.Sum(contour => contour.Segments.Count);
        }

        var editor = FontEditor.From(source);
        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(requiredWork - 1));
        var metrics = FontMetrics.Read(source).GetGlyphMetrics(3);
        editor.SetGlyphMetrics(3, metrics.AdvanceWidth, metrics.LeftSideBearing);
        var preserved = editor.BuildTrueTypeWithWorkLimit(requiredWork);
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(GlyphData(preserved, 2)));

        editor.SetGlyphMetrics(3, checked((ushort)(metrics.AdvanceWidth + 1)), metrics.LeftSideBearing);
        var output = editor.BuildTrueType();
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(GlyphData(output, 2)) >= 0);
        AssertOutlineEqual(reader.ReadGlyph(2), new TrueTypeGlyphReader(output).ReadGlyph(2));
    }

    [Fact]
    public void PreservesCompositeTransformFlagsThroughWoff2()
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 2, 3);
        var format = BinaryPrimitives.ReadInt16BigEndian(source.GetTable("head").Span[50..]);
        var loca = source.GetTable("loca").Span;
        var glyf = source.GetTable("glyf").ToArray();
        var start = ReadGlyphOffset(loca, 2, format);
        var composite = glyf.AsSpan(start, ReadGlyphOffset(loca, 3, format) - start);
        BinaryPrimitives.WriteUInt16BigEndian(composite[10..], 0x1287);
        BinaryPrimitives.WriteInt16BigEndian(composite[14..], 20);
        BinaryPrimitives.WriteInt16BigEndian(composite[16..], -30);
        BinaryPrimitives.WriteInt16BigEndian(composite[18..], 8192);
        BinaryPrimitives.WriteInt16BigEndian(composite[20..], 4096);
        BinaryPrimitives.WriteInt16BigEndian(composite[22..], 0);
        BinaryPrimitives.WriteInt16BigEndian(composite[24..], 16384);
        source = source.WithTable("glyf", glyf);
        var expected = new TrueTypeGlyphReader(source).ReadGlyph(2);

        var output = FontEditor.From(source).BuildTrueType();
        var roundtrip = Woff2Codec.Decode(Woff2Codec.Encode(output));
        foreach (var font in new[] { output, roundtrip })
        {
            var result = GlyphData(font, 2);
            Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(result));
            Assert.Equal(0x1287, BinaryPrimitives.ReadUInt16BigEndian(result[10..]));
            AssertOutlineEqual(expected, new TrueTypeGlyphReader(font).ReadGlyph(2));
        }
    }

    [Theory]
    [InlineData(0x0010, false)]
    [InlineData(0x1000, true)]
    public void HandlesCompositeOverlapAndUnknownFlags(ushort flags, bool shouldReject)
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 2, 3);
        var format = BinaryPrimitives.ReadInt16BigEndian(source.GetTable("head").Span[50..]);
        var loca = source.GetTable("loca").Span;
        var glyf = source.GetTable("glyf").ToArray();
        var start = ReadGlyphOffset(loca, 2, format);
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(start + 10), (ushort)(0x0003 | flags));
        var editor = FontEditor.From(source.WithTable("glyf", glyf));

        if (shouldReject)
        {
            Assert.Contains("reserved component flags",
                Assert.Throws<NotSupportedException>(editor.BuildTrueType).Message);
        }
        else
        {
            var output = SfntFont.Read(editor.BuildTrueType().ToArray());
            Assert.Equal((ushort)(0x0003 | flags),
                BinaryPrimitives.ReadUInt16BigEndian(GlyphData(output, 2)[10..]));
        }

        Assert.NotNull(editor.BuildOpenTypeCff());
    }

    [Fact]
    public void AlignsCffUsingPreservedCompositeHeaderRatherThanRecomputedPointBounds()
    {
        var source = AddCompositeGlyph(LoadFont("base.ttf"), 2, 3);
        var format = BinaryPrimitives.ReadInt16BigEndian(source.GetTable("head").Span[50..]);
        var loca = source.GetTable("loca").Span;
        var glyf = source.GetTable("glyf").ToArray();
        var start = ReadGlyphOffset(loca, 2, format);
        var sourceMinX = BinaryPrimitives.ReadInt16BigEndian(glyf.AsSpan(start + 2));
        sourceMinX = checked((short)(sourceMinX - 37));
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 2), sourceMinX);
        source = source.WithTable("glyf", glyf);
        var editor = FontEditor.From(source);
        var trueType = editor.BuildTrueType();
        var cff = editor.BuildOpenTypeCff();
        var lsb = FontMetrics.Read(source).GetGlyphMetrics(2).LeftSideBearing;

        Assert.Equal(sourceMinX, BinaryPrimitives.ReadInt16BigEndian(GlyphData(trueType, 2)[2..]));
        AssertBoundsClose(new TrueTypeGlyphReader(source).ReadGlyph(2),
            new CffGlyphReader(cff).ReadGlyph(2), 0.05, lsb - sourceMinX);
    }

    [Fact]
    public void RejectsMalformedFontInput()
    {
        var bytes = File.ReadAllBytes(FixturePath("base.otf"));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), uint.MaxValue);

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(bytes));
    }

    private static SfntFont AddCompositeGlyph(SfntFont font, int glyphId, int componentGlyphId)
    {
        var head = font.GetTable("head").Span;
        var loca = font.GetTable("loca").Span;
        var glyf = font.GetTable("glyf").ToArray();
        var indexFormat = BinaryPrimitives.ReadInt16BigEndian(head[50..]);
        var start = ReadGlyphOffset(loca, glyphId, indexFormat);
        var end = ReadGlyphOffset(loca, glyphId + 1, indexFormat);
        var componentStart = ReadGlyphOffset(loca, componentGlyphId, indexFormat);
        var componentHeader = glyf.AsSpan(componentStart, 10);
        var composite = glyf.AsSpan(start, end - start);
        if (composite.Length < 18 || BinaryPrimitives.ReadInt16BigEndian(componentHeader) == 0)
        {
            throw new InvalidOperationException("The selected glyphs cannot form the composite acceptance case.");
        }

        composite.Clear();
        BinaryPrimitives.WriteInt16BigEndian(composite, -1);
        componentHeader[2..10].CopyTo(composite[2..10]);
        BinaryPrimitives.WriteUInt16BigEndian(composite[10..], 0x0003);
        BinaryPrimitives.WriteUInt16BigEndian(composite[12..], checked((ushort)componentGlyphId));
        BinaryPrimitives.WriteInt16BigEndian(composite[14..], 0);
        BinaryPrimitives.WriteInt16BigEndian(composite[16..], 0);
        return SfntFont.Read(font.WithTable("glyf", glyf).ToArray());
    }

    private static int ReadGlyphOffset(ReadOnlySpan<byte> loca, int glyphId, short indexFormat) =>
        indexFormat == 0
            ? checked(BinaryPrimitives.ReadUInt16BigEndian(loca[(glyphId * 2)..]) * 2)
            : checked((int)BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4)..]));

    private static ReadOnlySpan<byte> GlyphData(SfntFont font, int glyphId)
    {
        var format = BinaryPrimitives.ReadInt16BigEndian(font.GetTable("head").Span[50..]);
        var loca = font.GetTable("loca").Span;
        var start = ReadGlyphOffset(loca, glyphId, format);
        var end = ReadGlyphOffset(loca, glyphId + 1, format);
        return font.GetTable("glyf").Span[start..end];
    }

    private static void AssertGlyphDataPreserved(SfntFont source, int sourceId, SfntFont output, int outputId)
    {
        var original = GlyphData(source, sourceId);
        var result = GlyphData(output, outputId);
        var commonLength = Math.Min(original.Length, result.Length);
        Assert.True(original[..commonLength].SequenceEqual(result[..commonLength]));
        Assert.True(original[commonLength..].IndexOfAnyExcept((byte)0) < 0);
        Assert.True(result[commonLength..].IndexOfAnyExcept((byte)0) < 0);
    }

    private static void AssertOutlineEqual(GlyphOutline expected, GlyphOutline actual)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        for (var contour = 0; contour < expected.Contours.Count; contour++)
        {
            Assert.Equal(expected.Contours[contour].Start, actual.Contours[contour].Start);
            Assert.Equal(expected.Contours[contour].Segments, actual.Contours[contour].Segments);
        }
    }

    private static void AssertBoundsClose(
        GlyphOutline expected, GlyphOutline actual, double tolerance, double deltaX = 0)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        var expectedBounds = GlyphGeometry.GetBounds(expected);
        var actualBounds = GlyphGeometry.GetBounds(actual);
        Assert.NotNull(expectedBounds);
        Assert.NotNull(actualBounds);
        Assert.Equal(expectedBounds!.Value.XMin + deltaX, actualBounds!.Value.XMin, tolerance);
        Assert.Equal(expectedBounds.Value.YMin, actualBounds.Value.YMin, tolerance);
        Assert.Equal(expectedBounds.Value.XMax + deltaX, actualBounds.Value.XMax, tolerance);
        Assert.Equal(expectedBounds.Value.YMax, actualBounds.Value.YMax, tolerance);
    }

    private static void AssertWoff2Header(byte[] data) =>
        Assert.Equal(0x774F4632u, BinaryPrimitives.ReadUInt32BigEndian(data));

    private static GlyphOutline Box() =>
        new([
            new GlyphContour(new FontPoint(0, 0), [
                new LineSegment(new FontPoint(500, 0)),
                new LineSegment(new FontPoint(500, 700)),
                new LineSegment(new FontPoint(0, 700)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);

    private static SfntFont LoadFont(string name) =>
        SfntFont.Read(File.ReadAllBytes(FixturePath(name)));

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", name);
}
