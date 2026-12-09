using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    /// <summary>Sets the <c>head.fontRevision</c> value, rounded to the nearest 16.16 unit.</summary>
    /// <param name="fontRevision">The signed 16.16 font revision as a decimal value.</param>
    /// <exception cref="ArgumentOutOfRangeException">The revision is non-finite or outside the 16.16 range.</exception>
    public void SetFontRevision(double fontRevision)
    {
        var fixedValue = Math.Round(fontRevision * 65536d, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(fontRevision) || !double.IsFinite(fixedValue) ||
            fixedValue < int.MinValue || fixedValue > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(fontRevision));
        }

        BinaryPrimitives.WriteInt32BigEndian(_headTemplate.AsSpan(4, 4), (int)fixedValue);
    }

    /// <summary>Sets the OS/2 Unicode code-page range bit fields.</summary>
    /// <param name="range1">The first 32-bit code-page range.</param>
    /// <param name="range2">The second 32-bit code-page range.</param>
    /// <remarks>A version 0 OS/2 table is promoted to version 1 when the font is built.</remarks>
    public void SetCodePageRanges(uint range1, uint range2) =>
        _codePageRanges = (range1, range2);

    /// <summary>Sets the OS/2 <c>fsSelection</c> bit field without interpreting its flags.</summary>
    /// <param name="flags">The 16-bit selection flags.</param>
    public void SetFontSelectionFlags(ushort flags) =>
        _fontSelectionFlags = flags;

    /// <summary>Sets name ID 5 in all supported editable name records.</summary>
    /// <param name="versionString">The single-line font version string.</param>
    /// <exception cref="ArgumentException">The version string is blank, contains controls, or is too long.</exception>
    /// <exception cref="NotSupportedException">An undecodable Unicode version name cannot be safely replaced.</exception>
    public void SetVersionString(string versionString)
    {
        ValidateMetadataName(versionString, nameof(versionString));
        if (_opaqueNameRecords.Any(record =>
            (record.PlatformId == 0 || record.PlatformId == 3 && record.EncodingId is 0 or 1 or 10) &&
            record.NameId == 5))
        {
            throw new NotSupportedException("An undecodable Unicode version name cannot be safely replaced.");
        }

        var updated = _nameRecords.Select(record =>
            record.NameId == 5 ? record with { Value = versionString } : record).ToList();
        AddMissingName(updated, 5, versionString);
        _nameRecords = updated;

        var macRomanVersion = EncodeMacRoman(versionString);
        var opaque = new List<OpaqueNameRecord>(_opaqueNameRecords.Count);
        foreach (var record in _opaqueNameRecords)
        {
            if (record.PlatformId == 1 && record.EncodingId == 0 && record.NameId == 5)
            {
                if (macRomanVersion is not null)
                {
                    opaque.Add(record with { Data = macRomanVersion });
                }
            }
            else
            {
                opaque.Add(record);
            }
        }

        _opaqueNameRecords = opaque;
    }

    /// <summary>Changes the subfamily name and updates derived full, PostScript, and unique names.</summary>
    /// <param name="subfamilyName">The new single-line subfamily name.</param>
    /// <exception cref="ArgumentException">The subfamily name is blank, contains controls, or is too long.</exception>
    /// <exception cref="NotSupportedException">An undecodable Unicode name cannot be safely renamed.</exception>
    public void RenameSubfamily(string subfamilyName)
    {
        ValidateMetadataName(subfamilyName, nameof(subfamilyName));
        if (_opaqueNameRecords.Any(record =>
            (record.PlatformId == 0 || record.PlatformId == 3 && record.EncodingId is 0 or 1 or 10) &&
            record.NameId is 2 or 3 or 4 or 6 or 17 or 18))
        {
            throw new NotSupportedException("An undecodable Unicode name cannot be safely renamed.");
        }

        var fullName = $"{FamilyName} {subfamilyName}";
        var postScriptName = ToPostScriptName(fullName);
        var previousPostScriptName = _nameRecords.FirstOrDefault(record => record.NameId == 6)?.Value;
        var previousUniqueId = _nameRecords.FirstOrDefault(record => record.NameId == 3)?.Value;
        var uniqueId = RewriteUniqueName(previousUniqueId, previousPostScriptName, postScriptName);
        var updated = _nameRecords.Select(record => record.NameId switch
        {
            2 or 17 => record with { Value = subfamilyName },
            3 => uniqueId is null ? record : record with { Value = uniqueId },
            4 or 18 => record with { Value = fullName },
            6 => record with { Value = postScriptName },
            _ => record
        }).ToList();
        AddMissingName(updated, 2, subfamilyName);
        AddMissingName(updated, 4, fullName);
        AddMissingName(updated, 6, postScriptName);
        AddMissingName(updated, 17, subfamilyName);
        _nameRecords = updated;
        _opaqueNameRecords = RenameOpaqueMacRomanRecords(
            FamilyName, subfamilyName, fullName, postScriptName, previousPostScriptName, uniqueId);
    }

    private static void ValidateMetadataName(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) ||
            Encoding.BigEndianUnicode.GetByteCount(value) > ushort.MaxValue - 128)
        {
            throw new ArgumentException("The font name is blank, contains invalid characters, or is too long.", parameterName);
        }
    }
}
