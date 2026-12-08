using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Sang.Fonts.Tests;

public sealed class SfntFontTests
{
    [Fact]
    public void ReadsCurrentProjectCffOpenTypeFont()
    {
        using var stream = File.OpenRead(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "fixture-cff.otf"));

        var font = SfntFont.Read(stream);

        Assert.Equal(SfntContainerKind.OpenType, font.ContainerKind);
        Assert.Equal(GlyphOutlineKind.Cff, font.OutlineKind);
        Assert.Contains("CFF ", font.TableTags);
        Assert.True(font.TryGetTable("head", out var head));
        Assert.True(head.Length >= 12);
    }

    [Fact]
    public void ReadsCurrentProjectTrueTypeFont()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf"));

        var font = SfntFont.Read(stream);

        Assert.Equal(SfntContainerKind.TrueType, font.ContainerKind);
        Assert.Equal(GlyphOutlineKind.TrueType, font.OutlineKind);
        Assert.Contains("glyf", font.TableTags);
        Assert.Contains("loca", font.TableTags);
    }

    [Fact]
    public void StreamInputLimitAppliesToStandaloneAndCollections()
    {
        var font = CreateFont(0x00010000, "glyf");
        var collection = CreateCollection(0x00010000, font, font);

        using var exact = new ChunkedReadStream(font, 3);
        Assert.Equal(GlyphOutlineKind.TrueType,
            SfntFont.Read(exact, SfntValidationLevel.Compatible, font.Length).OutlineKind);
        using var tooLarge = new ChunkedReadStream(font, 3);
        Assert.Throws<InvalidDataException>(() =>
            SfntFont.Read(tooLarge, SfntValidationLevel.Compatible, font.Length - 1));
        Assert.Equal(font.Length, tooLarge.BytesRead);
        using var earlyRejection = new ChunkedReadStream(font, 3);
        Assert.Throws<InvalidDataException>(() =>
            SfntFont.Read(earlyRejection, SfntValidationLevel.Compatible, 10));
        Assert.Equal(11, earlyRejection.BytesRead);

        using var exactCollection = new ChunkedReadStream(collection, 5);
        Assert.Equal(2, SfntFont.ReadCollection(
            exactCollection, SfntValidationLevel.Strict, collection.Length).Count);
        using var tooLargeCollection = new ChunkedReadStream(collection, 5);
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(
            tooLargeCollection, SfntValidationLevel.Compatible, collection.Length - 1));
        Assert.Equal(collection.Length, tooLargeCollection.BytesRead);

        using var unused = new MemoryStream(font);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SfntFont.Read(unused, SfntValidationLevel.Compatible, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SfntFont.ReadCollection(unused, (SfntValidationLevel)999, font.Length));
        Assert.Equal(0, unused.Position);
    }

    [Theory]
    [InlineData(0x00010000u, SfntContainerKind.TrueType, "glyf", GlyphOutlineKind.TrueType)]
    [InlineData(0x4F54544Fu, SfntContainerKind.OpenType, "CFF ", GlyphOutlineKind.Cff)]
    public void ReadsTrueTypeAndOpenTypeContainers(
        uint scaler,
        SfntContainerKind expectedContainer,
        string outlineTag,
        GlyphOutlineKind expectedOutline)
    {
        var font = SfntFont.Read(CreateFont(scaler, outlineTag));

        Assert.Equal(expectedContainer, font.ContainerKind);
        Assert.Equal(expectedOutline, font.OutlineKind);
    }

    [Theory]
    [InlineData(0x00010000u)]
    [InlineData(0x00020000u)]
    public void ReadsFacesFromTrueTypeCollections(uint version)
    {
        var trueType = File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf"));
        var openType = File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "fixture-cff.otf"));
        var collection = CreateCollection(version, trueType, openType);

        var fonts = SfntFont.ReadCollection(collection);

        Assert.Equal(2, fonts.Count);
        Assert.Equal(GlyphOutlineKind.TrueType, fonts[0].OutlineKind);
        Assert.Equal(GlyphOutlineKind.Cff, fonts[1].OutlineKind);
        Assert.Equal((ushort)1, CharacterMap.Read(fonts[0]).Mappings[0x20]);
        Assert.Equal((ushort)3, CharacterMap.Read(fonts[1]).Mappings[0x41]);
        Assert.Equal(2, SfntFont.ReadCollection(new MemoryStream(collection)).Count);
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(collection));
    }

    [Fact]
    public void ReadCollectionAcceptsStandaloneFontsAndRejectsBadTtcOffsets()
    {
        var standalone = File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf"));
        Assert.Equal(GlyphOutlineKind.TrueType, Assert.Single(SfntFont.ReadCollection(standalone)).OutlineKind);

        var collection = CreateCollection(0x00010000, standalone, standalone);
        BinaryPrimitives.WriteUInt32BigEndian(collection.AsSpan(12), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(collection));
    }

    [Fact]
    public void CollectionProtectsFaceDirectoriesAndSignatureRanges()
    {
        var font = CreateFont(0x00010000, "glyf");
        var collection = CreateCollection(0x00020000, font, font);
        var firstFace = (int)BinaryPrimitives.ReadUInt32BigEndian(collection.AsSpan(12));
        var secondFace = BinaryPrimitives.ReadUInt32BigEndian(collection.AsSpan(16));
        var empty = collection.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(empty.AsSpan(firstFace + 16), 0);
        BinaryPrimitives.WriteUInt32BigEndian(empty.AsSpan(firstFace + 20), secondFace);
        BinaryPrimitives.WriteUInt32BigEndian(empty.AsSpan(firstFace + 24), 0);
        Assert.Equal(2, SfntFont.ReadCollection(empty).Count);
        BinaryPrimitives.WriteUInt32BigEndian(empty.AsSpan(firstFace + 20), secondFace + 4);
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(empty));

        var withSignature = new byte[collection.Length + 4];
        collection.CopyTo(withSignature, 0);
        BinaryPrimitives.WriteUInt32BigEndian(withSignature.AsSpan(20), 0x44534947);
        BinaryPrimitives.WriteUInt32BigEndian(withSignature.AsSpan(24), 4);
        BinaryPrimitives.WriteUInt32BigEndian(withSignature.AsSpan(28), (uint)collection.Length);
        Assert.Equal(2, SfntFont.ReadCollection(withSignature).Count);
        BinaryPrimitives.WriteUInt32BigEndian(withSignature.AsSpan(firstFace + 20), (uint)collection.Length);
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(withSignature));
    }

    [Theory]
    [InlineData("latin/fixture-cff.otf")]
    [InlineData("latin/base.ttf")]
    public void WritesAndReadsTablesWithValidFileChecksum(string fileName)
    {
        var original = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));

        var bytes = original.ToArray();
        var roundTrip = SfntFont.Read(bytes);

        Assert.Equal(original.TableTags.Order(), roundTrip.TableTags.Order());
        foreach (var tag in original.TableTags.Where(tag => tag != "head"))
        {
            Assert.Equal(original.GetTable(tag).ToArray(), roundTrip.GetTable(tag).ToArray());
        }

        Assert.Equal(0xB1B0AFBAu, Checksum(bytes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void WritesAndReadsTableChecksumsWithEveryTrailingLength(int length)
    {
        var font = SfntFont.Create(SfntContainerKind.TrueType, [
            new FontTable("head", new byte[54]),
            new FontTable("test", Enumerable.Range(0, length).Select(value => (byte)value).ToArray())
        ]);

        var bytes = font.ToArray();

        Assert.Equal(0xB1B0AFBAu, Checksum(bytes));
        Assert.Equal(length, SfntFont.Read(bytes).GetTable("test").Length);
    }

    [Fact]
    public void ReplacingATableReturnsAnIndependentWritableFont()
    {
        var original = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "fixture-cff.otf")));
        var replacement = new byte[] { 1, 2, 3, 4, 5 };
        var edited = original.WithTable("TEST", replacement);

        replacement[0] = 9;
        using var output = new MemoryStream();
        edited.Write(output);

        var roundTrip = SfntFont.Read(output.ToArray());
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, roundTrip.GetTable("TEST").ToArray());
        Assert.False(original.TryGetTable("TEST", out _));
    }

    [Fact]
    public void RejectsTruncatedAndUnsupportedFonts()
    {
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(new byte[11]));
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(new byte[12]));

        var unsupported = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(unsupported, 0x774F4646);
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(unsupported));
    }

    [Fact]
    public void RejectsTablesThatPointOutsideTheFont()
    {
        var invalid = CreateFont(0x00010000, "glyf");
        BinaryPrimitives.WriteUInt32BigEndian(invalid.AsSpan(20), uint.MaxValue);

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void RejectsDuplicateTableTags()
    {
        var invalid = CreateFont(0x00010000, "glyf");
        "head"u8.CopyTo(invalid.AsSpan(12, 4));

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void RejectsNonAsciiTableTags()
    {
        var invalid = CreateFont(0x00010000, "glyf");
        invalid[12] = 0xff;

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void RejectsOverlappingTables()
    {
        var invalid = CreateFont(0x00010000, "glyf");
        var firstOffset = BinaryPrimitives.ReadUInt32BigEndian(invalid.AsSpan(20, 4));
        BinaryPrimitives.WriteUInt32BigEndian(invalid.AsSpan(36, 4), firstOffset);

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void RejectsOverlappingTablesBeforeAllocatingTheirContents()
    {
        const int count = 512;
        const int tableLength = 65536;
        const int tableOffset = 12 + count * 16;
        var data = new byte[tableOffset + tableLength];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), count);
        for (var index = 0; index < count; index++)
        {
            var record = data.AsSpan(12 + index * 16, 16);
            System.Text.Encoding.ASCII.GetBytes($"T{index:X3}").CopyTo(record);
            BinaryPrimitives.WriteUInt32BigEndian(record[8..], tableOffset);
            BinaryPrimitives.WriteUInt32BigEndian(record[12..], tableLength);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Record.Exception(() => SfntFont.Read(data));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.IsType<InvalidDataException>(error);
        Assert.True(allocated < 2_000_000, $"Rejected overlapping tables allocated {allocated} bytes.");
    }

    [Fact]
    public void CollectionSharesIdenticalTableRangesWithoutSharingInput()
    {
        const int count = 512;
        const int directoryLength = 28;
        const int tableLength = 65536;
        const int headerLength = 12 + count * 4;
        const int tableOffset = headerLength + count * directoryLength;
        var data = new byte[tableOffset + tableLength];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x74746366);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), count);
        for (var index = 0; index < count; index++)
        {
            var offset = headerLength + index * directoryLength;
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12 + index * 4), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), 0x00010000);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
            System.Text.Encoding.ASCII.GetBytes("TEST").CopyTo(data.AsSpan(offset + 12));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 20), tableOffset);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 24), tableLength);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var fonts = SfntFont.ReadCollection(data);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(count, fonts.Count);
        Assert.True(allocated < 2_000_000, $"Shared tables allocated {allocated} bytes.");
        data[tableOffset] = 1;
        Assert.Equal(0, fonts[0].GetTable("TEST").Span[0]);
        Assert.Equal(0, fonts[^1].GetTable("TEST").Span[0]);

        data[tableOffset] = 0;
        var headAndOther = data.ToArray();
        System.Text.Encoding.ASCII.GetBytes("head").CopyTo(headAndOther.AsSpan(headerLength + 12));
        headAndOther[tableOffset + 8] = 1;
        for (var index = 1; index < count; index++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(
                headAndOther.AsSpan(headerLength + index * directoryLength + 16), 0x01000000);
        }

        var mixed = SfntFont.ReadCollection(headAndOther);
        Assert.Equal(1, mixed[0].GetTable("head").Span[8]);
        Assert.Equal(1, mixed[1].GetTable("TEST").Span[8]);
        BinaryPrimitives.WriteUInt32BigEndian(headAndOther.AsSpan(headerLength + 16), 0x01000000);
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(headAndOther));

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(headerLength + directoryLength + 16), 1);
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(data));
    }

    [Fact]
    public void CollectionDoesNotCopyOverlappingRangesForEachFace()
    {
        const int count = 512;
        const int directoryLength = 28;
        const int tableLength = 65536;
        const int headerLength = 12 + count * 4;
        const int tableOffset = headerLength + count * directoryLength;
        var data = new byte[tableOffset + tableLength];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x74746366);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), count);
        data[tableOffset + (count - 1) * 4] = 0x7f;
        for (var index = 0; index < count; index++)
        {
            var offset = headerLength + index * directoryLength;
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12 + index * 4), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), 0x00010000);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
            "TEST"u8.CopyTo(data.AsSpan(offset + 12));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 16), 0x7f000000);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 20), (uint)(tableOffset + index * 4));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 24), (uint)(tableLength - index * 4));
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var fonts = SfntFont.ReadCollection(data);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(count, fonts.Count);
        Assert.True(allocated < 2_000_000, $"Overlapping face ranges allocated {allocated} bytes.");
        Assert.Equal(tableLength, fonts[0].GetTable("TEST").Length);
        Assert.Equal(tableLength - (count - 1) * 4, fonts[^1].GetTable("TEST").Length);
        Assert.Equal(0x7f, fonts[0].GetTable("TEST").Span[(count - 1) * 4]);
        Assert.Equal(0x7f, fonts[^1].GetTable("TEST").Span[0]);
        data[tableOffset + (count - 1) * 4] = 1;
        Assert.Equal(0x7f, fonts[^1].GetTable("TEST").Span[0]);
    }

    [Fact]
    public void CollectionValidatesOverlappingChecksumsAcrossBlockAndTailBoundaries()
    {
        const int count = 32;
        const int directoryLength = 28;
        const int headerLength = 12 + count * 4;
        const int tableOffset = headerLength + count * directoryLength;
        var data = new byte[tableOffset + 4096];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x74746366);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), count);
        new Random(9023).NextBytes(data.AsSpan(tableOffset));
        for (var index = 0; index < count; index++)
        {
            var directory = headerLength + index * directoryLength;
            var offset = tableOffset + index * 4;
            var length = 2500 + index % 4;
            var isHead = index % 2 == 0;
            var table = data.AsSpan(offset, length).ToArray();
            if (isHead)
            {
                table.AsSpan(8, 4).Clear();
            }

            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12 + index * 4), (uint)directory);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(directory), 0x00010000);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(directory + 4), 1);
            (isHead ? "head"u8 : "TEST"u8).CopyTo(data.AsSpan(directory + 12));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(directory + 16), Checksum(table));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(directory + 20), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(directory + 24), (uint)length);
        }

        var fonts = SfntFont.ReadCollection(data);
        for (var index = 0; index < count; index++)
        {
            var tag = index % 2 == 0 ? "head" : "TEST";
            Assert.Equal(data.AsSpan(tableOffset + index * 4, 2500 + index % 4).ToArray(),
                fonts[index].GetTable(tag).ToArray());
        }

        data[headerLength + directoryLength + 16] ^= 1;
        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(data));
    }

    [Fact]
    public void RejectsInvalidDirectorySearchFields()
    {
        foreach (var fieldOffset in new[] { 6, 8, 10 })
        {
            var invalid = CreateFont(0x00010000, "glyf");
            invalid[fieldOffset] ^= 1;

            Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid, SfntValidationLevel.Strict));
        }
    }

    [Fact]
    public void CompatibleValidationOnlyRelaxesDirectorySearchFields()
    {
        var data = CreateFont(0x00010000, "glyf");
        data[10] ^= 1;
        Assert.NotNull(SfntFont.Read(data));
        Assert.NotNull(SfntFont.Read(new MemoryStream(data)));
        Assert.Single(SfntFont.ReadCollection(data));
        Assert.Single(SfntFont.ReadCollection(new MemoryStream(data)));
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(data, SfntValidationLevel.Strict));
        var font = SfntFont.Read(data, SfntValidationLevel.Compatible);
        Assert.Equal(new byte[] { 1, 2, 3 }, font.GetTable("glyf").ToArray());
        Assert.Single(SfntFont.ReadCollection(new MemoryStream(data), SfntValidationLevel.Compatible));

        var badChecksum = data.ToArray();
        badChecksum[44] ^= 1;
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(badChecksum, SfntValidationLevel.Compatible));
        var badOffset = data.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(badOffset.AsSpan(20), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(badOffset, SfntValidationLevel.Compatible));
        using var source = new MemoryStream(data);
        Assert.Throws<ArgumentOutOfRangeException>(() => SfntFont.Read(source, (SfntValidationLevel)999));
        Assert.Equal(0, source.Position);
    }

    [Fact]
    public void CompatibleValidationAppliesToEveryCollectionFace()
    {
        var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf"));
        var collection = CreateCollection(0x00010000, data, data);
        var secondFaceOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(collection.AsSpan(16));
        collection[secondFaceOffset + 10] ^= 1;

        Assert.Throws<InvalidDataException>(() => SfntFont.ReadCollection(collection, SfntValidationLevel.Strict));
        Assert.Equal(2, SfntFont.ReadCollection(collection).Count);
        Assert.Equal(2, SfntFont.ReadCollection(collection, SfntValidationLevel.Compatible).Count);
    }

    [Fact]
    public void RejectsAnUnrepresentableTableCount()
    {
        var invalid = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(invalid, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(invalid.AsSpan(4), 4096);

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void RejectsMisalignedTableOffsets()
    {
        var invalid = CreateFont(0x00010000, "glyf");
        BinaryPrimitives.WriteUInt32BigEndian(invalid.AsSpan(20), 45);
        BinaryPrimitives.WriteUInt32BigEndian(invalid.AsSpan(16), Checksum(invalid.AsSpan(45, 3)));

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void RejectsTablesWithInvalidChecksums()
    {
        var invalid = CreateFont(0x00010000, "glyf");
        invalid[44] ^= 1;

        Assert.Throws<InvalidDataException>(() => SfntFont.Read(invalid));
    }

    [Fact]
    public void ChecksHeadChecksumWithAdjustmentFieldZeroed()
    {
        var font = CreateFont(0x00010000, "glyf");
        var headOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(36));

        font[headOffset + 8] ^= 1;
        var roundTrip = SfntFont.Read(font);

        Assert.Equal(font.AsSpan(headOffset + 8, 4).ToArray(), roundTrip.GetTable("head").Span[8..12].ToArray());
        font[headOffset] ^= 1;
        Assert.Throws<InvalidDataException>(() => SfntFont.Read(font));
    }

    [Fact]
    public void ReturnedTableDataCannotMutateFont()
    {
        var font = SfntFont.Read(CreateFont(0x00010000, "glyf"));
        var table = font.GetTable("glyf");
        Assert.False(MemoryMarshal.TryGetArray(table, out _));
        Assert.Equal(table, font.GetTable("glyf"));
        using var pin = table.Pin();
        Assert.True(font.TryGetTable("glyf", out var second));
        Assert.False(MemoryMarshal.TryGetArray(second, out _));

        Assert.Equal(new byte[] { 1, 2, 3 }, font.GetTable("glyf").ToArray());
    }

    [Fact]
    public void WithTableSharesUnchangedReadOnlyTableViews()
    {
        var font = SfntFont.Read(CreateFont(0x00010000, "glyf"));
        var edited = font.WithTable("TEST", new byte[] { 4, 5, 6 });

        Assert.Equal(font.GetTable("glyf"), edited.GetTable("glyf"));
        Assert.Equal(new byte[] { 4, 5, 6 }, edited.GetTable("TEST").ToArray());
    }

    [Fact]
    public void BuilderCreatesIndependentSnapshotsAndSharesUnchangedTables()
    {
        var source = SfntFont.Read(CreateFont(0x00010000, "glyf"));
        var builder = new SfntFontBuilder(source);
        var input = new byte[] { 4, 5, 6 };
        builder.SetTable("TEST", input);
        builder.RemoveTable("glyf");
        input[0] = 9;
        var first = builder.Build();

        builder.SetTable("TEST", new byte[] { 7 });
        var second = builder.Build();

        Assert.False(first.TryGetTable("glyf", out _));
        Assert.True(source.TryGetTable("glyf", out _));
        Assert.Equal(source.GetTable("head"), first.GetTable("head"));
        Assert.Equal(new byte[] { 4, 5, 6 }, first.GetTable("TEST").ToArray());
        Assert.Equal(new byte[] { 7 }, second.GetTable("TEST").ToArray());
        Assert.Equal(first.GetTable("TEST").ToArray(), SfntFont.Read(first.ToArray()).GetTable("TEST").ToArray());
    }

    [Fact]
    public void BuilderCanCreateAFontAndRejectsInvalidTags()
    {
        var builder = new SfntFontBuilder(SfntContainerKind.OpenType);
        builder.SetTable("head", new byte[54]);
        builder.SetTable("CFF ", new byte[] { 1, 2, 3 });
        Assert.Throws<ArgumentException>(() => builder.SetTable("bad", ReadOnlyMemory<byte>.Empty));
        Assert.Throws<ArgumentException>(() => builder.RemoveTable("bad"));

        var font = SfntFont.Read(builder.Build().ToArray());

        Assert.Equal(SfntContainerKind.OpenType, font.ContainerKind);
        Assert.Equal(new byte[] { 1, 2, 3 }, font.GetTable("CFF ").ToArray());
    }

    private static byte[] CreateFont(uint scaler, string outlineTag)
    {
        var tables = new[]
        {
            new FontTable("head", new byte[54]),
            new FontTable(outlineTag, new byte[] { 0x01, 0x02, 0x03 })
        };
        return SfntFont.Create(
            scaler == 0x4F54544F ? SfntContainerKind.OpenType : SfntContainerKind.TrueType,
            tables).ToArray();
    }

    private sealed class ChunkedReadStream(byte[] data, int chunkSize) : Stream
    {
        private readonly MemoryStream _source = new(data);
        public long BytesRead => _source.Position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) =>
            _source.Read(buffer, offset, Math.Min(count, chunkSize));
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _source.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private static byte[] CreateCollection(uint version, params byte[][] fontData)
    {
        var fontTables = fontData.Select(font =>
        {
            var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
            var tables = new (byte[] Record, byte[] Data)[count];
            for (var index = 0; index < count; index++)
            {
                var record = font.AsSpan(12 + index * 16, 16).ToArray();
                var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(8));
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(12));
                tables[index] = (record, font.AsSpan(offset, length).ToArray());
            }

            return (Header: font.AsSpan(0, 12).ToArray(), Tables: tables);
        }).ToArray();

        var collectionHeaderLength = 12 + fontData.Length * 4 + (version == 0x00020000 ? 12 : 0);
        var directoryOffsets = new int[fontData.Length];
        var nextOffset = collectionHeaderLength;
        for (var index = 0; index < fontTables.Length; index++)
        {
            directoryOffsets[index] = nextOffset;
            nextOffset += 12 + fontTables[index].Tables.Length * 16;
        }

        nextOffset = (nextOffset + 3) & ~3;
        var directories = new byte[fontTables.Length][];
        for (var fontIndex = 0; fontIndex < fontTables.Length; fontIndex++)
        {
            var tables = fontTables[fontIndex].Tables;
            var directory = new byte[12 + tables.Length * 16];
            fontTables[fontIndex].Header.CopyTo(directory, 0);
            for (var tableIndex = 0; tableIndex < tables.Length; tableIndex++)
            {
                var record = tables[tableIndex].Record;
                var offset = nextOffset;
                BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(8), (uint)offset);
                record.CopyTo(directory, 12 + tableIndex * 16);
                nextOffset += (tables[tableIndex].Data.Length + 3) & ~3;
            }

            directories[fontIndex] = directory;
        }

        var output = new byte[nextOffset];
        BinaryPrimitives.WriteUInt32BigEndian(output, 0x74746366);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(4), version);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(8), (uint)fontData.Length);
        for (var index = 0; index < fontData.Length; index++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(12 + index * 4), (uint)directoryOffsets[index]);
            directories[index].CopyTo(output, directoryOffsets[index]);
        }

        var dataOffset = (collectionHeaderLength + directories.Sum(directory => directory.Length) + 3) & ~3;
        for (var fontIndex = 0; fontIndex < fontTables.Length; fontIndex++)
        {
            foreach (var table in fontTables[fontIndex].Tables)
            {
                var recordOffset = directoryOffsets[fontIndex] + 12 +
                    Array.IndexOf(fontTables[fontIndex].Tables, table) * 16;
                BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(recordOffset + 8), (uint)dataOffset);
                table.Data.CopyTo(output, dataOffset);
                dataOffset += (table.Data.Length + 3) & ~3;
            }
        }

        return output;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        Span<byte> word = stackalloc byte[4];
        for (var offset = 0; offset < data.Length; offset += 4)
        {
            word.Clear();
            data.Slice(offset, Math.Min(4, data.Length - offset)).CopyTo(word);
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(word));
        }

        return sum;
    }
}
