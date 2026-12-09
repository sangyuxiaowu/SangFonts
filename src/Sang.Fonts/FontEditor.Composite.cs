using System.Buffers.Binary;

namespace Sang.Fonts;

public sealed partial class FontEditor
{
    private void CaptureTrueTypeGlyphs(TrueTypeGlyphReader reader)
    {
        var hasComposite = false;
        for (var glyphId = 0; glyphId < reader.GlyphCount; glyphId++)
        {
            var data = reader.GetGlyphData(glyphId).Span;
            if (data.Length >= 10 && BinaryPrimitives.ReadInt16BigEndian(data) == -1)
            {
                hasComposite = true;
                break;
            }
        }

        if (!hasComposite)
        {
            return;
        }

        var originals = new OriginalTrueTypeGlyph[reader.GlyphCount];
        for (var glyphId = 0; glyphId < originals.Length; glyphId++)
        {
            var data = reader.GetGlyphData(glyphId);
            var span = data.Span;
            var components = new List<CompositeComponent>();
            var componentEnd = 0;
            var canPreserve = true;
            if (span.Length >= 10 && BinaryPrimitives.ReadInt16BigEndian(span) == -1)
            {
                var position = 10;
                ushort flags;
                do
                {
                    flags = BinaryPrimitives.ReadUInt16BigEndian(span[position..]);
                    canPreserve &= (flags & ~0x0FFF) == 0;
                    var componentId = BinaryPrimitives.ReadUInt16BigEndian(span[(position + 2)..]);
                    components.Add(new CompositeComponent(position, componentId));
                    position += 4 + ((flags & 1) != 0 ? 4 : 2);
                    position += (flags & 0x0080) != 0 ? 8
                        : (flags & 0x0040) != 0 ? 4
                        : (flags & 0x0008) != 0 ? 2 : 0;
                }
                while ((flags & 0x0020) != 0);

                componentEnd = position;
            }

            var glyph = _glyphs[glyphId];
            originals[glyphId] = new OriginalTrueTypeGlyph(
                data, components.ToArray(), componentEnd, canPreserve, glyph.Outline, glyph.Metrics);
        }

        _originalTrueTypeGlyphs = originals;
    }

    private CompositePlan? CreateCompositePlan(bool rejectReservedFlags = true)
    {
        if (_originalTrueTypeGlyphs is not { } originals)
        {
            return null;
        }

        var newIds = new int[originals.Length];
        Array.Fill(newIds, -1);
        for (var index = 0; index < _glyphs.Count; index++)
        {
            if (_glyphs[index].SourceTrueTypeGlyphId is { } sourceId)
            {
                newIds[sourceId] = index;
            }
        }

        var valid = new sbyte[originals.Length];
        bool IsUnchanged(int sourceId)
        {
            if (valid[sourceId] != 0)
            {
                return valid[sourceId] > 0;
            }

            var currentId = newIds[sourceId];
            var original = originals[sourceId];
            var unchanged = currentId >= 0 &&
                ReferenceEquals(_glyphs[currentId].Outline, original.Outline) &&
                _glyphs[currentId].Metrics == original.Metrics;
            if (unchanged)
            {
                if (!original.CanPreserve)
                {
                    if (rejectReservedFlags)
                    {
                        throw new NotSupportedException("A composite glyph uses reserved component flags.");
                    }

                    valid[sourceId] = -1;
                    return false;
                }

                foreach (var component in original.Components)
                {
                    if (!IsUnchanged(component.GlyphId))
                    {
                        unchanged = false;
                        break;
                    }
                }
            }

            valid[sourceId] = unchanged ? (sbyte)1 : (sbyte)-1;
            return unchanged;
        }

        var preserve = new bool[originals.Length];
        void PreserveTree(int sourceId)
        {
            if (preserve[sourceId])
            {
                return;
            }

            preserve[sourceId] = true;
            foreach (var component in originals[sourceId].Components)
            {
                PreserveTree(component.GlyphId);
            }
        }

        for (var sourceId = 0; sourceId < originals.Length; sourceId++)
        {
            if (originals[sourceId].Components.Length != 0 && IsUnchanged(sourceId))
            {
                PreserveTree(sourceId);
            }
        }

        return new CompositePlan(originals, newIds, preserve);
    }

    private sealed record CompositeComponent(int Offset, int GlyphId);
    private sealed record OriginalTrueTypeGlyph(
        ReadOnlyMemory<byte> Data, CompositeComponent[] Components, int ComponentEnd,
        bool CanPreserve, GlyphOutline Outline, GlyphMetrics Metrics);

    private sealed class CompositePlan(
        OriginalTrueTypeGlyph[] originals, int[] newIds, bool[] preserve)
    {
        private readonly GlyphStatistics?[] _statistics = new GlyphStatistics?[originals.Length];

        internal bool ShouldPreserve(EditableGlyph glyph) =>
            glyph.SourceTrueTypeGlyphId is { } id && preserve[id];

        internal int GetMinimumX(EditableGlyph glyph)
        {
            var id = glyph.SourceTrueTypeGlyphId
                ?? throw new InvalidOperationException("The preserved glyph has no source ID.");
            return BinaryPrimitives.ReadInt16BigEndian(originals[id].Data.Span[2..]);
        }

        internal (byte[] Data, GlyphStatistics Statistics) Encode(EditableGlyph glyph)
        {
            var id = glyph.SourceTrueTypeGlyphId
                ?? throw new InvalidOperationException("The preserved glyph has no source ID.");
            var original = originals[id];
            var input = original.Data.Span;
            var stats = GetStatistics(id);
            if (input.IsEmpty)
            {
                return ([], stats);
            }

            if (original.Components.Length != 0)
            {
                var result = input[..original.ComponentEnd].ToArray();
                foreach (var component in original.Components)
                {
                    var flags = BinaryPrimitives.ReadUInt16BigEndian(result.AsSpan(component.Offset));
                    BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(component.Offset), (ushort)(flags & ~0x0100));
                    BinaryPrimitives.WriteUInt16BigEndian(
                        result.AsSpan(component.Offset + 2), checked((ushort)newIds[component.GlyphId]));
                }

                return (result, stats);
            }

            var contours = BinaryPrimitives.ReadInt16BigEndian(input);
            if (contours == 0 && input.Length < 12)
            {
                return (input.ToArray(), stats);
            }

            var instructionOffset = 10 + contours * 2;
            var instructionLength = BinaryPrimitives.ReadUInt16BigEndian(input[instructionOffset..]);
            var data = new byte[input.Length - instructionLength];
            input[..instructionOffset].CopyTo(data);
            input[(instructionOffset + 2 + instructionLength)..].CopyTo(data.AsSpan(instructionOffset + 2));
            return (data, stats);
        }

        private GlyphStatistics GetStatistics(int id)
        {
            if (_statistics[id] is { } cached)
            {
                return cached;
            }

            var original = originals[id];
            GlyphStatistics result;
            if (original.Components.Length != 0)
            {
                var points = 0;
                var contours = 0;
                var depth = 1;
                foreach (var component in original.Components)
                {
                    var child = GetStatistics(component.GlyphId);
                    points = checked(points + child.Points);
                    contours = checked(contours + child.Contours);
                    depth = Math.Max(depth, child.Depth + 1);
                }

                result = new GlyphStatistics(points, contours, original.Components.Length, depth);
            }
            else
            {
                var span = original.Data.Span;
                var contours = span.IsEmpty ? 0 : BinaryPrimitives.ReadInt16BigEndian(span);
                var points = contours == 0 ? 0 : BinaryPrimitives.ReadUInt16BigEndian(span[(10 + (contours - 1) * 2)..]) + 1;
                result = new GlyphStatistics(points, contours, 0, 0);
            }

            _statistics[id] = result;
            return result;
        }
    }

    private readonly record struct GlyphStatistics(int Points, int Contours, int Components, int Depth);
}
