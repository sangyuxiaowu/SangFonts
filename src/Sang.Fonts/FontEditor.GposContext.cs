namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private static void ValidateGposContext(
        ReadOnlySpan<byte> table, long position, int type, int glyphCount,
        int lookupList, int lookupCount, ref int work)
    {
        var format = ReadGposU16(table, position);
        if (format is 1 or 2)
        {
            ValidateGposRuleContext(table, position, type, format, glyphCount, lookupList, lookupCount, ref work);
            return;
        }

        if (format != 3)
        {
            throw new NotSupportedException("The GPOS context format cannot be preserved.");
        }

        var cursor = position + 2;
        int inputCount;
        int actionCount;
        if (type == 7)
        {
            inputCount = ReadGposU16(table, cursor);
            actionCount = ReadGposU16(table, cursor + 2);
            cursor += 4;
            ValidateContextCoverages(table, position, ref cursor, inputCount, glyphCount, ref work);
        }
        else
        {
            var backtrackCount = ReadGposU16(table, cursor);
            cursor += 2;
            ValidateContextCoverages(table, position, ref cursor, backtrackCount, glyphCount, ref work);
            inputCount = ReadGposU16(table, cursor);
            cursor += 2;
            ValidateContextCoverages(table, position, ref cursor, inputCount, glyphCount, ref work);
            var lookaheadCount = ReadGposU16(table, cursor);
            cursor += 2;
            ValidateContextCoverages(table, position, ref cursor, lookaheadCount, glyphCount, ref work);
            actionCount = ReadGposU16(table, cursor);
            cursor += 2;
        }

        ValidateContextActions(table, cursor, inputCount, actionCount, lookupList, lookupCount, ref work);
    }

    private static void ValidateContextActions(
        ReadOnlySpan<byte> table, long cursor, int inputCount, int actionCount,
        int lookupList, int lookupCount, ref int work)
    {
        if (inputCount == 0)
        {
            throw new InvalidDataException("A GPOS context input sequence is empty.");
        }

        RequireGposRange(table, cursor, actionCount * 4L);
        ConsumeGposWork(ref work, actionCount);
        for (var index = 0; index < actionCount; index++)
        {
            var record = cursor + index * 4L;
            var sequenceIndex = ReadGposU16(table, record);
            var lookupIndex = ReadGposU16(table, record + 2);
            if (sequenceIndex >= inputCount || lookupIndex >= lookupCount)
            {
                throw new InvalidDataException("A GPOS context lookup record is invalid.");
            }

            var relative = ReadGposU16(table, lookupList + 2L + lookupIndex * 2L);
            if (relative == 0)
            {
                throw new InvalidDataException("A GPOS lookup offset is invalid.");
            }

            var nested = lookupList + (long)relative;
            var nestedType = ReadGposU16(table, nested);
            if (nestedType == 9)
            {
                ValidateContextExtensionLookup(table, nested, ref work);
            }
            else if (nestedType is not (1 or 2))
            {
                throw new NotSupportedException("A GPOS context can only invoke single or pair positioning.");
            }
        }
    }

    private static void ValidateContextExtensionLookup(ReadOnlySpan<byte> table, long lookup, ref int work)
    {
        var count = ReadGposU16(table, lookup + 4);
        RequireGposRange(table, lookup + 6, count * 2L);
        ConsumeGposWork(ref work, count);
        for (var index = 0; index < count; index++)
        {
            var relative = ReadGposU16(table, lookup + 6 + index * 2L);
            if (relative == 0)
            {
                throw new InvalidDataException("A GPOS subtable offset is invalid.");
            }

            var subtable = lookup + relative;
            if (ReadGposU16(table, subtable) != 1 ||
                ReadGposU16(table, subtable + 2) is not (1 or 2))
            {
                throw new NotSupportedException("A GPOS context extension must wrap single or pair positioning.");
            }
        }
    }

    private static void ValidateContextCoverages(
        ReadOnlySpan<byte> table, long position, ref long cursor, int count, int glyphCount, ref int work)
    {
        RequireGposRange(table, cursor, count * 2L);
        ConsumeGposWork(ref work, count);
        for (var index = 0; index < count; index++)
        {
            var relative = ReadGposU16(table, cursor + index * 2L);
            if (relative == 0)
            {
                throw new InvalidDataException("A GPOS context coverage offset is invalid.");
            }

            ValidateGposCoverage(table, position + relative, glyphCount, ref work);
        }

        cursor += count * 2L;
    }
}
