using System.Buffers.Binary;
using System.Numerics;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private static void ValidateStaticGpos(
        ReadOnlySpan<byte> table, int glyphCount, bool hasGdef, int? markGlyphSetCount)
    {
        if (table.Length < 10)
        {
            throw new InvalidDataException("The GPOS header is truncated.");
        }

        if (BinaryPrimitives.ReadUInt32BigEndian(table) != 0x00010000)
        {
            throw new NotSupportedException("Only static GPOS version 1.0 can be preserved.");
        }

        var scripts = ReadGposU16(table, 4);
        var features = ReadGposU16(table, 6);
        var list = ReadGposU16(table, 8);
        if (scripts < 10 || features < 10 || list < 10)
        {
            throw new InvalidDataException("A GPOS list offset is invalid.");
        }

        _ = ReadGposU16(table, scripts);
        _ = ReadGposU16(table, features);
        var lookupCount = ReadGposU16(table, list);
        RequireGposRange(table, list + 2L, lookupCount * 2L);
        var work = 1_000_000;
        ConsumeGposWork(ref work, lookupCount);
        for (var index = 0; index < lookupCount; index++)
        {
            var lookupOffset = ReadGposU16(table, list + 2L + index * 2L);
            if (lookupOffset == 0)
            {
                throw new InvalidDataException("A GPOS lookup offset is invalid.");
            }

            var lookup = list + (long)lookupOffset;
            var type = ReadGposU16(table, lookup);
            var flags = ReadGposU16(table, lookup + 2);
            var count = ReadGposU16(table, lookup + 4);
            if (type is not (1 or 2 or 7 or 8 or 9) || (flags & 0x00E0) != 0 ||
                !hasGdef && (flags & 0xFF0E) != 0)
            {
                throw new NotSupportedException("The GPOS lookup type or flags cannot be preserved.");
            }

            RequireGposRange(table, lookup + 6, count * 2L);
            ConsumeGposWork(ref work, count);
            if ((flags & 0x0010) != 0)
            {
                if (markGlyphSetCount is null)
                {
                    throw new NotSupportedException("GPOS mark filtering requires GDEF mark glyph sets.");
                }

                var markSet = ReadGposU16(table, lookup + 6 + count * 2L);
                if (markSet >= markGlyphSetCount)
                {
                    throw new InvalidDataException("A GPOS mark filtering set index is invalid.");
                }
            }

            for (var sub = 0; sub < count; sub++)
            {
                var relative = ReadGposU16(table, lookup + 6 + sub * 2L);
                if (relative == 0)
                {
                    throw new InvalidDataException("A GPOS subtable offset is invalid.");
                }

                var position = lookup + relative;
                var actualType = type;
                if (type == 9)
                {
                    if (ReadGposU16(table, position) != 1)
                    {
                        throw new NotSupportedException("The GPOS extension format cannot be preserved.");
                    }

                    actualType = ReadGposU16(table, position + 2);
                    var extension = ReadGposU32(table, position + 4);
                    if (extension == 0 || actualType is not (1 or 2 or 7 or 8))
                    {
                        throw new NotSupportedException("The GPOS extension lookup cannot be preserved.");
                    }

                    position += extension;
                }

                if (actualType is 7 or 8)
                {
                    ValidateGposContext(table, position, actualType, glyphCount, list, lookupCount, ref work);
                }
                else
                {
                    ValidateGposPositioning(table, position, actualType, glyphCount, ref work);
                }
            }
        }
    }

    private static void ValidateGposPositioning(
        ReadOnlySpan<byte> table, long position, int type, int glyphCount, ref int work)
    {
        var format = ReadGposU16(table, position);
        var coverageOffset = ReadGposU16(table, position + 2);
        if (coverageOffset == 0)
        {
            throw new InvalidDataException("A GPOS coverage offset is invalid.");
        }

        var coverageCount = ValidateGposCoverage(table, position + coverageOffset, glyphCount, ref work);
        var firstFormat = ReadGposU16(table, position + 4);
        if ((firstFormat & 0xFF00) != 0)
        {
            throw new NotSupportedException("The GPOS value format cannot be preserved.");
        }

        var firstSize = BitOperations.PopCount((uint)firstFormat) * 2;
        if (type == 1)
        {
            if (format == 1)
            {
                RequireGposRange(table, position + 6, firstSize);
                if ((firstFormat & 0xF0) != 0)
                {
                    ConsumeGposWork(ref work, 1);
                    ValidateGposValueDevices(table, position + 6, position, firstFormat);
                }
            }
            else if (format == 2)
            {
                var valueCount = ReadGposU16(table, position + 6);
                if (valueCount != coverageCount)
                {
                    throw new InvalidDataException("The GPOS single-position coverage count is invalid.");
                }

                RequireGposRange(table, position + 8, (long)valueCount * firstSize);
                if ((firstFormat & 0xF0) != 0)
                {
                    ConsumeGposWork(ref work, valueCount);
                    for (var index = 0; index < valueCount; index++)
                    {
                        ValidateGposValueDevices(table, position + 8 + (long)index * firstSize, position, firstFormat);
                    }
                }
            }
            else
            {
                throw new NotSupportedException("The GPOS single-position format cannot be preserved.");
            }

            return;
        }

        var secondFormat = ReadGposU16(table, position + 6);
        if ((secondFormat & 0xFF00) != 0)
        {
            throw new NotSupportedException("The GPOS value format cannot be preserved.");
        }

        var recordSize = firstSize + BitOperations.PopCount((uint)secondFormat) * 2;
        if (format == 1)
        {
            var setCount = ReadGposU16(table, position + 8);
            if (setCount != coverageCount)
            {
                throw new InvalidDataException("The GPOS pair-position coverage count is invalid.");
            }

            RequireGposRange(table, position + 10, setCount * 2L);
            ConsumeGposWork(ref work, setCount);
            for (var index = 0; index < setCount; index++)
            {
                var relative = ReadGposU16(table, position + 10 + index * 2L);
                if (relative == 0)
                {
                    throw new InvalidDataException("A GPOS pair-set offset is invalid.");
                }

                var set = position + relative;
                var pairCount = ReadGposU16(table, set);
                var pairSize = 2 + recordSize;
                RequireGposRange(table, set + 2, (long)pairCount * pairSize);
                ConsumeGposWork(ref work, pairCount);
                var previous = -1;
                for (var pair = 0; pair < pairCount; pair++)
                {
                    var record = set + 2 + (long)pair * pairSize;
                    var glyph = ReadGposU16(table, record);
                    if (glyph <= previous || glyph >= glyphCount)
                    {
                        throw new InvalidDataException("The GPOS pair glyph IDs are invalid or unordered.");
                    }

                    previous = glyph;
                    ValidateGposValueDevices(table, record + 2, set, firstFormat);
                    ValidateGposValueDevices(table, record + 2 + firstSize, set, secondFormat);
                }
            }
        }
        else if (format == 2)
        {
            var firstClass = ReadGposU16(table, position + 8);
            var secondClass = ReadGposU16(table, position + 10);
            var firstCount = ReadGposU16(table, position + 12);
            var secondCount = ReadGposU16(table, position + 14);
            if (firstClass == 0 || secondClass == 0 || firstCount == 0 || secondCount == 0)
            {
                throw new InvalidDataException("A GPOS pair-position class definition is invalid.");
            }

            RequireGposRange(table, position + 16, (long)firstCount * secondCount * recordSize);
            ValidateGposClass(table, position + firstClass, glyphCount, firstCount - 1, ref work);
            ValidateGposClass(table, position + secondClass, glyphCount, secondCount - 1, ref work);
            if (((firstFormat | secondFormat) & 0xF0) != 0)
            {
                var records = (long)firstCount * secondCount;
                ConsumeGposWork(ref work, records);
                for (long index = 0; index < records; index++)
                {
                    var record = position + 16 + index * recordSize;
                    ValidateGposValueDevices(table, record, position, firstFormat);
                    ValidateGposValueDevices(table, record + firstSize, position, secondFormat);
                }
            }
        }
        else
        {
            throw new NotSupportedException("The GPOS pair-position format cannot be preserved.");
        }
    }

    private static void ValidateGposValueDevices(
        ReadOnlySpan<byte> table, long record, long parent, int format)
    {
        if ((format & 0xF0) == 0)
        {
            return;
        }

        var field = record + BitOperations.PopCount((uint)(format & 0x0F)) * 2;
        for (var bit = 0x10; bit <= 0x80; bit <<= 1)
        {
            if ((format & bit) == 0)
            {
                continue;
            }

            var relative = ReadGposU16(table, field);
            field += 2;
            if (relative != 0)
            {
                ValidateLayoutDevice(table, parent + relative);
            }
        }
    }

    private static void ValidateGposClass(
        ReadOnlySpan<byte> table, long offset, int glyphCount, int maximumClass, ref int work)
    {
        var format = ReadGposU16(table, offset);
        var count = ReadGposU16(table, offset + (format == 1 ? 4 : 2));
        ConsumeGposWork(ref work, count);
        ValidateGdefClassDefinition(table, checked((int)offset), glyphCount, maximumClass);
    }

    private static int ValidateGposCoverage(
        ReadOnlySpan<byte> table, long offset, int glyphCount, ref int work, List<int>? glyphs = null)
    {
        var format = ReadGposU16(table, offset);
        var count = ReadGposU16(table, offset + 2);
        ConsumeGposWork(ref work, count);
        var previous = -1;
        var total = 0;
        if (format == 1)
        {
            RequireGposRange(table, offset + 4, count * 2L);
            for (var index = 0; index < count; index++)
            {
                var glyph = ReadGposU16(table, offset + 4 + index * 2L);
                if (glyph <= previous || glyph >= glyphCount)
                {
                    throw new InvalidDataException("The layout coverage glyph IDs are invalid or unordered.");
                }

                previous = glyph;
                glyphs?.Add(glyph);
            }

            return count;
        }

        if (format != 2)
        {
            throw new NotSupportedException("The layout coverage format cannot be preserved.");
        }

        RequireGposRange(table, offset + 4, count * 6L);
        for (var index = 0; index < count; index++)
        {
            var range = offset + 4 + index * 6L;
            var start = ReadGposU16(table, range);
            var end = ReadGposU16(table, range + 2);
            var firstIndex = ReadGposU16(table, range + 4);
            if (start <= previous || end < start || end >= glyphCount || firstIndex != total)
            {
                throw new InvalidDataException("The layout coverage ranges are invalid.");
            }

            total += end - start + 1;
            previous = end;
            if (glyphs is not null)
            {
                ConsumeGposWork(ref work, end - start + 1);
                for (var glyph = (int)start; glyph <= end; glyph++)
                {
                    glyphs.Add(glyph);
                }
            }
        }

        return total;
    }

    private static ushort ReadGposU16(ReadOnlySpan<byte> table, long offset)
    {
        RequireGposRange(table, offset, 2);
        return BinaryPrimitives.ReadUInt16BigEndian(table[(int)offset..]);
    }

    private static uint ReadGposU32(ReadOnlySpan<byte> table, long offset)
    {
        RequireGposRange(table, offset, 4);
        return BinaryPrimitives.ReadUInt32BigEndian(table[(int)offset..]);
    }

    private static void RequireGposRange(ReadOnlySpan<byte> table, long offset, long length)
    {
        if (offset < 0 || length < 0 || offset > table.Length || length > table.Length - offset)
        {
            throw new InvalidDataException("The layout table is truncated or has an invalid offset.");
        }
    }

    private static void ConsumeGposWork(ref int work, long amount)
    {
        if (amount > work)
        {
            throw new NotSupportedException("The layout table exceeds the validation work limit.");
        }

        work -= (int)amount;
    }
}
