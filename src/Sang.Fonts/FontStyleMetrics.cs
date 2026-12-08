using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts;

/// <summary>Font style and typographic metrics from the <c>OS/2</c> table.</summary>
/// <param name="Version">The OS/2 table version.</param>
/// <param name="WeightClass">The typographic weight class.</param>
/// <param name="WidthClass">The typographic width class.</param>
/// <param name="EmbeddingFlags">The font embedding flags.</param>
/// <param name="VendorId">The vendor ID, with trailing NUL padding removed.</param>
/// <param name="SelectionFlags">The font selection flags.</param>
/// <param name="TypographicAscender">The typographic ascender.</param>
/// <param name="TypographicDescender">The typographic descender.</param>
/// <param name="TypographicLineGap">The typographic line gap.</param>
/// <param name="WindowsAscent">The Windows clipping ascent.</param>
/// <param name="WindowsDescent">The Windows clipping descent.</param>
public sealed record Os2Metrics(
    ushort Version, ushort WeightClass, ushort WidthClass, ushort EmbeddingFlags,
    string VendorId, ushort SelectionFlags, short TypographicAscender, short TypographicDescender,
    short TypographicLineGap, ushort WindowsAscent, ushort WindowsDescent)
{
    /// <summary>Reads style metrics from the font's <c>OS/2</c> table.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The OS/2 metrics.</returns>
    /// <exception cref="InvalidDataException">The table is missing or malformed.</exception>
    /// <exception cref="NotSupportedException">The table version is not supported.</exception>
    public static Os2Metrics Read(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (!font.TryGetTable("OS/2", out var memory) || memory.Length < 78)
        {
            throw new InvalidDataException("The 'OS/2' table is missing or truncated.");
        }

        var data = memory.Span;
        var version = U16(data, 0);
        var minimumLength = version switch
        {
            0 => 78,
            1 => 86,
            2 or 3 or 4 => 96,
            5 => 100,
            _ => throw new NotSupportedException($"The 'OS/2' table version {version} is not supported.")
        };
        if (data.Length < minimumLength)
        {
            throw new InvalidDataException("The 'OS/2' table is truncated for its version.");
        }

        var vendor = data.Slice(58, 4);
        var vendorLength = vendor.IndexOf((byte)0);
        if (vendorLength < 0)
        {
            vendorLength = vendor.Length;
        }

        for (var index = 0; index < vendor.Length; index++)
        {
            if (index < vendorLength ? vendor[index] is < 0x20 or > 0x7E : vendor[index] != 0)
            {
                throw new InvalidDataException("The 'OS/2' vendor ID is not printable ASCII with optional trailing NUL padding.");
            }
        }

        return new Os2Metrics(version, U16(data, 4), U16(data, 6), U16(data, 8),
            Encoding.ASCII.GetString(vendor[..vendorLength]), U16(data, 62),
            I16(data, 68), I16(data, 70), I16(data, 72), U16(data, 74), U16(data, 76));
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static short I16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(data[offset..]);
}

/// <summary>PostScript metrics from the <c>post</c> table.</summary>
/// <param name="Format">The 16.16 fixed-point PostScript table format.</param>
/// <param name="ItalicAngle">The italic angle in degrees.</param>
/// <param name="UnderlinePosition">The underline position in font units.</param>
/// <param name="UnderlineThickness">The underline thickness in font units.</param>
/// <param name="IsFixedPitch">Whether the font has fixed-pitch glyphs.</param>
public sealed record PostMetrics(
    double Format, double ItalicAngle, short UnderlinePosition, short UnderlineThickness, bool IsFixedPitch)
{
    /// <summary>Reads the common header of the font's <c>post</c> table.</summary>
    /// <param name="font">The SFNT font.</param>
    /// <returns>The PostScript metrics.</returns>
    /// <exception cref="InvalidDataException">The table is missing or truncated.</exception>
    public static PostMetrics Read(SfntFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (!font.TryGetTable("post", out var memory) || memory.Length < 32)
        {
            throw new InvalidDataException("The 'post' table is missing or truncated.");
        }

        var data = memory.Span;
        return new PostMetrics(
            BinaryPrimitives.ReadUInt32BigEndian(data) / 65536.0,
            BinaryPrimitives.ReadInt32BigEndian(data[4..]) / 65536.0,
            BinaryPrimitives.ReadInt16BigEndian(data[8..]),
            BinaryPrimitives.ReadInt16BigEndian(data[10..]),
            BinaryPrimitives.ReadUInt32BigEndian(data[12..]) != 0);
    }
}
