using System.Buffers.Binary;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private static HashSet<int>? ValidateStaticGdef(
        ReadOnlySpan<byte> table,
        int glyphCount,
        out int? markGlyphSetCount,
        out HashSet<int> attachmentProtectedGlyphs,
        out List<(int GlyphId, int PointIndex)> pointIndexReferences)
    {
        markGlyphSetCount = null;
        attachmentProtectedGlyphs = [];
        pointIndexReferences = [];
        if (table.Length < 12)
        {
            throw new InvalidDataException("The GDEF header is truncated.");
        }

        var version = BinaryPrimitives.ReadUInt32BigEndian(table);
        if (version is not (0x00010000 or 0x00010002))
        {
            throw new NotSupportedException("Only static GDEF versions 1.0 and 1.2 can be preserved.");
        }

        var headerSize = version == 0x00010002 ? 14 : 12;
        if (table.Length < headerSize)
        {
            throw new InvalidDataException("The GDEF header is truncated.");
        }

        var glyphClasses = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var attachments = BinaryPrimitives.ReadUInt16BigEndian(table[6..]);
        var markClasses = BinaryPrimitives.ReadUInt16BigEndian(table[10..]);
        var ligatures = BinaryPrimitives.ReadUInt16BigEndian(table[8..]);
        var markSets = headerSize == 14 ? BinaryPrimitives.ReadUInt16BigEndian(table[12..]) : 0;
        if (glyphClasses != 0 && glyphClasses < headerSize ||
            attachments != 0 && attachments < headerSize ||
            markClasses != 0 && markClasses < headerSize ||
            ligatures != 0 && ligatures < headerSize ||
            markSets != 0 && markSets < headerSize)
        {
            throw new InvalidDataException("A GDEF subtable offset is invalid.");
        }

        var work = 1_000_000;
        var protectedGlyphs = new HashSet<int>();
        ValidateGdefClassDefinition(table, glyphClasses, glyphCount, 4);
        ValidateGdefClassDefinition(table, markClasses, glyphCount, 255);
        if (markSets != 0)
        {
            markGlyphSetCount = ValidateGdefMarkSets(table, markSets, glyphCount, ref work);
        }

        if (attachments != 0)
        {
            ValidateGdefAttachList(
                table, attachments, glyphCount, ref work,
                attachmentProtectedGlyphs, pointIndexReferences);
        }

        if (ligatures == 0)
        {
            return protectedGlyphs;
        }

        var coverageOffset = ReadGposU16(table, ligatures);
        var ligatureCount = ReadGposU16(table, ligatures + 2L);
        if (coverageOffset == 0)
        {
            throw new InvalidDataException("The GDEF ligature caret coverage offset is invalid.");
        }

        var glyphs = new List<int>();
        ValidateGposCoverage(table, ligatures + (long)coverageOffset, glyphCount, ref work, glyphs);
        if (glyphs.Count != ligatureCount)
        {
            throw new InvalidDataException("The GDEF ligature caret coverage count is invalid.");
        }

        RequireGposRange(table, ligatures + 4L, ligatureCount * 2L);
        ConsumeGposWork(ref work, ligatureCount);
        for (var index = 0; index < ligatureCount; index++)
        {
            var relative = ReadGposU16(table, ligatures + 4L + index * 2L);
            if (relative == 0)
            {
                throw new InvalidDataException("A GDEF ligature glyph offset is invalid.");
            }

            var glyph = ligatures + (long)relative;
            var caretCount = ReadGposU16(table, glyph);
            RequireGposRange(table, glyph + 2, caretCount * 2L);
            ConsumeGposWork(ref work, caretCount);
            for (var caret = 0; caret < caretCount; caret++)
            {
                var caretOffset = ReadGposU16(table, glyph + 2 + caret * 2L);
                if (caretOffset == 0)
                {
                    throw new InvalidDataException("A GDEF ligature caret offset is invalid.");
                }

                var value = glyph + caretOffset;
                var format = ReadGposU16(table, value);
                if (format is not (1 or 3))
                {
                    throw new NotSupportedException("The GDEF ligature caret format cannot be preserved.");
                }

                _ = ReadGposU16(table, value + 2);
                if (format == 3)
                {
                    var deviceOffset = ReadGposU16(table, value + 4);
                    if (deviceOffset == 0)
                    {
                        throw new InvalidDataException("A GDEF caret device offset is invalid.");
                    }

                    ValidateLayoutDevice(table, value + deviceOffset);
                }
            }

            if (caretCount != 0)
            {
                protectedGlyphs.Add(glyphs[index]);
            }
        }

        return protectedGlyphs;
    }

    private static void ValidateGdefAttachList(
        ReadOnlySpan<byte> table,
        int offset,
        int glyphCount,
        ref int work,
        HashSet<int> protectedGlyphs,
        List<(int GlyphId, int PointIndex)> pointIndexReferences)
    {
        var coverageOffset = ReadGposU16(table, offset);
        var attachCount = ReadGposU16(table, offset + 2L);
        if (coverageOffset == 0)
        {
            throw new InvalidDataException("The GDEF attachment coverage offset is invalid.");
        }

        var attachHeaderSize = 4L + attachCount * 2L;
        if (coverageOffset < attachHeaderSize)
        {
            throw new InvalidDataException("The GDEF attachment coverage overlaps its header.");
        }

        var glyphs = new List<int>();
        var coverageCount = ValidateGposCoverage(
            table, offset + coverageOffset, glyphCount, ref work, glyphs);
        if (coverageCount != attachCount)
        {
            throw new InvalidDataException("The GDEF attachment coverage count is invalid.");
        }

        RequireGposRange(table, offset + 4L, attachCount * 2L);
        ConsumeGposWork(ref work, attachCount);
        for (var index = 0; index < attachCount; index++)
        {
            var relative = ReadGposU16(table, offset + 4L + index * 2L);
            if (relative < attachHeaderSize)
            {
                throw new InvalidDataException("A GDEF attachment point offset is invalid.");
            }

            var attachPoint = offset + relative;
            var pointCount = ReadGposU16(table, attachPoint);
            RequireGposRange(table, attachPoint + 2L, pointCount * 2L);
            ConsumeGposWork(ref work, pointCount);
            var previous = -1;
            for (var point = 0; point < pointCount; point++)
            {
                var pointIndex = ReadGposU16(table, attachPoint + 2L + point * 2L);
                if (pointIndex <= previous)
                {
                    throw new InvalidDataException("GDEF attachment point indices are invalid or unordered.");
                }

                pointIndexReferences.Add((glyphs[index], pointIndex));
                previous = pointIndex;
            }

            if (pointCount != 0)
            {
                protectedGlyphs.Add(glyphs[index]);
            }
        }
    }

    private static int ValidateGdefMarkSets(ReadOnlySpan<byte> table, int offset, int glyphCount, ref int work)
    {
        if (ReadGposU16(table, offset) != 1)
        {
            throw new NotSupportedException("The GDEF mark glyph sets format cannot be preserved.");
        }

        var count = ReadGposU16(table, offset + 2L);
        RequireGposRange(table, offset + 4L, count * 4L);
        ConsumeGposWork(ref work, count);
        for (var index = 0; index < count; index++)
        {
            var relative = ReadGposU32(table, offset + 4L + index * 4L);
            if (relative == 0)
            {
                throw new InvalidDataException("A GDEF mark glyph set coverage offset is invalid.");
            }

            ValidateGposCoverage(table, offset + (long)relative, glyphCount, ref work);
        }

        return count;
    }

    private static void ValidateLayoutDevice(ReadOnlySpan<byte> table, long offset)
    {
        var start = ReadGposU16(table, offset);
        var end = ReadGposU16(table, offset + 2);
        var format = ReadGposU16(table, offset + 4);
        if (format is not (1 or 2 or 3))
        {
            throw new NotSupportedException("The layout device format cannot be preserved.");
        }

        if (end < start)
        {
            throw new InvalidDataException("The layout device size range is invalid.");
        }

        var valuesPerWord = 16 >> (int)format;
        var words = (end - start + 1 + valuesPerWord - 1) / valuesPerWord;
        RequireGposRange(table, offset + 6, words * 2L);
    }

    private static void ValidateGdefClassDefinition(
        ReadOnlySpan<byte> table, int offset, int glyphCount, int maximumClass)
    {
        if (offset == 0)
        {
            return;
        }

        if (offset < 12 || offset > table.Length - 4)
        {
            throw new InvalidDataException("A layout class definition offset is invalid.");
        }

        var data = table[offset..];
        var format = BinaryPrimitives.ReadUInt16BigEndian(data);
        if (format == 1)
        {
            if (data.Length < 6)
            {
                throw new InvalidDataException("A layout class definition is truncated.");
            }

            var start = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
            var count = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
            if (start + count > glyphCount || data.Length < 6 + count * 2)
            {
                throw new InvalidDataException("A layout class definition has invalid glyphs or length.");
            }

            for (var index = 0; index < count; index++)
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(data[(6 + index * 2)..]) > maximumClass)
                {
                    throw new InvalidDataException("A layout class value is invalid.");
                }
            }
        }
        else if (format == 2)
        {
            var count = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
            if (data.Length < 4 + count * 6)
            {
                throw new InvalidDataException("A layout class definition is truncated.");
            }

            var previousEnd = -1;
            for (var index = 0; index < count; index++)
            {
                var range = data[(4 + index * 6)..];
                var start = BinaryPrimitives.ReadUInt16BigEndian(range);
                var end = BinaryPrimitives.ReadUInt16BigEndian(range[2..]);
                var value = BinaryPrimitives.ReadUInt16BigEndian(range[4..]);
                if (start <= previousEnd || end < start || end >= glyphCount || value > maximumClass)
                {
                    throw new InvalidDataException("A layout class range is invalid.");
                }

                previousEnd = end;
            }
        }
        else
        {
            throw new NotSupportedException("The layout class definition format cannot be preserved.");
        }
    }
}
