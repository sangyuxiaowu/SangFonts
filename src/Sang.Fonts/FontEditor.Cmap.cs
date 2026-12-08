namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private byte[] BuildCmap()
    {
        var mappings = _characterMappings.OrderBy(pair => pair.Key).ToArray();
        var format12 = BuildFormat12(mappings);
        var format4 = BuildFormat4(mappings);
        var recordCount = format4 is null ? 2 : 4;
        var format12Offset = 4 + recordCount * 8;
        var format4Offset = format12Offset + format12.Length;
        var data = new byte[format4Offset + (format4?.Length ?? 0)];
        WriteU16(data, 0, 0);
        WriteU16(data, 2, checked((ushort)recordCount));
        if (format4 is { } bmp)
        {
            WriteCmapRecord(data, 4, 0, 3, format4Offset);
            WriteCmapRecord(data, 12, 3, 1, format4Offset);
            bmp.CopyTo(data, format4Offset);
        }

        WriteCmapRecord(data, 4 + (format4 is null ? 0 : 16), 0, 4, format12Offset);
        WriteCmapRecord(data, 12 + (format4 is null ? 0 : 16), 3, 10, format12Offset);
        format12.CopyTo(data, format12Offset);
        return data;
    }

    private static byte[] BuildFormat12(KeyValuePair<int, int>[] mappings)
    {
        var groups = new List<(uint Start, uint End, uint Glyph)>();
        foreach (var (codePoint, glyphId) in mappings)
        {
            if (groups.Count > 0)
            {
                var previous = groups[^1];
                if ((uint)codePoint == previous.End + 1 &&
                    (uint)glyphId == previous.Glyph + codePoint - previous.Start)
                {
                    groups[^1] = (previous.Start, (uint)codePoint, previous.Glyph);
                    continue;
                }
            }

            groups.Add(((uint)codePoint, (uint)codePoint, (uint)glyphId));
        }

        var data = new byte[checked(16 + groups.Count * 12)];
        WriteU16(data, 0, 12);
        WriteU32(data, 4, (uint)data.Length);
        WriteU32(data, 12, (uint)groups.Count);
        for (var index = 0; index < groups.Count; index++)
        {
            var offset = 16 + index * 12;
            WriteU32(data, offset, groups[index].Start);
            WriteU32(data, offset + 4, groups[index].End);
            WriteU32(data, offset + 8, groups[index].Glyph);
        }

        return data;
    }

    private static byte[]? BuildFormat4(KeyValuePair<int, int>[] mappings)
    {
        var segments = new List<(ushort Start, ushort End, ushort Delta)>();
        foreach (var (codePoint, glyphId) in mappings)
        {
            if (codePoint >= 0xFFFF)
            {
                continue;
            }

            var delta = unchecked((ushort)(glyphId - codePoint));
            if (segments.Count > 0 && codePoint == segments[^1].End + 1 && delta == segments[^1].Delta)
            {
                segments[^1] = (segments[^1].Start, (ushort)codePoint, delta);
            }
            else
            {
                segments.Add(((ushort)codePoint, (ushort)codePoint, delta));
            }
        }

        segments.Add((0xFFFF, 0xFFFF, 1));
        var segmentCount = segments.Count;
        var length = 16 + segmentCount * 8;
        if (length > ushort.MaxValue)
        {
            return null;
        }

        var data = new byte[length];
        WriteU16(data, 0, 4);
        WriteU16(data, 2, (ushort)length);
        WriteU16(data, 6, checked((ushort)(segmentCount * 2)));
        var power = 1;
        while (power * 2 <= segmentCount)
        {
            power *= 2;
        }

        WriteU16(data, 8, checked((ushort)(power * 2)));
        WriteU16(data, 10, checked((ushort)Math.Log2(power)));
        WriteU16(data, 12, checked((ushort)(segmentCount * 2 - power * 2)));
        var ends = 14;
        var starts = ends + segmentCount * 2 + 2;
        var deltas = starts + segmentCount * 2;
        var offsets = deltas + segmentCount * 2;
        for (var index = 0; index < segmentCount; index++)
        {
            WriteU16(data, ends + index * 2, segments[index].End);
            WriteU16(data, starts + index * 2, segments[index].Start);
            WriteU16(data, deltas + index * 2, segments[index].Delta);
        }

        return data;
    }

    private static void WriteCmapRecord(
        Span<byte> data, int offset, ushort platform, ushort encoding, int subtableOffset)
    {
        WriteU16(data, offset, platform);
        WriteU16(data, offset + 2, encoding);
        WriteU32(data, offset + 4, (uint)subtableOffset);
    }
}
