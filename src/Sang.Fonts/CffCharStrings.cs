using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts;

/// <summary>Raw CFF1 Type 2 character strings indexed by glyph ID.</summary>
public sealed class CffCharStrings
{
    private readonly ReadOnlyMemory<byte>[] _charStrings;
    private readonly ReadOnlyMemory<byte>[] _customStrings;
    private readonly string?[] _decodedCustomNames;
    private readonly ushort[]? _glyphNameSids;
    private readonly string[]? _predefinedGlyphNames;
    private readonly bool _isCid;
    private readonly double _defaultWidthX;
    private readonly double _nominalWidthX;
    private readonly ReadOnlyMemory<byte>[] _localSubroutines;
    private readonly ReadOnlyMemory<byte>[] _globalSubroutines;

    private CffCharStrings(
        ReadOnlyMemory<byte>[] charStrings,
        ReadOnlyMemory<byte>[] customStrings,
        ushort[]? glyphNameSids,
        string[]? predefinedGlyphNames,
        bool isCid,
        double defaultWidthX,
        double nominalWidthX,
        ReadOnlyMemory<byte>[] localSubroutines,
        ReadOnlyMemory<byte>[] globalSubroutines,
        bool hasUnsupportedOutlineTransform)
    {
        _charStrings = charStrings;
        _customStrings = customStrings;
        _decodedCustomNames = new string?[customStrings.Length];
        _glyphNameSids = glyphNameSids;
        _predefinedGlyphNames = predefinedGlyphNames;
        _isCid = isCid;
        _defaultWidthX = defaultWidthX;
        _nominalWidthX = nominalWidthX;
        _localSubroutines = localSubroutines;
        _globalSubroutines = globalSubroutines;
        HasUnsupportedOutlineTransform = hasUnsupportedOutlineTransform;
    }

    internal bool HasUnsupportedOutlineTransform { get; }
    internal double DefaultWidthX => _defaultWidthX;
    internal double NominalWidthX => _nominalWidthX;
    internal int LocalSubroutineCount => _localSubroutines.Length;
    internal int GlobalSubroutineCount => _globalSubroutines.Length;
    internal bool HasCustomCharset => _glyphNameSids is not null;
    internal ushort[] CopyGlyphNameSids() => _glyphNameSids?.ToArray()
        ?? throw new NotSupportedException("Predefined CFF charsets cannot be safely edited.");
    internal byte[][] CopyCustomStrings() => _customStrings.Select(value => value.ToArray()).ToArray();
    internal ReadOnlySpan<byte> GetCharStringSpan(int index) => _charStrings[index].Span;
    internal ReadOnlyMemory<byte> GetLocalSubroutine(int index) => _localSubroutines[index];
    internal ReadOnlyMemory<byte> GetGlobalSubroutine(int index) => _globalSubroutines[index];

    /// <summary>Gets the number of character strings.</summary>
    public int GlyphCount => _charStrings.Length;

    /// <summary>Returns the PostScript name for a glyph, when the CFF charset defines one.</summary>
    /// <param name="glyphId">The zero-based glyph ID.</param>
    /// <returns>The glyph name, or <see langword="null"/> for CID-keyed fonts.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The glyph ID is outside the font.</exception>
    public string? GetGlyphName(int glyphId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphId, _charStrings.Length);

        if (_isCid)
        {
            return null;
        }

        if (_predefinedGlyphNames is not null)
        {
            return _predefinedGlyphNames[glyphId];
        }

        var sid = _glyphNameSids![glyphId];
        if (sid < StandardGlyphNames.Cff.Length)
        {
            return StandardGlyphNames.Cff[sid];
        }

        var index = sid - StandardGlyphNames.Cff.Length;
        var cached = Volatile.Read(ref _decodedCustomNames[index]);
        if (cached is not null)
        {
            return cached;
        }

        lock (_decodedCustomNames)
        {
            cached = _decodedCustomNames[index];
            if (cached is not null)
            {
                return cached;
            }

            var customName = _customStrings[index].Span;
            if (customName.ContainsAnyExceptInRange((byte)0, (byte)0x7f))
            {
                throw new InvalidDataException("A CFF custom glyph name is not ASCII.");
            }

            var decoded = Encoding.ASCII.GetString(customName);
            Volatile.Write(ref _decodedCustomNames[index], decoded);
            return decoded;
        }
    }

    /// <summary>Returns a copy of the encoded Type 2 character string for a glyph.</summary>
    /// <param name="glyphId">The zero-based glyph ID.</param>
    /// <returns>The encoded character string.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The glyph ID is outside the font.</exception>
    public ReadOnlyMemory<byte> GetCharString(int glyphId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphId, _charStrings.Length);
        return _charStrings[glyphId].ToArray();
    }

    /// <summary>Reads the character-string index of an OpenType CFF1 font.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The indexed Type 2 character strings.</returns>
    /// <exception cref="InvalidDataException">A required CFF structure is missing or malformed.</exception>
    /// <exception cref="NotSupportedException">The font is not a CFF1 font.</exception>
    public static CffCharStrings Read(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (font.OutlineKind != GlyphOutlineKind.Cff || !font.TryGetTable("CFF ", out var memory))
        {
            throw new NotSupportedException("The font does not have a CFF1 outline table.");
        }

        var data = memory.Span;
        if (data.Length < 4 || data[0] != 1 || data[2] < 4 || data[2] > data.Length ||
            data[3] is < 1 or > 4)
        {
            throw new InvalidDataException("The CFF1 header is invalid.");
        }

        ReadOnlyMemory<byte> snapshot = memory.ToArray();
        data = snapshot.Span;
        var position = (int)data[2];
        var names = ReadIndex(snapshot, ref position);
        var topDicts = ReadIndex(snapshot, ref position);
        if (names.Length != 1 || topDicts.Length != 1)
        {
            throw new InvalidDataException("An OpenType CFF1 table must contain exactly one font.");
        }

        var customStrings = ReadIndex(snapshot, ref position);
        var globalSubroutines = ReadIndex(snapshot, ref position);
        var (charStringsOffset, charsetOffset, privateSize, privateOffset, isCid, unsupportedTransform) =
            ReadTopDict(topDicts[0].Span);
        if (charStringsOffset < position || charStringsOffset >= data.Length)
        {
            throw new InvalidDataException("The CFF1 CharStrings offset is invalid.");
        }

        var charStrings = ReadIndex(snapshot, ref charStringsOffset);
        if (!font.TryGetTable("maxp", out var maxp) || maxp.Length < 6 ||
            BinaryPrimitives.ReadUInt16BigEndian(maxp.Span[4..]) != charStrings.Length ||
            charStrings.Length == 0)
        {
            throw new InvalidDataException("The CFF1 CharStrings count does not match the 'maxp' table.");
        }

        var predefinedGlyphNames = charsetOffset < 3 && !isCid
            ? ReadPredefinedCharset(charsetOffset, charStrings.Length, isCid)
            : null;
        var glyphNameSids = charsetOffset < 3 || isCid
            ? null
            : ReadCharset(data, charsetOffset, charStrings.Length, customStrings.Length, isCid);
        var privateDict = ReadPrivateDict(data, privateSize, privateOffset);
        ReadOnlyMemory<byte>[] localSubroutines = [];
        if (privateDict.LocalSubroutineOffset is { } subroutineOffset)
        {
            if (subroutineOffset < privateSize)
            {
                throw new InvalidDataException("The CFF local Subrs INDEX overlaps its Private DICT.");
            }

            var localPosition = checked(privateOffset + subroutineOffset);
            Ensure(data, localPosition, 2);
            localSubroutines = ReadIndex(snapshot, ref localPosition);
        }

        return new CffCharStrings(
            charStrings, customStrings, glyphNameSids, predefinedGlyphNames, isCid,
            privateDict.DefaultWidthX, privateDict.NominalWidthX,
            localSubroutines, globalSubroutines, unsupportedTransform);
    }

    private static string[] ReadPredefinedCharset(int offset, int glyphCount, bool isCid)
    {
        var sids = offset switch
        {
            0 => Enumerable.Range(0, 229).Select(value => (ushort)value).ToArray(),
            1 => StandardGlyphNames.ExpertSids,
            2 => StandardGlyphNames.ExpertSubsetSids,
            _ => throw new InvalidDataException("The CFF predefined charset is invalid.")
        };
        if (glyphCount > sids.Length)
        {
            throw new InvalidDataException("The CFF predefined charset has too few entries.");
        }

        return sids[..glyphCount].Select(sid => StandardGlyphNames.Cff[sid]).ToArray();
    }

    private static ushort[] ReadCharset(
        ReadOnlySpan<byte> data, int offset, int glyphCount, int customStringCount, bool isCid)
    {
        Ensure(data, offset, 1);
        var format = data[offset++];
        var sids = new ushort[glyphCount];
        var glyphId = 1;
        while (glyphId < glyphCount)
        {
            int firstSid;
            int left;
            if (format == 0)
            {
                Ensure(data, offset, 2);
                firstSid = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
                left = 0;
                offset += 2;
            }
            else if (format is 1 or 2)
            {
                var size = format == 1 ? 3 : 4;
                Ensure(data, offset, size);
                firstSid = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
                left = format == 1 ? data[offset + 2] : BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 2)..]);
                offset += size;
            }
            else
            {
                throw new InvalidDataException("The CFF charset format is invalid.");
            }

            if (firstSid + left > ushort.MaxValue || left + 1 > glyphCount - glyphId)
            {
                throw new InvalidDataException("The CFF charset range exceeds its glyph or SID limit.");
            }

            for (var index = 0; index <= left; index++)
            {
                var sid = firstSid + index;
                if (!isCid && sid >= StandardGlyphNames.Cff.Length &&
                    sid - StandardGlyphNames.Cff.Length >= customStringCount)
                {
                    throw new InvalidDataException("A CFF charset references a missing custom string.");
                }

                sids[glyphId++] = (ushort)sid;
            }
        }

        return sids;
    }

    private static ReadOnlyMemory<byte>[] ReadIndex(ReadOnlyMemory<byte> memory, ref int position)
    {
        var data = memory.Span;
        Ensure(data, position, 2);
        var count = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
        position += 2;
        if (count == 0)
        {
            return [];
        }

        Ensure(data, position, 1);
        var size = data[position++];
        if (size is < 1 or > 4)
        {
            throw new InvalidDataException("A CFF INDEX has an invalid offset size.");
        }

        var offsetBytes = (count + 1) * size;
        Ensure(data, position, offsetBytes);
        var offsets = new uint[count + 1];
        for (var index = 0; index < offsets.Length; index++)
        {
            uint offset = 0;
            for (var b = 0; b < size; b++)
            {
                offset = (offset << 8) | data[position++];
            }

            if (index == 0 && offset != 1 || index > 0 && offset < offsets[index - 1])
            {
                throw new InvalidDataException("A CFF INDEX has invalid entry offsets.");
            }

            offsets[index] = offset;
        }

        var remaining = data.Length - position;
        if (offsets[^1] - 1 > remaining)
        {
            throw new InvalidDataException("A CFF INDEX extends beyond its table.");
        }

        var entries = new ReadOnlyMemory<byte>[count];
        for (var index = 0; index < count; index++)
        {
            var start = (int)(offsets[index] - 1);
            var length = (int)(offsets[index + 1] - offsets[index]);
            entries[index] = memory.Slice(position + start, length);
        }

        position += (int)(offsets[^1] - 1);
        return entries;
    }

    private static (int CharStrings, int Charset, int PrivateSize, int PrivateOffset, bool IsCid,
        bool UnsupportedTransform) ReadTopDict(
        ReadOnlySpan<byte> data)
    {
        var operands = new List<long?>();
        int? charStrings = null;
        var charset = 0;
        var privateSize = 0;
        var privateOffset = 0;
        var hasPrivate = false;
        var isCid = false;
        var unsupportedTransform = false;
        var position = 0;
        while (position < data.Length)
        {
            var value = data[position++];
            if (value >= 32 || value is 28 or 29 or 30)
            {
                operands.Add(ReadDictNumber(data, ref position, value));
                if (operands.Count > 48)
                {
                    throw new InvalidDataException("A CFF DICT operand stack is too large.");
                }

                continue;
            }

            if (value == 12)
            {
                Ensure(data, position, 1);
                var escaped = data[position++];
                if (escaped is 7 or 30)
                {
                    unsupportedTransform = true;
                }

                if (escaped == 30)
                {
                    isCid = true;
                }

                if (escaped == 6 && (operands.Count != 1 || operands[0] != 2))
                {
                    throw new NotSupportedException("CFF CharstringType values other than 2 are not supported.");
                }
            }
            else if (value > 21)
            {
                throw new InvalidDataException("A CFF DICT operator is invalid.");
            }

            if (value == 17)
            {
                if (charStrings is not null || operands.Count != 1 || operands[0] is not long offset ||
                    offset < 0 || offset > int.MaxValue)
                {
                    throw new InvalidDataException("The CFF CharStrings DICT entry is invalid.");
                }

                charStrings = (int)offset;
            }
            else if (value == 15)
            {
                if (operands.Count != 1 || operands[0] is not long offset ||
                    offset < 0 || offset > int.MaxValue)
                {
                    throw new InvalidDataException("The CFF charset DICT entry is invalid.");
                }

                charset = (int)offset;
            }
            else if (value == 18)
            {
                if (hasPrivate || operands.Count != 2 || operands[0] is not long size ||
                    operands[1] is not long offset || size < 0 || size > int.MaxValue ||
                    offset < 0 || offset > int.MaxValue)
                {
                    throw new InvalidDataException("The CFF Private DICT entry is invalid.");
                }

                privateSize = (int)size;
                privateOffset = (int)offset;
                hasPrivate = true;
            }

            operands.Clear();
        }

        if (operands.Count != 0 || charStrings is null)
        {
            throw new InvalidDataException("The CFF Top DICT is truncated or missing CharStrings.");
        }

        return (charStrings.Value, charset, privateSize, privateOffset, isCid, unsupportedTransform);
    }

    private static PrivateDictData ReadPrivateDict(
        ReadOnlySpan<byte> data, int size, int offset)
    {
        if (size == 0)
        {
            return new PrivateDictData(0, 0, null);
        }

        Ensure(data, offset, size);
        var privateDict = data.Slice(offset, size);
        var operands = new List<long?>();
        double defaultWidthX = 0;
        double nominalWidthX = 0;
        var hasDefaultWidth = false;
        var hasNominalWidth = false;
        var hasLocalSubroutineOffset = false;
        int? localSubroutineOffset = null;
        var position = 0;
        while (position < privateDict.Length)
        {
            var value = privateDict[position++];
            if (value >= 32 || value is 28 or 29 or 30)
            {
                operands.Add(ReadDictNumber(privateDict, ref position, value));
                if (operands.Count > 48)
                {
                    throw new InvalidDataException("A CFF Private DICT operand stack is too large.");
                }

                continue;
            }

            var escapedOperator = value == 12;
            if (escapedOperator)
            {
                Ensure(privateDict, position, 1);
                position++;
            }
            else if (value > 21)
            {
                throw new InvalidDataException("A CFF Private DICT operator is invalid.");
            }

            if (!escapedOperator && value is 20 or 21)
            {
                if (operands.Count != 1 || operands[0] is not long width ||
                    value == 20 && hasDefaultWidth || value == 21 && hasNominalWidth)
                {
                    throw new InvalidDataException("A CFF Private DICT width entry is invalid.");
                }

                if (value == 20)
                {
                    defaultWidthX = width;
                    hasDefaultWidth = true;
                }
                else
                {
                    nominalWidthX = width;
                    hasNominalWidth = true;
                }
            }
            else if (!escapedOperator && value == 19)
            {
                if (operands.Count != 1 || operands[0] is not long subrOffset ||
                    subrOffset < 0 || subrOffset > int.MaxValue || hasLocalSubroutineOffset)
                {
                    throw new InvalidDataException("The CFF Private DICT Subrs entry is invalid.");
                }

                localSubroutineOffset = (int)subrOffset;
                hasLocalSubroutineOffset = true;
            }

            operands.Clear();
        }

        if (operands.Count != 0)
        {
            throw new InvalidDataException("The CFF Private DICT is truncated.");
        }

        return new PrivateDictData(defaultWidthX, nominalWidthX, localSubroutineOffset);
    }

    private readonly record struct PrivateDictData(
        double DefaultWidthX, double NominalWidthX, int? LocalSubroutineOffset);

    private static long? ReadDictNumber(ReadOnlySpan<byte> data, ref int position, byte first)
    {
        if (first is >= 32 and <= 246)
        {
            return first - 139;
        }

        if (first is >= 247 and <= 254)
        {
            Ensure(data, position, 1);
            var next = data[position++];
            return first <= 250
                ? (first - 247) * 256 + next + 108
                : -(first - 251) * 256 - next - 108;
        }

        if (first is 28 or 29)
        {
            var length = first == 28 ? 2 : 4;
            Ensure(data, position, length);
            long number = first == 28
                ? BinaryPrimitives.ReadInt16BigEndian(data[position..])
                : BinaryPrimitives.ReadInt32BigEndian(data[position..]);
            position += length;
            return number;
        }

        if (first == 30)
        {
            while (true)
            {
                Ensure(data, position, 1);
                var part = data[position++];
                if ((part >> 4) == 15 || (part & 15) == 15)
                {
                    return null;
                }
            }
        }

        throw new InvalidDataException("A CFF DICT number is invalid.");
    }

    private static void Ensure(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset > data.Length || length > data.Length - offset)
        {
            throw new InvalidDataException("A CFF structure is truncated.");
        }
    }
}
