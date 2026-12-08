namespace Sang.Fonts;

internal sealed class GlyphWorkBudget(long remaining)
{
    private long _remaining = remaining;

    internal void Consume(int amount)
    {
        if (amount > _remaining)
        {
            throw new NotSupportedException("The font exceeds the aggregate glyph outline work limit.");
        }

        _remaining -= amount;
    }
}
