using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
    [Fact]
    public void RebuildsLinearThresholdsForUnhintedTrueTypeEdits()
    {
        var source = FontEditor.Create(1000, "LTSH", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(new GlyphOutline([]), 400, 0);
        var font = WithLinearThresholds(source.BuildTrueType(), [1, 25, 50]);

        var editor = FontEditor.From(font);
        editor.RemoveGlyph(1);
        var added = editor.AddGlyph(Box(), 700, 0);
        editor.MapCharacter('A', added);
        editor.SetGlyphMetrics(1, 500, 0);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var ltsh = generated.GetTable("LTSH").ToArray();

        Assert.Equal(new byte[] { 0, 0, 0, 3, 1, 1, 1 }, ltsh);
        Assert.Equal((ushort)3, FontMetrics.Read(generated).GlyphCount);
        Assert.Equal("gid00002_1", FontInfo.Read(generated).Glyphs[added].Name);
        Assert.Equal((ushort)added, CharacterMap.Read(generated).Mappings['A']);
        Assert.True((BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("head").Span[16..]) & 0x10) != 0);
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
    }

    [Fact]
    public void RejectsUnsupportedOrMalformedLinearThresholds()
    {
        var source = FontEditor.Create(1000, "LTSH Validation", 800, -200).BuildTrueType();
        var valid = WithLinearThresholds(source, [1]);

        Assert.Throws<InvalidDataException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 0, 0 })));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 0, 0, 2, 1 })));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 1, 0, 1, 1 })));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 0, 0, 1, 1, 0 })));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("LTSH", new byte[] { 0, 0, 0, 1, 1 })));
        foreach (var tag in new[] { "cvt ", "fpgm", "prep" })
        {
            var error = Assert.Throws<NotSupportedException>(() => FontEditor.From(valid.WithTable(tag, new byte[] { 0 })));
            Assert.Contains(tag, error.Message);
        }
    }

    [Fact]
    public void RejectsLinearThresholdFontsWithGlyphInstructions()
    {
        var source = FontEditor.Create(1000, "LTSH Hints", 800, -200).BuildTrueType();
        var glyf = new byte[16];
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(10), 1);
        glyf[12] = 0x18;
        var loca = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 16);
        var font = WithLinearThresholds(source.WithTable("glyf", glyf).WithTable("loca", loca), [1]);

        var error = Assert.Throws<NotSupportedException>(() => FontEditor.From(font));
        Assert.Contains("hint instructions", error.Message);
        var dropping = font.WithTable("prep", new byte[] { 0 });
        Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(dropping, FontEditorTablePolicy.Preserve));
        var editor = FontEditor.FromWithTablePolicy(dropping, FontEditorTablePolicy.Drop);
        Assert.True(editor.HintingRemoved);
        Assert.Contains("LTSH", editor.DroppedTables);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        Assert.False(generated.TryGetTable("LTSH", out _));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("head").Span[16..]) & 0x0010);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("maxp").Span[24..]));
    }

    [Fact]
    public void KeepsLinearThresholdsWhenDropImportsUnhintedTrueType()
    {
        var source = FontEditor.Create(1000, "Drop Unhinted", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = WithLinearThresholds(source.BuildTrueType(), [1, 25]);

        var editor = FontEditor.FromWithTablePolicy(font, FontEditorTablePolicy.Drop);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        Assert.False(editor.HintingRemoved);
        Assert.DoesNotContain("LTSH", editor.DroppedTables);
        Assert.Equal(new byte[] { 0, 0, 0, 2, 1, 1 }, generated.GetTable("LTSH").ToArray());
        Assert.Equal((ushort)0x0010, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("head").Span[16..]) & 0x0010);
    }

    [Fact]
    public void DropsOnlyExplicitlySelectedOptionalTablesAndReportsThem()
    {
        var source = FontEditor.Create(1000, "Lossy Tables", 800, -200).BuildTrueType();
        var tags = new[] { "VDMX", "hdmx", "EBDT", "EBLC", "meta", "cvt ", "fpgm", "prep", "DSIG" };
        foreach (var tag in tags)
        {
            source = source.WithTable(tag, new byte[] { 0 });
        }

        Assert.Throws<NotSupportedException>(() => FontEditor.From(source));
        Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(source, FontEditorTablePolicy.Preserve));
        var editor = FontEditor.From(source, 100, 4096, 100, FontEditorTablePolicy.Drop);
        Assert.Equal(tags.Order(), editor.DroppedTables.Order());
        foreach (var output in new[] { editor.BuildTrueType(), editor.BuildOpenTypeCff() })
        {
            var reopened = SfntFont.Read(output.ToArray());
            Assert.All(editor.DroppedTables, tag => Assert.False(reopened.TryGetTable(tag, out _)));
        }
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("GPOS", new byte[] { 0 }), FontEditorTablePolicy.Drop));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.FromWithTablePolicy(source, (FontEditorTablePolicy)99));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)editor.DroppedTables).Add("GPOS"));
    }

    [Fact]
    public void PreservesSupportedKernPairsWithoutAllowingGlyphRenumberingOrCff()
    {
        var source = FontEditor.Create(1000, "Kerning", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var kern = Convert.FromHexString("00000001000000140001000100060000000000010001FFCE");
        var font = source.BuildTrueType().WithTable("kern", kern);

        Assert.Throws<NotSupportedException>(() => FontEditor.From(font));
        foreach (var policy in new[] { FontEditorTablePolicy.Preserve, FontEditorTablePolicy.Drop })
        {
            var editor = FontEditor.FromWithTablePolicy(font, policy);
            Assert.Empty(editor.DroppedTables);
            editor.AddGlyph(Box(), 600, 0);
            Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
            Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
            var output = SfntFont.Read(editor.BuildTrueType().ToArray());
            Assert.Equal(kern, output.GetTable("kern").ToArray());

            var reopenedEditor = FontEditor.FromWithTablePolicy(output, policy);
            var roundTripped = SfntFont.Read(reopenedEditor.BuildTrueType().ToArray());
            Assert.Equal(kern, roundTripped.GetTable("kern").ToArray());
        }
    }

    [Fact]
    public void RejectsUnsafeOrMalformedKernTables()
    {
        var source = FontEditor.Create(1000, "Kerning", 800, -200).BuildTrueType();
        var kern = Convert.FromHexString("00000001000000140001000100060000000000000000FFCE");
        var unsupportedFormat = kern.ToArray();
        unsupportedFormat[8] = 2;
        var invalidGlyph = kern.ToArray();
        invalidGlyph[19] = 1;
        var declaredLengthTooShort = kern.ToArray();
        declaredLengthTooShort[7] = 19;
        var truncated = kern[..^1];
        var duplicate = Convert.FromHexString("000000010000001A00010002000C0001000000000000FFCE00000000FFCE");
        Assert.Throws<NotSupportedException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", unsupportedFormat), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", invalidGlyph), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", declaredLengthTooShort), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", truncated), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", duplicate), FontEditorTablePolicy.Drop));
        var cff = FontEditor.Create(1000, "Kerning", 800, -200).BuildOpenTypeCff().WithTable("kern", kern);
        Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(cff, FontEditorTablePolicy.Preserve));
    }

    [Fact]
    public void RejectsUnpreservedFontTablesAndDeletingNotdef()
    {
        var font = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var withLayout = font.WithTable("GPOS", Array.Empty<byte>());

        Assert.Throws<InvalidDataException>(() => FontEditor.From(withLayout));
        Assert.Throws<ArgumentException>(() => CreateFont().RemoveGlyph(0));
    }

    [Theory]
    [InlineData("latin/base.ttf")]
    [InlineData("latin/base.otf")]
    public void PreservesStaticSubstitutionsWithoutChangingGlyphOrder(string fileName)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        var gsub = SyntheticGsub();
        var editor = FontEditor.From(source.WithTable("GSUB", gsub));
        editor.RenameFamily("Substitution Test");
        editor.ReplaceGlyphOutline(34, Box());
        var appendedGlyph = editor.AddGlyph(Box(), 600, 0);
        editor.MapCharacter(0x2605, appendedGlyph);

        Assert.Equal(FontMetrics.Read(source).GlyphCount, appendedGlyph);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(34));
        foreach (var output in new[] { editor.BuildTrueType(), editor.BuildOpenTypeCff() })
        {
            var reopened = SfntFont.Read(output.ToArray());
            Assert.Equal(gsub, reopened.GetTable("GSUB").ToArray());
            Assert.Equal(appendedGlyph, CharacterMap.Read(reopened).Mappings[0x2605]);
        }
    }

    [Fact]
    public void RejectsUnsupportedOrTruncatedSubstitutionTables()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(source.WithTable("GSUB", new byte[4])));
        var unsupported = Convert.FromHexString("00020000000A000C000E000000000000");
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("GSUB", unsupported)));

        var unknownLookup = SyntheticGsub();
        BinaryPrimitives.WriteUInt16BigEndian(unknownLookup.AsSpan(48), 9);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("GSUB", unknownLookup)));

        var unknownFormat = SyntheticGsub();
        BinaryPrimitives.WriteUInt16BigEndian(unknownFormat.AsSpan(56), 3);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("GSUB", unknownFormat)));

        var truncatedLookup = SyntheticGsub();
        BinaryPrimitives.WriteUInt16BigEndian(truncatedLookup.AsSpan(46), ushort.MaxValue);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(source.WithTable("GSUB", truncatedLookup)));
    }

    [Fact]
    public void AcceptsSignatureAndGridFitTablesAndDropsTheInvalidatedSignature()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var gasp = new byte[] { 0, 0, 0, 0 };
        var font = source.WithTable("gasp", gasp)
            .WithTable("DSIG", new byte[] { 0, 0, 0, 1, 0, 0, 0, 0 });

        var editor = FontEditor.From(font);
        var trueType = editor.BuildTrueType();
        var cff = editor.BuildOpenTypeCff();

        Assert.Equal(new[] { "DSIG" }, editor.DroppedTables);
        Assert.DoesNotContain("DSIG", trueType.TableTags);
        Assert.DoesNotContain("DSIG", cff.TableTags);
        Assert.Equal(gasp, trueType.GetTable("gasp").ToArray());
        Assert.Equal(gasp, cff.GetTable("gasp").ToArray());
    }

}
