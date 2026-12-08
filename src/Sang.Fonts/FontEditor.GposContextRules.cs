namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private static void ValidateGposRuleContext(
        ReadOnlySpan<byte> table, long position, int type, int format, int glyphCount,
        int lookupList, int lookupCount, ref int work)
    {
        var coverage = ReadGposU16(table, position + 2);
        if (coverage == 0)
        {
            throw new InvalidDataException("A GPOS context coverage offset is invalid.");
        }

        ValidateGposCoverage(table, position + coverage, glyphCount, ref work);
        var setCountOffset = position + 4;
        if (format == 2)
        {
            var definitionCount = type == 7 ? 1 : 3;
            for (var index = 0; index < definitionCount; index++)
            {
                var definition = ReadGposU16(table, position + 4 + index * 2L);
                if (definition == 0)
                {
                    throw new InvalidDataException("A GPOS context class definition offset is invalid.");
                }

                ValidateGposClass(table, position + definition, glyphCount, ushort.MaxValue, ref work);
            }

            setCountOffset += definitionCount * 2L;
        }

        var setCount = ReadGposU16(table, setCountOffset);
        var setOffsets = setCountOffset + 2;
        RequireGposRange(table, setOffsets, setCount * 2L);
        ConsumeGposWork(ref work, setCount);
        for (var index = 0; index < setCount; index++)
        {
            var setOffset = ReadGposU16(table, setOffsets + index * 2L);
            if (setOffset == 0)
            {
                continue;
            }

            var set = position + setOffset;
            var ruleCount = ReadGposU16(table, set);
            RequireGposRange(table, set + 2, ruleCount * 2L);
            ConsumeGposWork(ref work, ruleCount);
            for (var ruleIndex = 0; ruleIndex < ruleCount; ruleIndex++)
            {
                var ruleOffset = ReadGposU16(table, set + 2 + ruleIndex * 2L);
                if (ruleOffset == 0)
                {
                    throw new InvalidDataException("A GPOS context rule offset is invalid.");
                }

                var cursor = set + ruleOffset;
                if (type == 8)
                {
                    var backtrackCount = ReadGposU16(table, cursor);
                    cursor += 2;
                    ValidateContextSequence(table, ref cursor, backtrackCount, format, glyphCount, ref work);
                }

                var inputCount = ReadGposU16(table, cursor);
                cursor += 2;
                if (inputCount == 0)
                {
                    throw new InvalidDataException("A GPOS context input sequence is empty.");
                }

                var actionCount = type == 7 ? ReadGposU16(table, cursor) : 0;
                if (type == 7)
                {
                    cursor += 2;
                }

                ValidateContextSequence(table, ref cursor, inputCount - 1, format, glyphCount, ref work);
                if (type == 8)
                {
                    var lookaheadCount = ReadGposU16(table, cursor);
                    cursor += 2;
                    ValidateContextSequence(table, ref cursor, lookaheadCount, format, glyphCount, ref work);
                    actionCount = ReadGposU16(table, cursor);
                    cursor += 2;
                }

                ValidateContextActions(table, cursor, inputCount, actionCount, lookupList, lookupCount, ref work);
            }
        }
    }

    private static void ValidateContextSequence(
        ReadOnlySpan<byte> table, ref long cursor, int count, int format, int glyphCount, ref int work)
    {
        RequireGposRange(table, cursor, count * 2L);
        ConsumeGposWork(ref work, count);
        for (var index = 0; format == 1 && index < count; index++)
        {
            if (ReadGposU16(table, cursor + index * 2L) >= glyphCount)
            {
                throw new InvalidDataException("A GPOS context glyph ID is invalid.");
            }
        }

        cursor += count * 2L;
    }
}
