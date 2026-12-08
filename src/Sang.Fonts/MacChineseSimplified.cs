using System.Text;

namespace Sang.Fonts;

/// <summary>
/// Decodes Mac OS Chinese Simplified (Macintosh platform, encoding 25) name strings.
/// </summary>
/// <remarks>
/// Apple's mapping file <c>CHINSIMP.TXT</c> defines 131 one-byte codes and 7,480 two-byte
/// codes in the lead range 0xA1-0xF7 and trail range 0xA1-0xFE. The full 8,178-cell grid is
/// tracked in a 1,023-byte definition bitmap so codes Apple leaves undefined are rejected
/// instead of being accepted by a more permissive GBK decoder. GBK supplies the base mapping
/// (EUC-CN is a subset of GBK), eighteen codes are overridden where GBK disagrees with Apple,
/// and ten of those expand to a base character plus the U+F87E vertical-form variant.
/// </remarks>
internal static class MacChineseSimplified
{
    private const int FirstLeadByte = 0xA1;
    private const int LastLeadByte = 0xF7;
    private const int FirstTrailByte = 0xA1;
    private const int TrailByteCount = 0xFE - 0xA1 + 1;
    private const int TwoByteCodeCount = (LastLeadByte - FirstLeadByte + 1) * TrailByteCount;

    /// <summary>The 8,178 codes Apple defines, one bit per (lead, trail) cell, most significant bit first.</summary>
    private const string DefinedTwoByteCodesHex =
        "FFFFFFFFFFFFFFFFFFFFFFFC0003FFFFFFFFFFFF3FF3FFCFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF800FF"
        + "FFFFFFFFFFFFFFFFFFFC03FFFFFC03FFFFFFFFFFFFE00FFFFFFFF8000FFFFFFFF8003FFFFFFFC3FFFFFFFFE000001FFF"
        + "FFFFFFFFFFFFFFFE00000000000000000000000000000000000000000000000000000000000000000000000000000000"
        + "00000000000000000000000000000000000000000000000000000000000000003FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF83FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFC0";

    private static readonly byte[] DefinedTwoByteCodes = Convert.FromHexString(DefinedTwoByteCodesHex);

    private static readonly Encoding Gbk;

    private static readonly Dictionary<int, string> TwoByteOverrides = new()
    {
        [0xA1AB] = "\u301C", // WAVE DASH, GBK maps to U+FF5E
        [0xA1AD] = "\u22EF", // MIDLINE HORIZONTAL ELLIPSIS, GBK maps to U+2026
        [0xA1E9] = "\u00A2", // CENT SIGN, GBK maps to U+FFE0
        [0xA1EA] = "\u00A3", // POUND SIGN, GBK maps to U+FFE1
        [0xA3A4] = "\u00A5", // YEN SIGN, GBK maps to U+FFE5
        [0xA3FE] = "\u203E", // OVERLINE, GBK maps to U+FFE3
        [0xA6D9] = "\uFF0C\uF87E", // FULLWIDTH COMMA plus vertical form, undefined in GBK
        [0xA6DA] = "\u3002\uF87E", // IDEOGRAPHIC FULL STOP plus vertical form, undefined in GBK
        [0xA6DB] = "\u3001\uF87E", // IDEOGRAPHIC COMMA plus vertical form, undefined in GBK
        [0xA6DC] = "\uFF1A\uF87E", // FULLWIDTH COLON plus vertical form, undefined in GBK
        [0xA6DD] = "\uFF1B\uF87E", // FULLWIDTH SEMICOLON plus vertical form, undefined in GBK
        [0xA6DE] = "\uFF01\uF87E", // FULLWIDTH EXCLAMATION MARK plus vertical form, undefined in GBK
        [0xA6DF] = "\uFF1F\uF87E", // FULLWIDTH QUESTION MARK plus vertical form, undefined in GBK
        [0xA6EC] = "\u3016\uF87E", // LEFT TORTOISE SHELL BRACKET plus vertical form, undefined in GBK
        [0xA6ED] = "\u3017\uF87E", // RIGHT TORTOISE SHELL BRACKET plus vertical form, undefined in GBK
        [0xA6F3] = "\u22EF\uF87E", // MIDLINE HORIZONTAL ELLIPSIS plus vertical form, undefined in GBK
        [0xA8BC] = "\u1E3F", // LATIN SMALL LETTER M WITH ACUTE, undefined in GBK
        [0xA8BF] = "\u01F9"  // LATIN SMALL LETTER N WITH GRAVE, undefined in GBK
    };

    private static readonly Dictionary<byte, string> OneByteOverrides = new()
    {
        [0x80] = "\u00FC\uF87F", // LATIN SMALL LETTER U WITH DIAERESIS plus Apple's variant
        [0x81] = "\uF880",
        [0x82] = "\uF881",
        [0xA0] = "\u00A0",
        [0xFD] = "\u00A9",
        [0xFE] = "\u2122",
        [0xFF] = "\u2026"
    };

    static MacChineseSimplified()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    /// <summary>Decodes Apple's mapping, including the control characters the table omits.</summary>
    /// <param name="data">The raw name bytes.</param>
    /// <returns>The decoded text.</returns>
    /// <exception cref="DecoderFallbackException">The bytes are not defined by Apple's mapping.</exception>
    internal static string Decode(ReadOnlySpan<byte> data)
    {
        var builder = new StringBuilder(data.Length);
        for (var index = 0; index < data.Length;)
        {
            var value = data[index];
            if (value < 0x80)
            {
                // CHINSIMP.TXT omits 0x00-0x1F and 0x7F because the standard UTC tables do;
                // the header states the encoding uses the standard control characters there.
                builder.Append((char)value);
                index++;
                continue;
            }

            if (OneByteOverrides.TryGetValue(value, out var oneByte))
            {
                builder.Append(oneByte);
                index++;
                continue;
            }

            if (value is >= 0x83 and <= 0x9F)
            {
                builder.Append((char)value); // C1 controls, added to the table in its c02 revision
                index++;
                continue;
            }

            if (value is < 0xA1 or > LastLeadByte)
            {
                throw new DecoderFallbackException(
                    $"The Mac Chinese Simplified value 0x{value:X2} is not a defined lead byte.");
            }

            if (index + 1 >= data.Length)
            {
                throw new DecoderFallbackException(
                    $"The Mac Chinese Simplified value 0x{value:X2} is a lead byte without a trail byte.");
            }

            var trail = data[index + 1];
            if (trail is < 0xA1 or > 0xFE)
            {
                throw new DecoderFallbackException(
                    $"The Mac Chinese Simplified value 0x{value:X2} 0x{trail:X2} is not a valid sequence.");
            }

            var code = (value << 8) | trail;
            if (!IsDefinedTwoByteCode(value, trail))
            {
                throw new DecoderFallbackException(
                    $"The Mac Chinese Simplified value 0x{value:X2} 0x{trail:X2} is not defined by Apple's mapping.");
            }

            if (TwoByteOverrides.TryGetValue(code, out var mapped))
            {
                builder.Append(mapped);
            }
            else
            {
                builder.Append(Gbk.GetString(data.Slice(index, 2)));
            }

            index += 2;
        }

        return builder.ToString();
    }

    private static bool IsDefinedTwoByteCode(int lead, int trail)
    {
        var cell = (lead - FirstLeadByte) * TrailByteCount + (trail - FirstTrailByte);
        return cell >= 0 && cell < TwoByteCodeCount &&
            (DefinedTwoByteCodes[cell >> 3] & (0x80 >> (cell & 7))) != 0;
    }
}
