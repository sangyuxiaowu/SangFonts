using System.Text;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private byte[] BuildNameTable()
    {
        var records = _nameRecords.Select(record =>
                (record.PlatformId, record.EncodingId, record.LanguageId, record.NameId,
                    Data: Encoding.BigEndianUnicode.GetBytes(record.Value)))
            .Concat(_opaqueNameRecords.Select(record =>
                (record.PlatformId, record.EncodingId, record.LanguageId, record.NameId, record.Data)))
            .ToArray();
        if (records.Length > ushort.MaxValue)
        {
            throw new InvalidOperationException("The name table contains too many records.");
        }

        var storageOffset = checked(6 + records.Length * 12 +
            (_nameLanguageTags is null ? 0 : 2 + _nameLanguageTags.Length * 4));
        var totalStringBytes = records.Sum(record => (long)record.Data.Length) +
            (_nameLanguageTags?.Sum(tag => (long)tag.Length) ?? 0);
        if (storageOffset + totalStringBytes > ushort.MaxValue ||
            records.Any(record => record.Data.Length > ushort.MaxValue))
        {
            throw new InvalidOperationException("The encoded font names exceed the name table's 16-bit offsets.");
        }

        var result = new byte[checked(storageOffset + (int)totalStringBytes)];
        WriteU16(result, 0, _nameLanguageTags is null ? (ushort)0 : (ushort)1);
        WriteU16(result, 2, checked((ushort)records.Length));
        WriteU16(result, 4, checked((ushort)storageOffset));
        var stringOffset = 0;
        for (var index = 0; index < records.Length; index++)
        {
            var record = records[index];
            var offset = 6 + index * 12;
            WriteU16(result, offset, record.PlatformId);
            WriteU16(result, offset + 2, record.EncodingId);
            WriteU16(result, offset + 4, record.LanguageId);
            WriteU16(result, offset + 6, record.NameId);
            WriteU16(result, offset + 8, checked((ushort)record.Data.Length));
            WriteU16(result, offset + 10, checked((ushort)stringOffset));
            record.Data.CopyTo(result, storageOffset + stringOffset);
            stringOffset += record.Data.Length;
        }

        if (_nameLanguageTags is not null)
        {
            var tagOffset = 6 + records.Length * 12;
            WriteU16(result, tagOffset, checked((ushort)_nameLanguageTags.Length));
            for (var index = 0; index < _nameLanguageTags.Length; index++)
            {
                var tag = _nameLanguageTags[index];
                WriteU16(result, tagOffset + 2 + index * 4, checked((ushort)tag.Length));
                WriteU16(result, tagOffset + 4 + index * 4, checked((ushort)stringOffset));
                tag.CopyTo(result, storageOffset + stringOffset);
                stringOffset += tag.Length;
            }
        }

        return result;
    }

    private byte[] BuildPostTable()
    {
        if (_postGlyphNameIndices is null || _postCustomNames is null)
        {
            return _postTemplate.ToArray();
        }

        var result = new byte[checked(34 + _postGlyphNameIndices.Count * 2 +
            _postCustomNames.Sum(name => name.Length + 1))];
        _postTemplate.AsSpan(0, 32).CopyTo(result);
        WriteU32(result, 0, 0x00020000);
        WriteU16(result, 32, checked((ushort)_postGlyphNameIndices.Count));
        for (var index = 0; index < _postGlyphNameIndices.Count; index++)
        {
            WriteU16(result, 34 + index * 2, _postGlyphNameIndices[index]);
        }

        var offset = 34 + _postGlyphNameIndices.Count * 2;
        foreach (var name in _postCustomNames)
        {
            if (name.Length > byte.MaxValue)
            {
                throw new InvalidOperationException("A post table glyph name exceeds 255 bytes.");
            }

            result[offset++] = (byte)name.Length;
            name.CopyTo(result, offset);
            offset += name.Length;
        }

        return result;
    }

    private static List<FontNameRecord> CreateNameRecords(string familyName)
    {
        var fullName = $"{familyName} Regular";
        return
        [
            new FontNameRecord(1, 3, 1, 0x0409, familyName),
            new FontNameRecord(2, 3, 1, 0x0409, "Regular"),
            new FontNameRecord(4, 3, 1, 0x0409, fullName),
            new FontNameRecord(6, 3, 1, 0x0409, ToPostScriptName(fullName))
        ];
    }

    /// <summary>唯一标识（nameID 3）里通常内嵌 PostScript 名，改名时同步替换前缀。</summary>
    private static string? RewriteUniqueName(
        string? uniqueId, string? previousPostScriptName, string postScriptName)
    {
        if (uniqueId is null || previousPostScriptName is null || previousPostScriptName.Length == 0)
        {
            return uniqueId;
        }

        return uniqueId.StartsWith($"{previousPostScriptName};", StringComparison.Ordinal)
            ? $"{postScriptName}{uniqueId[previousPostScriptName.Length..]}"
            : uniqueId;
    }

    /// <summary>
    /// 同步 Macintosh（平台 1，Mac Roman）名称记录。旧记录在编辑器中以原始字节保存，
    /// 不重写会留下与新家族名冲突的旧名称。
    /// </summary>
    private List<OpaqueNameRecord> RenameOpaqueMacRomanRecords(
        string familyName,
        string subfamily,
        string fullName,
        string postScriptName,
        string? previousPostScriptName,
        string? uniqueId)
    {
        var renamed = new List<OpaqueNameRecord>(_opaqueNameRecords.Count);
        foreach (var record in _opaqueNameRecords)
        {
            // 只处理 Mac Roman（平台 1、编码 0）：其他 Macintosh 编码（日文、繁中、韩文等）
            // 是本地化专用记录，按原字节保留，不能套用 Mac Roman 重写或删除。
            if (record.PlatformId != 1 || record.EncodingId != 0 ||
                record.NameId is not (1 or 2 or 3 or 4 or 6 or 16 or 17 or 18))
            {
                renamed.Add(record);
                continue;
            }

            string? value;
            if (record.NameId == 3)
            {
                // 唯一标识先解码：只有确实内嵌旧 PostScript 名时才改写。
                var current = DecodeMacRoman(record.Data);
                if (current is null || previousPostScriptName is null || uniqueId is null ||
                    !current.StartsWith($"{previousPostScriptName};", StringComparison.Ordinal))
                {
                    renamed.Add(record);
                    continue;
                }

                value = uniqueId;
            }
            else
            {
                value = record.NameId switch
                {
                    1 or 16 => familyName,
                    2 or 17 => subfamily,
                    4 or 18 => fullName,
                    6 => postScriptName,
                    _ => null
                };
            }

            var encoded = value is null ? null : EncodeMacRoman(value);
            if (encoded is null)
            {
                // Mac Roman 无法表示（如中日韩字符）：丢弃旧记录，避免留下过期名称。
                continue;
            }

            renamed.Add(record with { Data = encoded });
        }

        return renamed;
    }

    /// <summary>Mac Roman 0x80–0xFF 对应的 Unicode 码位；0x00–0x7F 与 ASCII 一致。</summary>
    private static readonly char[] MacRomanHighCharacters =
    [
        '\u00C4', '\u00C5', '\u00C7', '\u00C9', '\u00D1', '\u00D6', '\u00DC', '\u00E1',
        '\u00E0', '\u00E2', '\u00E4', '\u00E3', '\u00E5', '\u00E7', '\u00E9', '\u00E8',
        '\u00EA', '\u00EB', '\u00ED', '\u00EC', '\u00EE', '\u00EF', '\u00F1', '\u00F3',
        '\u00F2', '\u00F4', '\u00F6', '\u00F5', '\u00FA', '\u00F9', '\u00FB', '\u00FC',
        '\u2020', '\u00B0', '\u00A2', '\u00A3', '\u00A7', '\u2022', '\u00B6', '\u00DF',
        '\u00AE', '\u00A9', '\u2122', '\u00B4', '\u00A8', '\u2260', '\u00C6', '\u00D8',
        '\u221E', '\u00B1', '\u2264', '\u2265', '\u00A5', '\u00B5', '\u2202', '\u2211',
        '\u220F', '\u03C0', '\u222B', '\u00AA', '\u00BA', '\u03A9', '\u00E6', '\u00F8',
        '\u00BF', '\u00A1', '\u00AC', '\u221A', '\u0192', '\u2248', '\u2206', '\u00AB',
        '\u00BB', '\u2026', '\u00A0', '\u00C0', '\u00C3', '\u00D5', '\u0152', '\u0153',
        '\u2013', '\u2014', '\u201C', '\u201D', '\u2018', '\u2019', '\u00F7', '\u25CA',
        '\u00FF', '\u0178', '\u2044', '\u20AC', '\u2039', '\u203A', '\uFB01', '\uFB02',
        '\u2021', '\u00B7', '\u201A', '\u201E', '\u2030', '\u00C2', '\u00CA', '\u00C1',
        '\u00CB', '\u00C8', '\u00CD', '\u00CE', '\u00CF', '\u00CC', '\u00D3', '\u00D4',
        '\uF8FF', '\u00D2', '\u00DA', '\u00DB', '\u00D9', '\u0131', '\u02C6', '\u02DC',
        '\u00AF', '\u02D8', '\u02D9', '\u02DA', '\u00B8', '\u02DD', '\u02DB', '\u02C7'
    ];

    private static readonly Dictionary<char, byte> MacRomanEncoding = BuildMacRomanEncoding();

    private static Dictionary<char, byte> BuildMacRomanEncoding()
    {
        var map = new Dictionary<char, byte>(128);
        for (var index = 0; index < MacRomanHighCharacters.Length; index++)
        {
            map.TryAdd(MacRomanHighCharacters[index], (byte)(0x80 + index));
        }

        return map;
    }

    /// <summary>按 Mac Roman 编码名称；存在无法表示的字符时返回 null（调用方丢弃该记录）。</summary>
    private static byte[]? EncodeMacRoman(string value)
    {
        var bytes = new byte[value.Length];
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character < 0x80)
            {
                if (character is < ' ' or > '~')
                {
                    return null;
                }

                bytes[index] = (byte)character;
                continue;
            }

            if (!MacRomanEncoding.TryGetValue(character, out var encoded))
            {
                return null;
            }

            bytes[index] = encoded;
        }

        return bytes;
    }

    /// <summary>按 Mac Roman 解码名称；出现未映射字节（含控制字符）时返回 null。</summary>
    private static string? DecodeMacRoman(byte[] data)
    {
        var characters = new char[data.Length];
        for (var index = 0; index < data.Length; index++)
        {
            var value = data[index];
            if (value < 0x20)
            {
                return null;
            }

            characters[index] = value < 0x80 ? (char)value : MacRomanHighCharacters[value - 0x80];
        }

        return new string(characters);
    }
}
