using System.Buffers.Binary;

namespace Sang.Fonts;

internal static class Woff2GlyfDecoder
{
    private const int HeaderSize = 36;
    private const ushort OverlapBitmapFlag = 1;
    private const ushort MoreComponentsFlag = 0x0020;
    private const ushort ArgWordsFlag = 0x0001;
    private const ushort ScaleFlag = 0x0008;
    private const ushort XyScaleFlag = 0x0040;
    private const ushort MatrixFlag = 0x0080;
    private const ushort InstructionsFlag = 0x0100;
    private const ushort GlyphId24BitFlag = 0x8000;

    internal static (byte[] Glyf, byte[] Loca, int IndexFormat) Decode(
        ReadOnlySpan<byte> data,
        ushort expectedGlyphCount,
        uint locaOriginalLength,
        int maxGlyfBytes)
    {
        if (data.Length < HeaderSize)
        {
            throw new InvalidDataException("The transformed WOFF2 'glyf' table is truncated.");
        }

        var version = ReadUInt16(data, 0);
        var optionFlags = ReadUInt16(data, 2);
        var glyphCount = ReadUInt16(data, 4);
        var indexFormat = ReadUInt16(data, 6);
        if (version != 0 || (optionFlags & ~OverlapBitmapFlag) != 0 ||
            glyphCount != expectedGlyphCount || indexFormat > 1)
        {
            throw new InvalidDataException("The transformed WOFF2 'glyf' header is invalid.");
        }

        var sizes = new int[7];
        long streamLength = HeaderSize;
        for (var index = 0; index < sizes.Length; index++)
        {
            var size = ReadUInt32(data, 8 + index * 4);
            if (size > int.MaxValue)
            {
                throw new InvalidDataException("A transformed WOFF2 'glyf' stream exceeds the supported size.");
            }

            sizes[index] = (int)size;
            streamLength += size;
        }

        var overlapLength = (optionFlags & OverlapBitmapFlag) != 0 ? (glyphCount + 7) / 8 : 0;
        if (streamLength + overlapLength != data.Length)
        {
            throw new InvalidDataException("The transformed WOFF2 'glyf' stream lengths are inconsistent.");
        }

        var position = HeaderSize;
        var nContours = new Cursor(data.Slice(position, sizes[0]));
        position += sizes[0];
        var nPoints = new Cursor(data.Slice(position, sizes[1]));
        position += sizes[1];
        var flags = new Cursor(data.Slice(position, sizes[2]));
        position += sizes[2];
        var glyphStream = new Cursor(data.Slice(position, sizes[3]));
        position += sizes[3];
        var compositeStream = new Cursor(data.Slice(position, sizes[4]));
        position += sizes[4];
        var bboxData = data.Slice(position, sizes[5]);
        var bboxBitmapLength = checked(((glyphCount + 31) / 32) * 4);
        if (bboxData.Length < bboxBitmapLength)
        {
            throw new InvalidDataException("The transformed WOFF2 'glyf' bbox bitmap is truncated.");
        }

        var bboxBitmap = bboxData[..bboxBitmapLength];
        var bboxStream = new Cursor(bboxData[bboxBitmapLength..]);
        position += sizes[5];
        var instructionStream = new Cursor(data.Slice(position, sizes[6]));
        position += sizes[6];
        var overlapBitmap = data.Slice(position, overlapLength);

        using var glyf = new MemoryStream();
        var offsets = new uint[glyphCount + 1];
        for (var glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            offsets[glyphId] = (uint)glyf.Length;
            var contourCount = nContours.ReadInt16("contour count");
            if (contourCount == 0)
            {
                if (GetBit(bboxBitmap, glyphId))
                {
                    throw new InvalidDataException("An empty transformed glyph has an explicit bbox.");
                }

                continue;
            }

            short xMin;
            short yMin;
            short xMax;
            short yMax;
            var glyphBytes = contourCount > 0
                ? DecodeSimpleGlyph(
                    glyphId, contourCount, ref nPoints, ref flags, ref glyphStream,
                    ref instructionStream, ref bboxStream, bboxBitmap, overlapBitmap,
                    out xMin, out yMin, out xMax, out yMax)
                : contourCount == -1
                    ? DecodeCompositeGlyph(
                        ref compositeStream, ref glyphStream, ref instructionStream,
                        ref bboxStream, bboxBitmap, glyphId,
                        out xMin, out yMin, out xMax, out yMax)
                    : throw new InvalidDataException("A transformed glyph has an invalid contour count.");

            var nextLength = (glyf.Length + 10 + glyphBytes.Length + 1) & ~1L;
            if (((nextLength + 3) & ~3L) > maxGlyfBytes)
            {
                throw new InvalidDataException("The WOFF2 reconstructed SFNT exceeds the decompressed size limit.");
            }

            WriteInt16(glyf, contourCount);
            WriteInt16(glyf, xMin);
            WriteInt16(glyf, yMin);
            WriteInt16(glyf, xMax);
            WriteInt16(glyf, yMax);
            glyf.Write(glyphBytes);
            if ((glyf.Length & 1) != 0)
            {
                glyf.WriteByte(0);
            }
        }

        offsets[glyphCount] = (uint)glyf.Length;
        if (nContours.Remaining != 0 || nPoints.Remaining != 0 || flags.Remaining != 0 ||
            glyphStream.Remaining != 0 || compositeStream.Remaining != 0 ||
            bboxStream.Remaining != 0 || instructionStream.Remaining != 0)
        {
            throw new InvalidDataException("The transformed WOFF2 'glyf' streams contain unused bytes.");
        }

        var expectedLocaLength = checked((uint)(glyphCount + 1) * (indexFormat == 0 ? 2u : 4u));
        if (locaOriginalLength != expectedLocaLength)
        {
            throw new InvalidDataException("The transformed WOFF2 'loca' original length is invalid.");
        }

        var loca = new byte[(int)expectedLocaLength];
        for (var index = 0; index < offsets.Length; index++)
        {
            if (indexFormat == 0)
            {
                if ((offsets[index] & 1) != 0 || offsets[index] / 2 > ushort.MaxValue)
                {
                    throw new InvalidDataException("The reconstructed WOFF2 'loca' offsets exceed short format.");
                }

                BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(index * 2), (ushort)(offsets[index] / 2));
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(index * 4), offsets[index]);
            }
        }

        return (glyf.ToArray(), loca, indexFormat);
    }

    private static byte[] DecodeSimpleGlyph(
        int glyphId,
        short contourCount,
        ref Cursor nPoints,
        ref Cursor flags,
        ref Cursor glyphStream,
        ref Cursor instructionStream,
        ref Cursor bboxStream,
        ReadOnlySpan<byte> bboxBitmap,
        ReadOnlySpan<byte> overlapBitmap,
        out short xMin,
        out short yMin,
        out short xMax,
        out short yMax)
    {
        var endpoints = new ushort[contourCount];
        var totalPoints = 0;
        for (var contour = 0; contour < contourCount; contour++)
        {
            var pointCount = nPoints.Read255UInt16("contour point count");
            if (pointCount == 0 || totalPoints > ushort.MaxValue - pointCount)
            {
                throw new InvalidDataException("A transformed glyph has an invalid point count.");
            }

            totalPoints += pointCount;
            endpoints[contour] = (ushort)(totalPoints - 1);
        }

        var tripletFlags = flags.ReadBytes(totalPoints, "point flags").ToArray();
        var xCoordinates = new short[totalPoints];
        var yCoordinates = new short[totalPoints];
        var x = 0;
        var y = 0;
        for (var point = 0; point < totalPoints; point++)
        {
            var flag = tripletFlags[point];
            var index = flag & 0x7F;
            var byteCount = index < 84 ? 1 : index < 120 ? 2 : index < 124 ? 3 : 4;
            var triplet = glyphStream.ReadBytes(byteCount, "coordinate triplet");
            DecodeTriplet(index, triplet, out var dx, out var dy);
            x = checked(x + dx);
            y = checked(y + dy);
            if (x is < short.MinValue or > short.MaxValue || y is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("A reconstructed WOFF2 glyph coordinate exceeds Int16.");
            }

            xCoordinates[point] = (short)x;
            yCoordinates[point] = (short)y;
        }

        var instructionLength = glyphStream.Read255UInt16("instruction length");
        var instructions = instructionStream.ReadBytes(instructionLength, "glyph instructions").ToArray();
        var bboxSet = GetBit(bboxBitmap, glyphId);
        if (bboxSet)
        {
            (xMin, yMin, xMax, yMax) = ReadBounds(ref bboxStream);
        }
        else
        {
            xMin = xMax = xCoordinates[0];
            yMin = yMax = yCoordinates[0];
            for (var point = 1; point < totalPoints; point++)
            {
                xMin = Math.Min(xMin, xCoordinates[point]);
                yMin = Math.Min(yMin, yCoordinates[point]);
                xMax = Math.Max(xMax, xCoordinates[point]);
                yMax = Math.Max(yMax, yCoordinates[point]);
            }
        }

        using var output = new MemoryStream();
        foreach (var endpoint in endpoints)
        {
            WriteUInt16(output, endpoint);
        }

        WriteUInt16(output, (ushort)instructions.Length);
        output.Write(instructions);
        for (var point = 0; point < totalPoints; point++)
        {
            var flag = (tripletFlags[point] & 0x80) == 0 ? (byte)1 : (byte)0;
            if (point == 0 && overlapBitmap.Length != 0 && GetBit(overlapBitmap, glyphId))
            {
                flag |= 0x40;
            }

            output.WriteByte(flag);
        }

        WriteCoordinates(output, xCoordinates);
        WriteCoordinates(output, yCoordinates);
        return output.ToArray();
    }

    private static byte[] DecodeCompositeGlyph(
        ref Cursor compositeStream,
        ref Cursor glyphStream,
        ref Cursor instructionStream,
        ref Cursor bboxStream,
        ReadOnlySpan<byte> bboxBitmap,
        int glyphId,
        out short xMin,
        out short yMin,
        out short xMax,
        out short yMax)
    {
        if (!GetBit(bboxBitmap, glyphId))
        {
            throw new InvalidDataException("A transformed composite glyph has no explicit bbox.");
        }

        (xMin, yMin, xMax, yMax) = ReadBounds(ref bboxStream);
        using var output = new MemoryStream();
        ushort componentFlags;
        var hasInstructions = false;
        var componentCount = 0;
        do
        {
            if (++componentCount > compositeStream.Remaining / 4 + 1)
            {
                throw new InvalidDataException("A transformed composite glyph has too many components.");
            }

            var start = compositeStream.Position;
            componentFlags = compositeStream.ReadUInt16("component flags");
            hasInstructions |= (componentFlags & InstructionsFlag) != 0;
            if ((componentFlags & GlyphId24BitFlag) != 0)
            {
                throw new NotSupportedException("24-bit glyph IDs in transformed WOFF2 composites are not supported.");
            }

            var argumentLength = (componentFlags & ArgWordsFlag) != 0 ? 4 : 2;
            var transformLength = (componentFlags & MatrixFlag) != 0
                ? 8
                : (componentFlags & XyScaleFlag) != 0
                    ? 4
                    : (componentFlags & ScaleFlag) != 0 ? 2 : 0;
            compositeStream.ReadBytes(2 + argumentLength + transformLength, "component data");
            output.Write(compositeStream.Slice(start, compositeStream.Position - start));
        }
        while ((componentFlags & MoreComponentsFlag) != 0);

        if (hasInstructions)
        {
            var instructionLength = glyphStream.Read255UInt16("composite instruction length");
            WriteUInt16(output, (ushort)instructionLength);
            output.Write(instructionStream.ReadBytes(instructionLength, "composite instructions"));
        }

        return output.ToArray();
    }

    private static void DecodeTriplet(int flag, ReadOnlySpan<byte> data, out int dx, out int dy)
    {
        var xSign = (flag & 1) != 0 ? 1 : -1;
        var ySign = (flag & 2) != 0 ? 1 : -1;
        if (flag < 10)
        {
            dx = 0;
            dy = xSign * (((flag & 0x0E) << 7) + data[0]);
        }
        else if (flag < 20)
        {
            dx = xSign * ((((flag - 10) & 0x0E) << 7) + data[0]);
            dy = 0;
        }
        else if (flag < 84)
        {
            var value = flag - 20;
            dx = xSign * (1 + (value & 0x30) + (data[0] >> 4));
            dy = ySign * (1 + ((value & 0x0C) << 2) + (data[0] & 0x0F));
        }
        else if (flag < 120)
        {
            var value = flag - 84;
            dx = xSign * (1 + ((value / 12) << 8) + data[0]);
            dy = ySign * (1 + (((value % 12) >> 2) << 8) + data[1]);
        }
        else if (flag < 124)
        {
            dx = xSign * ((data[0] << 4) + (data[1] >> 4));
            dy = ySign * (((data[1] & 0x0F) << 8) + data[2]);
        }
        else
        {
            dx = xSign * ((data[0] << 8) + data[1]);
            dy = ySign * ((data[2] << 8) + data[3]);
        }
    }

    private static (short XMin, short YMin, short XMax, short YMax) ReadBounds(ref Cursor stream) =>
        (stream.ReadInt16("bbox"), stream.ReadInt16("bbox"), stream.ReadInt16("bbox"), stream.ReadInt16("bbox"));

    private static void WriteCoordinates(Stream output, short[] coordinates)
    {
        var previous = 0;
        foreach (var coordinate in coordinates)
        {
            var delta = coordinate - previous;
            if (delta is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("A reconstructed WOFF2 glyph coordinate delta exceeds Int16.");
            }

            WriteInt16(output, (short)delta);
            previous = coordinate;
        }
    }

    private static bool GetBit(ReadOnlySpan<byte> bitmap, int index) =>
        (bitmap[index >> 3] & (0x80 >> (index & 7))) != 0;

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    private static void WriteUInt16(Stream output, ushort value)
    {
        Span<byte> data = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(data, value);
        output.Write(data);
    }

    private static void WriteInt16(Stream output, short value)
    {
        Span<byte> data = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(data, value);
        output.Write(data);
    }

    private ref struct Cursor(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _position;

        internal int Position => _position;
        internal int Remaining => _data.Length - _position;

        internal byte ReadByte(string field) => ReadBytes(1, field)[0];

        internal ushort ReadUInt16(string field) =>
            BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2, field));

        internal short ReadInt16(string field) =>
            BinaryPrimitives.ReadInt16BigEndian(ReadBytes(2, field));

        internal int Read255UInt16(string field)
        {
            var code = ReadByte(field);
            return code switch
            {
                253 => ReadUInt16(field),
                254 => ReadByte(field) + 506,
                255 => ReadByte(field) + 253,
                _ => code
            };
        }

        internal ReadOnlySpan<byte> ReadBytes(int length, string field)
        {
            if (length < 0 || length > Remaining)
            {
                throw new InvalidDataException($"The transformed WOFF2 'glyf' {field} data is truncated.");
            }

            var result = _data.Slice(_position, length);
            _position += length;
            return result;
        }

        internal ReadOnlySpan<byte> Slice(int start, int length) => _data.Slice(start, length);
    }
}
