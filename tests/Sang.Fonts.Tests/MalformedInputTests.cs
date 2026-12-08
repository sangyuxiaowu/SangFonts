namespace Sang.Fonts.Tests;

public sealed class MalformedInputTests
{
    [Fact]
    public void RandomContainerInputsOnlyProduceClassifiedErrors()
    {
        var random = new Random(0x5F17);
        for (var index = 0; index < 5000; index++)
        {
            var data = new byte[random.Next(257)];
            random.NextBytes(data);
            AssertClassified(() => SfntFont.Read(data), index);
            AssertClassified(() => SfntFont.ReadCollection(data), index);
            AssertClassified(() => Woff1Codec.Decode(data), index);
            AssertClassified(() => Woff2Codec.Decode(data), index);
        }
    }

    [Fact]
    public void MutatedCharacterMapsOnlyProduceClassifiedErrors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf");
        var font = SfntFont.Read(File.ReadAllBytes(path));
        var original = font.GetTable("cmap").ToArray();
        var random = new Random(0xC4A9);
        for (var index = 0; index < 5000; index++)
        {
            var mutated = original.ToArray();
            for (var change = 0; change < 4; change++)
            {
                mutated[random.Next(mutated.Length)] = (byte)random.Next(256);
            }

            var candidate = font.WithTable("cmap", mutated);
            AssertClassified(() => CharacterMap.Read(candidate), index);
        }
    }

    [Theory]
    [InlineData("head")]
    [InlineData("hhea")]
    [InlineData("hmtx")]
    [InlineData("maxp")]
    [InlineData("name")]
    [InlineData("OS/2")]
    [InlineData("post")]
    [InlineData("loca")]
    [InlineData("glyf")]
    public void MutatedTrueTypeTablesOnlyProduceClassifiedErrors(string tag)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf");
        var font = SfntFont.Read(File.ReadAllBytes(path));
        var original = font.GetTable(tag).ToArray();
        var random = new Random(0x711F);
        for (var index = 0; index < 500; index++)
        {
            var mutated = original.ToArray();
            for (var change = 0; change < 4; change++)
            {
                mutated[random.Next(mutated.Length)] = (byte)random.Next(256);
            }

            var candidate = font.WithTable(tag, mutated);
            AssertClassified(() =>
            {
                _ = FontInfo.Read(candidate);
                var reader = new TrueTypeGlyphReader(candidate);
                if (reader.GlyphCount > 2)
                {
                    _ = reader.ReadGlyph(2);
                }
            }, index);
        }
    }

    [Fact]
    public void MutatedCffTablesOnlyProduceClassifiedErrors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.otf");
        var font = SfntFont.Read(File.ReadAllBytes(path));
        var original = font.GetTable("CFF ").ToArray();
        var random = new Random(0xCFF1);
        for (var index = 0; index < 1000; index++)
        {
            var mutated = original.ToArray();
            for (var change = 0; change < 4; change++)
            {
                mutated[random.Next(mutated.Length)] = (byte)random.Next(256);
            }

            var candidate = font.WithTable("CFF ", mutated);
            AssertClassified(() =>
            {
                _ = FontInfo.Read(candidate);
                _ = new CffGlyphReader(candidate).ReadGlyph(2);
            }, index);
        }
    }

    private static void AssertClassified(Action action, int index)
    {
        var error = Record.Exception(action);
        Assert.True(error is null or InvalidDataException or NotSupportedException,
            $"Input {index} produced {error}");
    }
}
