using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    public void BoundsAggregateOutlineWorkAcrossGlyphs(bool trueType, int requiredWork)
    {
        var source = FontEditor.Create(1000, "Work Budget", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = trueType ? source.BuildTrueType() : source.BuildOpenTypeCff();

        Assert.Equal(2, FontEditor.From(font, requiredWork).GlyphCount);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font, requiredWork - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.From(font, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.From(font, default));
    }

    [Fact]
    public void AggregateOutlineWorkIncludesTrueTypePoints()
    {
        var source = FontEditor.Create(1000, "Point Budget", 800, -200);
        source.AddGlyph(Box(), 600, 0);

        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.BuildTrueType(), 2));
    }

    [Fact]
    public void NameResourceLimitFlowsThroughFontInfoAndEditor()
    {
        var font = FontEditor.Create(1000, "Limits", 800, -200).BuildTrueType();
        Assert.Throws<NotSupportedException>(() => FontInfo.Read(font, 1));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font, 100, 1));
        Assert.Single(FontInfo.Read(font, 4096).Glyphs);
        Assert.Equal(1, FontEditor.From(font, 100, 4096).GlyphCount);
    }

    [Fact]
    public void ImportsCffUsingOneTableSnapshot()
    {
        var source = FontEditor.Create(1000, "Snapshot", 800, -200).BuildOpenTypeCff();
        var original = source.GetTable("CFF ");
        var padded = new byte[original.Length + 2 * 1024 * 1024];
        original.Span.CopyTo(padded);
        var font = source.WithTable("CFF ", padded);
        _ = FontEditor.From(font);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var editor = FontEditor.From(font);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(1, editor.GlyphCount);
        Assert.True(allocated < padded.Length + 512 * 1024,
            $"Import allocated {allocated} bytes for a {padded.Length}-byte CFF table.");
    }

    [Fact]
    public void PreservesDegenerateSinglePointContours()
    {
        var source = FontEditor.Create(1000, "Degenerate Contour", 800, -200).BuildTrueType();
        var glyf = new byte[17];
        BinaryPrimitives.WriteInt16BigEndian(glyf, 1);
        for (var index = 0; index < 4; index++)
        {
            BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(2 + index * 2), 100);
        }

        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(10), 0);
        glyf[14] = 0x37;
        glyf[15] = 100;
        glyf[16] = 100;
        var loca = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 17);
        var font = source.WithTable("glyf", glyf).WithTable("loca", loca);

        var contour = Assert.Single(new TrueTypeGlyphReader(font).ReadGlyph(0).Contours);
        Assert.Empty(contour.Segments);
        Assert.Equal(100, contour.Start.X);
        Assert.Equal(100, contour.Start.Y);

        var generated = FontEditor.From(font).BuildTrueType();
        var reread = Assert.Single(new TrueTypeGlyphReader(generated).ReadGlyph(0).Contours);
        Assert.Empty(reread.Segments);
        Assert.Equal(100, reread.Start.X);
    }

    [Fact]
    public void ReportsHintingOnlyForNonEmptyCompositeInstructionBlocks()
    {
        Assert.Throws<NotSupportedException>(() => FontEditor.From(CompositeWithInstructions(3)));
        Assert.True(FontEditor.FromWithTablePolicy(CompositeWithInstructions(3), FontEditorTablePolicy.Drop).HintingRemoved);

        Assert.False(FontEditor.From(CompositeWithInstructions(0)).HintingRemoved);
    }

    [Fact]
    public void RemovesInstructionsFromPreservedCompositeAndItsSimpleComponent()
    {
        var source = CompositeWithInstructions(3);
        var originalGlyf = source.GetTable("glyf").ToArray();
        var glyf = new byte[originalGlyf.Length + 2];
        originalGlyf.AsSpan(0, 14).CopyTo(glyf);
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(12), 2);
        glyf[14] = 0x4B;
        glyf[15] = 0x21;
        originalGlyf.AsSpan(14).CopyTo(glyf.AsSpan(16));
        var loca = source.GetTable("loca").ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), 17);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(12), (uint)glyf.Length);
        source = source.WithTable("glyf", glyf).WithTable("loca", loca);

        var editor = FontEditor.FromWithTablePolicy(source, FontEditorTablePolicy.Drop);
        var output = SfntFont.Read(editor.BuildTrueType().ToArray());
        var outputLoca = output.GetTable("loca").Span;
        var outputGlyf = output.GetTable("glyf").Span;
        var simpleOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(outputLoca[4..]);
        var compositeOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(outputLoca[8..]);
        var compositeEnd = (int)BinaryPrimitives.ReadUInt32BigEndian(outputLoca[12..]);
        var composite = outputGlyf[compositeOffset..compositeEnd];
        Assert.True(editor.HintingRemoved);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(outputGlyf[(simpleOffset + 12)..]));
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(composite));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(composite[10..]) & 0x0100);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(composite[16..]) & 0x0100);
        Assert.True(composite[22..].IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(2, new TrueTypeGlyphReader(output).ReadGlyph(2).Contours.Count);
    }

    [Fact]
    public void LonePointContourStillEnforcesPointLimit()
    {
        var editor = FontEditor.Create(1000, "Point Limit", 800, -200);
        var segments = Enumerable.Range(0, ushort.MaxValue)
            .Select(_ => (OutlineSegment)new LineSegment(new FontPoint(0, 0)))
            .ToList();
        editor.AddGlyph(
            new GlyphOutline([
                new GlyphContour(new FontPoint(0, 0), segments),
                new GlyphContour(new FontPoint(5, 5), [])
            ]),
            600, 0);

        var error = Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        Assert.Contains("point limit", error.Message);
    }

    [Fact]
    public void RejectsOversizedTrueTypeGlyphBeforeAllocatingAllPoints()
    {
        var editor = FontEditor.Create(1000, "Point Budget", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 1_000_000);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("point limit", error.Message);
        Assert.True(allocated < 3 * 1024 * 1024, $"Rejection allocated {allocated} bytes.");
    }

    [Fact]
    public void RejectsOutOfRangeCubicBeforeAllocatingAllConvertedSegments()
    {
        var editor = FontEditor.Create(1000, "Cubic Budget", 800, -200);
        var curve = new CubicSegment(
            new FontPoint(100_000_000_000_000, 0), new FontPoint(-100_000_000_000_000, 0),
            new FontPoint(0, 0));
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), [curve])]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<InvalidOperationException>(editor.BuildTrueType);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("coordinate", error.Message);
        Assert.True(allocated < 2 * 1024 * 1024, $"Rejection allocated {allocated} bytes.");
    }

    [Theory]
    [InlineData(65534, true)]
    [InlineData(65535, false)]
    public void EnforcesTrueTypePointLimitAtTheBoundary(int segmentCount, bool supported)
    {
        var editor = FontEditor.Create(1000, "Point Boundary", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), segmentCount);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        if (supported)
        {
            Assert.Equal(2, FontMetrics.Read(editor.BuildTrueType()).GlyphCount);
        }
        else
        {
            Assert.Contains("point limit", Assert.Throws<InvalidOperationException>(editor.BuildTrueType).Message);
        }
    }

    [Fact]
    public void BuildsLargeTrueTypeGlyphWithoutCopyingEncodedPointArrays()
    {
        var editor = FontEditor.Create(1000, "Point Copy Budget", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 65_534);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var font = editor.BuildTrueType();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(2, FontMetrics.Read(font).GlyphCount);
        Assert.Equal(ushort.MaxValue, BinaryPrimitives.ReadUInt16BigEndian(font.GetTable("maxp").Span[6..]));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(font.GetTable("maxp").Span[8..]));
        Assert.True(allocated < 5 * 1024 * 1024 / 2, $"TrueType generation allocated {allocated} bytes.");
    }

    [Theory]
    [InlineData(32767, true)]
    [InlineData(32768, false)]
    public void EnforcesTrueTypeContourLimitAtTheBoundary(int contourCount, bool supported)
    {
        var editor = FontEditor.Create(1000, "Contour Boundary", 800, -200);
        var contour = new GlyphContour(new FontPoint(0, 0), []);
        editor.AddGlyph(new GlyphOutline(Enumerable.Repeat(contour, contourCount)), 600, 0);

        if (supported)
        {
            Assert.Equal(2, FontMetrics.Read(editor.BuildTrueType()).GlyphCount);
        }
        else
        {
            Assert.Contains("contour limit", Assert.Throws<InvalidOperationException>(editor.BuildTrueType).Message);
        }
    }

    [Fact]
    public void BuildsLargeCffWithoutAllocatingTrueTypePointArray()
    {
        var editor = FontEditor.Create(1000, "Cff Point Budget", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 1_000_000);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var cff = editor.BuildOpenTypeCff();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(GlyphOutlineKind.Cff, cff.OutlineKind);
        Assert.True(allocated < 32 * 1024 * 1024, $"CFF generation allocated {allocated} bytes.");
    }

    [Fact]
    public void LimitsAggregateGenerationWorkWithoutChangingUnboundedOutput()
    {
        var editor = FontEditor.Create(1000, "Generation Budget", 800, -200);
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new LineSegment(new FontPoint(100, 0)),
            new LineSegment(new FontPoint(100, 100)),
            new LineSegment(new FontPoint(0, 0))
        ]);
        editor.AddGlyph(new GlyphOutline([contour]), 600, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => editor.BuildTrueTypeWithWorkLimit(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.BuildOpenTypeCffWithWorkLimit(-1));
        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(5));
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCffWithWorkLimit(5));
        Assert.Equal(editor.BuildTrueType().ToArray(), editor.BuildTrueTypeWithWorkLimit(6).ToArray());
        Assert.Equal(editor.BuildOpenTypeCff().ToArray(), editor.BuildOpenTypeCffWithWorkLimit(6).ToArray());
    }

    [Fact]
    public void GenerationWorkIncludesConvertedQuadratics()
    {
        var editor = FontEditor.Create(1000, "Cubic Generation Budget", 800, -200);
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new CubicSegment(new FontPoint(1, 0), new FontPoint(2, 0), new FontPoint(3, 0))
        ]);
        editor.AddGlyph(new GlyphOutline([contour]), 600, 0);

        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(4));
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCffWithWorkLimit(4));
        Assert.Equal(editor.BuildTrueType().ToArray(), editor.BuildTrueTypeWithWorkLimit(5).ToArray());
        Assert.Equal(editor.BuildOpenTypeCff().ToArray(), editor.BuildOpenTypeCffWithWorkLimit(5).ToArray());
    }

    [Fact]
    public void GenerationWorkRejectsLargeOutlinesBeforeEncoding()
    {
        var editor = FontEditor.Create(1000, "Generation Limit", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 1_000_000);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(100));
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCffWithWorkLimit(100));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 256 * 1024, $"Rejection allocated {allocated} bytes.");
    }

    [Fact]
    public void GenerationWorkDoesNotChargeUnusedCffSourceConversion()
    {
        var editor = FontEditor.Create(1000, "Cff Source Budget", 800, -200);
        editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new CubicSegment(new FontPoint(1, 0), new FontPoint(2, 0), new FontPoint(3, 0))
            ])
        ]), 600, 0);
        var source = editor.BuildOpenTypeCff();
        var sourceOutline = new CffGlyphReader(source).ReadGlyph(1);
        var budget = 2L + sourceOutline.Contours.Count +
            sourceOutline.Contours.Sum(contour => contour.Segments.Count);
        var imported = FontEditor.From(source);

        Assert.Equal(imported.BuildOpenTypeCff().ToArray(), imported.BuildOpenTypeCffWithWorkLimit(budget).ToArray());
    }

    [Fact]
    public void CffCoordinatesDoNotAccumulateRelativeRoundingError()
    {
        const int segmentCount = 10_000;
        var editor = FontEditor.Create(1000, "Cff Precision", 800, -200);
        var segments = Enumerable.Range(1, segmentCount)
            .Select(index => new LineSegment(new FontPoint(index * 0.00001, -index * 0.00001)));
        var glyph = editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var outline = new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph);
        var end = Assert.Single(outline.Contours).Segments[segmentCount - 1].End;
        Assert.True(Math.Abs(end.X - 0.1) <= 1.0 / 65536, $"X coordinate drifted to {end.X}.");
        Assert.True(Math.Abs(end.Y + 0.1) <= 1.0 / 65536, $"Y coordinate drifted to {end.Y}.");
    }

    [Fact]
    public void CffQuantizesCurveControlsAndSubsequentContourPositions()
    {
        var editor = FontEditor.Create(1000, "Cff Curves", 800, -200);
        var start = new FontPoint(0.00001, -0.00001);
        var control1 = new FontPoint(0.123456, -0.123456);
        var control2 = new FontPoint(0.234567, -0.234567);
        var end = new FontPoint(0.345678, -0.345678);
        var quadraticControl = new FontPoint(0.456789, -0.456789);
        var quadraticEnd = new FontPoint(0.567891, -0.567891);
        var nextStart = new FontPoint(0.678912, -0.678912);
        var glyph = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new LineSegment(start),
                new CubicSegment(control1, control2, end),
                new QuadraticSegment(quadraticControl, quadraticEnd)
            ]),
            new GlyphContour(nextStart, [new LineSegment(new FontPoint(0.789123, -0.789123))])
        ]), 600, 0);

        var contours = new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph).Contours;
        var cubic = Assert.IsType<CubicSegment>(contours[0].Segments[1]);
        var quadratic = Assert.IsType<CubicSegment>(contours[0].Segments[2]);
        AssertPointNear(control1, cubic.Control1);
        AssertPointNear(control2, cubic.Control2);
        AssertPointNear(end, cubic.End);
        AssertPointNear(new FontPoint(
            end.X + 2 * (quadraticControl.X - end.X) / 3,
            end.Y + 2 * (quadraticControl.Y - end.Y) / 3), quadratic.Control1);
        AssertPointNear(new FontPoint(
            quadraticEnd.X + 2 * (quadraticControl.X - quadraticEnd.X) / 3,
            quadraticEnd.Y + 2 * (quadraticControl.Y - quadraticEnd.Y) / 3), quadratic.Control2);
        AssertPointNear(quadraticEnd, quadratic.End);
        AssertPointNear(nextStart, contours[1].Start);

        static void AssertPointNear(FontPoint expected, FontPoint actual)
        {
            Assert.True(Math.Abs(expected.X - actual.X) <= 1.0 / 65536);
            Assert.True(Math.Abs(expected.Y - actual.Y) <= 1.0 / 65536);
        }
    }

    [Theory]
    [InlineData(-32768.000001, true)]
    [InlineData(-32768.00002, false)]
    public void CffChecksQuantizedCoordinateDeltasAgainstType2Range(double endX, bool supported)
    {
        var editor = FontEditor.Create(1000, "Cff Range", 800, -200);
        var glyph = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new LineSegment(new FontPoint(0.000007, 0)),
                new LineSegment(new FontPoint(endX, 0))
            ])
        ]), 600, short.MinValue);

        if (supported)
        {
            var outline = new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph);
            Assert.Equal(-32768, Assert.Single(outline.Contours).Segments[1].End.X);
        }
        else
        {
            Assert.Contains("16.16 range",
                Assert.Throws<InvalidOperationException>(editor.BuildOpenTypeCff).Message);
        }
    }

    private static SfntFont CompositeWithInstructions(ushort instructionLength)
    {
        var source = FontEditor.Create(1000, "Composite Hints", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = source.BuildTrueType();
        var simple = new byte[15];
        BinaryPrimitives.WriteInt16BigEndian(simple, 1);
        BinaryPrimitives.WriteUInt16BigEndian(simple.AsSpan(10), 0);
        simple[14] = 0x31;

        // glyph 2 是复合字形：首个组件声明 WE_HAVE_INSTRUCTIONS，末个组件不声明。
        var composite = new byte[10 + 6 + 6 + 2 + instructionLength];
        BinaryPrimitives.WriteInt16BigEndian(composite, -1);
        var position = 10;
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position), 0x0122);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position + 2), 1);
        position += 6;
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position), 0x0002);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position + 2), 1);
        position += 6;
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position), instructionLength);
        if (instructionLength > 0)
        {
            composite[position + 2] = 0x4B;
        }

        var glyf = new byte[simple.Length + composite.Length];
        simple.CopyTo(glyf, 0);
        composite.CopyTo(glyf, simple.Length);
        var loca = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), (uint)simple.Length);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(12), (uint)glyf.Length);
        return font.WithTable("glyf", glyf).WithTable("loca", loca);
    }

    private static SfntFont WithLinearThresholds(SfntFont font, byte[] thresholds)
    {
        var head = font.GetTable("head").ToArray();
        var flags = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(16));
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), (ushort)(flags | 0x10));
        var table = new byte[4 + thresholds.Length];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), (ushort)thresholds.Length);
        thresholds.CopyTo(table, 4);
        return font.WithTable("head", head).WithTable("LTSH", table);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CharacterMappingLimitAppliesBeforeImportExpansion(bool trueType)
    {
        var source = FontEditor.Create(1000, "Mapping Budget", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var original = trueType ? source.BuildTrueType() : source.BuildOpenTypeCff();
        var font = original.WithTable("cmap", ConstantCmap(0xD7FE, 0xE001, 1));

        var info = FontInfo.Read(font, 4096, 4);
        Assert.Equal(new[] { 0xD7FE, 0xD7FF, 0xE000, 0xE001 }, info.Glyphs[1].CodePoints);
        Assert.Equal(4, FontInfo.Read(font).Characters.Mappings.Count);
        Assert.Throws<NotSupportedException>(() => FontInfo.Read(font, 4096, 3));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font, 100, 4096, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontInfo.Read(font, 4096, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.From(font, 100, 4096, -1));

        var editor = FontEditor.From(font, 100, 4096, 4);
        Assert.Equal(4, editor.CharacterMappings.Count);
        editor.MapCharacter('A', 1);
        Assert.Equal(5, editor.CharacterMappings.Count);

        var empty = original.WithTable("cmap", ConstantCmap(0x41, 0x41, 0));
        Assert.Empty(FontInfo.Read(empty, 4096, 0).Characters.Mappings);
        Assert.Empty(FontEditor.From(empty, 100, 4096, 0).CharacterMappings);
    }

    [Fact]
    public void RejectsFullUnicodeFormat13BeforeAllocatingExpandedMappings()
    {
        var source = FontEditor.Create(1000, "Large Mapping Budget", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = source.BuildTrueType().WithTable("cmap", ConstantCmap(0, 0x10FFFF, 1));
        Assert.Equal(1_112_064, CharacterMap.Read(font).Mappings.Count);

        Assert.Throws<NotSupportedException>(() => FontInfo.Read(font, 4096, 1000));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<NotSupportedException>(() => FontEditor.From(font, 100, 4096, 1000));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Contains("character mapping limit", error.Message);
        Assert.True(allocated < 128 * 1024, $"Rejecting the cmap allocated {allocated} bytes.");
    }

}
