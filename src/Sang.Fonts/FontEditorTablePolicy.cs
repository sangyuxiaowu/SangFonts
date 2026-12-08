namespace Sang.Fonts;

/// <summary>Controls explicit handling of additional source tables during editing.</summary>
public enum FontEditorTablePolicy
{
    /// <summary>Reject additional tables, as in the original editor API.</summary>
    Reject,

    /// <summary>Preserve OpenType kern version 0, format 0 tables and reject other additional tables.</summary>
    Preserve,

    /// <summary>Preserve supported kern tables, discard optional device, bitmap, metadata and hint tables, and discard glyph hinting.</summary>
    /// <remarks>
    /// Discards VDMX, hdmx, EBDT, EBLC, meta, cvt, fpgm and prep, and accepts TrueType fonts with glyph
    /// instructions by dropping them. Rendering changes: small-size advances come from grid fitting,
    /// so line breaking can differ even though hmtx advance values are unchanged. CFF hint operators still fail.
    /// </remarks>
    Drop
}

