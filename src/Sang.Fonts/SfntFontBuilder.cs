namespace Sang.Fonts;

/// <summary>Accumulates table changes before creating an immutable SFNT container.</summary>
public sealed class SfntFontBuilder
{
    private readonly SfntFont _source;
    private readonly Dictionary<string, ReadOnlyMemory<byte>?> _changes = new(StringComparer.Ordinal);

    /// <summary>Creates a builder for a new container with the given scaler type.</summary>
    /// <param name="kind">The SFNT container kind.</param>
    public SfntFontBuilder(SfntContainerKind kind)
        : this(SfntFont.Create(kind, []))
    {
    }

    /// <summary>Creates a builder based on an existing container.</summary>
    /// <param name="source">The container whose unmodified tables are retained.</param>
    public SfntFontBuilder(SfntFont source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

    /// <summary>Adds or replaces a table. The supplied bytes are copied.</summary>
    /// <param name="tag">The four-character table tag.</param>
    /// <param name="data">The table bytes.</param>
    public void SetTable(string tag, ReadOnlyMemory<byte> data)
    {
        SfntFont.ValidateTag(tag);
        _changes[tag] = data.ToArray();
    }

    /// <summary>Removes a table if present.</summary>
    /// <param name="tag">The four-character table tag.</param>
    public void RemoveTable(string tag)
    {
        SfntFont.ValidateTag(tag);
        _changes[tag] = null;
    }

    /// <summary>Creates a snapshot. Later changes do not modify previous snapshots.</summary>
    /// <returns>The new immutable container.</returns>
    public SfntFont Build() => _source.ApplyTableChanges(_changes);
}
