using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Text;

namespace Sang.Fonts;

/// <summary>A decoded Unicode record from an OpenType name table.</summary>
/// <param name="NameId">The standard or custom name ID.</param>
/// <param name="PlatformId">The platform ID.</param>
/// <param name="EncodingId">The platform-specific encoding ID.</param>
/// <param name="LanguageId">The platform-specific language ID.</param>
/// <param name="Value">The decoded name.</param>
public sealed record FontNameRecord(
    ushort NameId, ushort PlatformId, ushort EncodingId, ushort LanguageId, string Value)
{
    /// <summary>Gets the BCP 47 language tag referenced by a format 1 name record, if present.</summary>
    public string? LanguageTag { get; init; }
}

/// <summary>Describes why an individual name record could not be decoded.</summary>
public enum FontNameIssueKind
{
    /// <summary>The record's encoding is not available or supported.</summary>
    UnsupportedEncoding,
    /// <summary>The record's bytes are invalid for its encoding.</summary>
    InvalidText
}

/// <summary>A name record omitted from the decoded records.</summary>
/// <param name="RecordIndex">The zero-based index in the source name table.</param>
/// <param name="PlatformId">The platform ID.</param>
/// <param name="EncodingId">The encoding ID.</param>
/// <param name="LanguageId">The language ID.</param>
/// <param name="NameId">The name ID.</param>
/// <param name="Kind">The reason the record was omitted.</param>
public sealed record FontNameIssue(
    int RecordIndex, ushort PlatformId, ushort EncodingId, ushort LanguageId, ushort NameId, FontNameIssueKind Kind);

/// <summary>Unicode names exposed by a font's <c>name</c> table.</summary>
public sealed class FontNames
{
    /// <summary>Default limit for the sum of referenced name and language-tag string lengths.</summary>
    public const int DefaultMaxReferencedStringBytes = 16 * 1024 * 1024;

    private static readonly Encoding Utf16BigEndian = new UnicodeEncoding(true, false, true);
    private readonly ReadOnlyCollection<FontNameRecord> _records;
    private readonly ReadOnlyCollection<FontNameIssue> _issues;

    static FontNames() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private FontNames(List<FontNameRecord> records, List<FontNameIssue> issues)
    {
        _records = records.AsReadOnly();
        _issues = issues.AsReadOnly();
    }

    /// <summary>Gets the decoded Unicode name records in their source order.</summary>
    public IReadOnlyList<FontNameRecord> Records => _records;

    /// <summary>Gets records omitted because their encoding or text could not be decoded.</summary>
    public IReadOnlyList<FontNameIssue> Issues => _issues;

    /// <summary>Reads supported Unicode, Windows, ISO, and Macintosh name records from a font.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The decoded name records.</returns>
    /// <exception cref="InvalidDataException">The name table is missing or malformed.</exception>
    /// <exception cref="NotSupportedException">The format or total referenced string size is unsupported.</exception>
    public static FontNames Read(SfntFont font) => Read(font, DefaultMaxReferencedStringBytes);

    /// <summary>Reads font names with a limit on the total referenced string bytes.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <param name="maxReferencedStringBytes">Maximum sum of record and language-tag byte lengths.</param>
    /// <returns>The decoded name records.</returns>
    /// <exception cref="InvalidDataException">The name table is missing or malformed.</exception>
    /// <exception cref="NotSupportedException">The format or total referenced string size is unsupported.</exception>
    public static FontNames Read(SfntFont font, int maxReferencedStringBytes)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferencedStringBytes);
        if (!font.TryGetTable("name", out var memory) || memory.Length < 6)
        {
            throw new InvalidDataException("The 'name' table is missing or truncated.");
        }

        var data = memory.Span;
        var format = U16(data, 0);
        if (format is not (0 or 1))
        {
            throw new NotSupportedException($"The 'name' table format {format} is not supported.");
        }

        var count = U16(data, 2);
        var storageOffset = U16(data, 4);
        var recordsEnd = 6 + count * 12;
        if (recordsEnd > data.Length || storageOffset < recordsEnd || storageOffset > data.Length)
        {
            throw new InvalidDataException("The 'name' table records or string storage are invalid.");
        }

        var languageCount = 0;
        if (format == 1)
        {
            if (recordsEnd + 2 > storageOffset)
            {
                throw new InvalidDataException("The 'name' language-tag records are truncated.");
            }

            languageCount = U16(data, recordsEnd);
            if (recordsEnd + 2 + languageCount * 4 > storageOffset)
            {
                throw new InvalidDataException("The 'name' language-tag records are truncated.");
            }
        }

        long referencedBytes = 0;
        for (var index = 0; index < count; index++)
        {
            var record = 6 + index * 12;
            var length = U16(data, record + 8);
            var start = storageOffset + U16(data, record + 10);
            if (start > data.Length || length > data.Length - start)
            {
                throw new InvalidDataException("A 'name' record points outside the string storage.");
            }

            referencedBytes += length;
            if (referencedBytes > maxReferencedStringBytes)
            {
                throw new NotSupportedException("The 'name' table exceeds the referenced string size limit.");
            }
        }

        for (var index = 0; index < languageCount; index++)
        {
            var record = recordsEnd + 2 + index * 4;
            var length = U16(data, record);
            var start = storageOffset + U16(data, record + 2);
            if ((length & 1) != 0 || start > data.Length || length > data.Length - start)
            {
                throw new InvalidDataException("A 'name' language tag points outside the string storage.");
            }

            referencedBytes += length;
            if (referencedBytes > maxReferencedStringBytes)
            {
                throw new NotSupportedException("The 'name' table exceeds the referenced string size limit.");
            }
        }

        var languageTags = Array.Empty<string>();
        if (format == 1)
        {
            languageTags = new string[languageCount];
            for (var index = 0; index < languageTags.Length; index++)
            {
                var tagRecord = recordsEnd + 2 + index * 4;
                var length = U16(data, tagRecord);
                var offset = U16(data, tagRecord + 2);
                languageTags[index] = DecodeUtf16(data, storageOffset, offset, length);
            }
        }

        var records = new List<FontNameRecord>();
        var issues = new List<FontNameIssue>();
        for (var index = 0; index < count; index++)
        {
            var offset = 6 + index * 12;
            var platform = U16(data, offset);
            var encoding = U16(data, offset + 2);
            var language = U16(data, offset + 4);
            var nameId = U16(data, offset + 6);
            var length = U16(data, offset + 8);
            var stringOffset = storageOffset + U16(data, offset + 10);
            if (stringOffset > data.Length || length > data.Length - stringOffset)
            {
                throw new InvalidDataException("A 'name' record points outside the string storage.");
            }

            string? languageTag = null;
            if (format == 1 && language >= 0x8000)
            {
                var tagIndex = language - 0x8000;
                if (tagIndex >= languageTags.Length)
                {
                    throw new InvalidDataException("A 'name' record references a missing language tag.");
                }

                languageTag = languageTags[tagIndex];
            }

            if (platform == 1 && encoding == 25)
            {
                if (format == 0 && language >= 0x8000)
                {
                    throw new InvalidDataException("A 'name' record references a missing language tag.");
                }

                try
                {
                    var decoded = MacChineseSimplified.Decode(data.Slice(stringOffset, length));
                    if (HasUnusableControl(decoded))
                    {
                        issues.Add(new FontNameIssue(index, platform, encoding, language, nameId, FontNameIssueKind.InvalidText));
                        continue;
                    }

                    records.Add(new FontNameRecord(nameId, platform, encoding, language, decoded)
                    {
                        LanguageTag = languageTag
                    });
                }
                catch (DecoderFallbackException)
                {
                    issues.Add(new FontNameIssue(index, platform, encoding, language, nameId, FontNameIssueKind.InvalidText));
                }

                continue;
            }

            var nameEncoding = GetEncoding(platform, encoding);
            if (nameEncoding is null)
            {
                issues.Add(new FontNameIssue(index, platform, encoding, language, nameId, FontNameIssueKind.UnsupportedEncoding));
                continue;
            }

            if (format == 0 && language >= 0x8000)
            {
                throw new InvalidDataException("A 'name' record references a missing language tag.");
            }

            try
            {
                var value = nameEncoding.GetString(data.Slice(stringOffset, length));
                records.Add(new FontNameRecord(nameId, platform, encoding, language, value)
                {
                    LanguageTag = languageTag
                });
            }
            catch (DecoderFallbackException)
            {
                issues.Add(new FontNameIssue(index, platform, encoding, language, nameId, FontNameIssueKind.InvalidText));
            }
        }

        return new FontNames(records, issues);
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static bool HasUnusableControl(string value)
    {
        // Mac OS Chinese Simplified uses the standard control characters, and real fonts put
        // a tab between the vendor and the typeface in name ID 3. Line breaks are kept too:
        // copyright and license descriptions are commonly multi-line, and dropping the whole
        // record loses far more than a control character. Everything else stays out of the
        // decoded value so callers never receive it in a name.
        foreach (var character in value)
        {
            if (char.IsControl(character) && !IsAllowedNameControl(character))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsAllowedNameControl(char character) => character is '\t' or '\n' or '\r';

    private static string DecodeUtf16(ReadOnlySpan<byte> data, int storageOffset, int offset, int length)
    {
        var start = storageOffset + offset;
        if ((length & 1) != 0 || start > data.Length || length > data.Length - start)
        {
            throw new InvalidDataException("A 'name' language tag points outside the string storage.");
        }

        try
        {
            return Utf16BigEndian.GetString(data.Slice(start, length));
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("A 'name' language tag contains invalid UTF-16.", error);
        }
    }

    private static Encoding? GetEncoding(ushort platform, ushort encoding)
    {
        if (platform == 0 || platform == 3 && encoding is 0 or 1 or 10)
        {
            return Utf16BigEndian;
        }

        var codePage = (platform, encoding) switch
        {
            (1, 0) => 10000,
            (1, 1) => 10001,
            (1, 2) => 10002,
            (1, 3) => 10003,
            (1, 4) => 10004,
            (1, 5) => 10005,
            (1, 6) => 10006,
            (1, 7) => 10007,
            // (1, 25) Mac Chinese Simplified is handled by <see cref="MacChineseSimplified"/>:
            // Windows code page 10008 disagrees with Apple's mapping at six code points.
            (2, 0) => 20127,
            (2, 1) => 1201,
            (2, 2) => 28591,
            (3, 2) => 932,
            (3, 3) => 936,
            (3, 4) => 950,
            (3, 5) => 1361,
            _ => 0
        };
        if (codePage == 0)
        {
            return null;
        }

        try
        {
            return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
