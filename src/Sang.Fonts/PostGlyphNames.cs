using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts;

internal static class PostGlyphNames
{
    internal static string?[] Read(SfntFont font, int glyphCount)
    {
        if (!font.TryGetTable("post", out var memory) || memory.Length < 32)
        {
            throw new InvalidDataException("The 'post' table is missing or truncated.");
        }

        return Read(memory.Span, glyphCount);
    }

    internal static string?[] Read(ReadOnlySpan<byte> data, int glyphCount)
    {
        if (data.Length < 32)
        {
            throw new InvalidDataException("The 'post' table is missing or truncated.");
        }

        var format = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (format == 0x00010000)
        {
            if (glyphCount > StandardGlyphNames.Post.Length)
            {
                throw new InvalidDataException("The 'post' format 1 table has too few standard names.");
            }

            return EnsureUnique(StandardGlyphNames.Post[..glyphCount]);
        }

        if (format == 0x00020000)
        {
            return ReadFormat2(data, glyphCount);
        }

        if (format == 0x00025000)
        {
            return ReadFormat25(data, glyphCount);
        }

        if (format == 0x00030000)
        {
            return new string?[glyphCount];
        }

        throw new NotSupportedException($"The 'post' format 0x{format:X8} is not supported.");
    }

    private static string?[] ReadFormat2(ReadOnlySpan<byte> data, int glyphCount)
    {
        Ensure(data, 32, 2);
        var nameCount = BinaryPrimitives.ReadUInt16BigEndian(data[32..]);
        if (nameCount != glyphCount)
        {
            throw new InvalidDataException("The 'post' format 2 glyph count does not match 'maxp'.");
        }

        var indicesEnd = 34 + glyphCount * 2;
        Ensure(data, 34, glyphCount * 2);
        var indices = new ushort[glyphCount];
        var customNameCount = 0;
        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            var nameIndex = BinaryPrimitives.ReadUInt16BigEndian(data[(34 + glyphId * 2)..]);
            indices[glyphId] = nameIndex;
            if (nameIndex >= StandardGlyphNames.Post.Length)
            {
                customNameCount = Math.Max(customNameCount, nameIndex - StandardGlyphNames.Post.Length + 1);
            }
        }

        var customNames = new string[customNameCount];
        var position = indicesEnd;
        for (var index = 0; index < customNames.Length; index++)
        {
            Ensure(data, position, 1);
            var length = data[position++];
            Ensure(data, position, length);
            if (data.Slice(position, length).ContainsAnyExceptInRange((byte)0, (byte)0x7f))
            {
                throw new InvalidDataException("A 'post' glyph name is not ASCII.");
            }

            customNames[index] = Encoding.ASCII.GetString(data.Slice(position, length));
            position += length;
        }

        var names = new string?[glyphCount];
        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            var nameIndex = indices[glyphId];
            names[glyphId] = nameIndex < StandardGlyphNames.Post.Length
                ? StandardGlyphNames.Post[nameIndex]
                : customNames[nameIndex - StandardGlyphNames.Post.Length];
        }

        return EnsureUnique(names);
    }

    private static string?[] ReadFormat25(ReadOnlySpan<byte> data, int glyphCount)
    {
        Ensure(data, 32, 2 + glyphCount);
        var nameCount = BinaryPrimitives.ReadUInt16BigEndian(data[32..]);
        if (nameCount != glyphCount)
        {
            throw new InvalidDataException("The 'post' format 2.5 glyph count does not match 'maxp'.");
        }

        var names = new string?[glyphCount];
        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            var nameIndex = glyphId + (sbyte)data[34 + glyphId];
            if ((uint)nameIndex >= StandardGlyphNames.Post.Length)
            {
                throw new InvalidDataException("A 'post' format 2.5 name index is outside the standard names.");
            }

            names[glyphId] = StandardGlyphNames.Post[nameIndex];
        }

        return EnsureUnique(names);
    }

    private static string?[] EnsureUnique(string?[] names)
    {
        var reservedNames = names.Where(name => name is not null).ToHashSet(StringComparer.Ordinal);
        var assignedNames = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var glyphId = 0; glyphId < names.Length; glyphId++)
        {
            var name = names[glyphId];
            if (name is null)
            {
                continue;
            }

            if (name.Length == 0)
            {
                name = $"glyph{glyphId:D5}";
            }

            if (assignedNames.TryGetValue(name, out var suffix))
            {
                while (reservedNames.Contains($"{name}.{suffix}"))
                {
                    suffix++;
                }

                assignedNames[name] = suffix + 1;
                name = $"{name}.{suffix}";
            }

            assignedNames[name] = 1;
            names[glyphId] = name;
        }

        return names;
    }

    private static void Ensure(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset > data.Length || length > data.Length - offset)
        {
            throw new InvalidDataException("The 'post' glyph names are truncated.");
        }
    }
}
