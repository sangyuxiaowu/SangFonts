using System.Text.Json;
using Sang.Fonts;

if (args.Length == 3 && args[0] == "--drop-ttf")
{
    try
    {
        var source = SfntFont.Read(File.ReadAllBytes(args[1]));
        var editor = FontEditor.FromWithTablePolicy(source, FontEditorTablePolicy.Drop);
        var output = editor.BuildTrueType().ToArray();
        _ = FontInfo.Read(SfntFont.Read(output));
        File.WriteAllBytes(args[2], output);
        return 0;
    }
    catch (Exception exception) when (exception is IOException or InvalidDataException or
        NotSupportedException or ArgumentException or OverflowException)
    {
        Console.Error.WriteLine($"{exception.GetType().Name}: {exception.Message}");
        return 1;
    }
}

if (args.Length != 1)
{
    Console.Error.WriteLine(
        "Usage: Sang.Fonts.Baseline <font-file> | Sang.Fonts.Baseline --drop-ttf <font-file> <output-file>");
    return 2;
}

try
{
    var fileName = args[0];
    var faces = SfntFont.ReadCollection(File.ReadAllBytes(fileName));
    for (var faceIndex = 0; faceIndex < faces.Count; faceIndex++)
    {
        var font = faces[faceIndex];
        var info = FontInfo.Read(font);
        var outlines = font.OutlineKind switch
        {
            GlyphOutlineKind.TrueType => new TrueTypeGlyphReader(font),
            GlyphOutlineKind.Cff => null,
            _ => throw new NotSupportedException($"Outline kind {font.OutlineKind} is not supported.")
        };
        var cffOutlines = font.OutlineKind == GlyphOutlineKind.Cff ? new CffGlyphReader(font) : null;
        Write(new
        {
            type = "face",
            fileName,
            faceIndex,
            glyphCount = info.Glyphs.Count,
            unitsPerEm = info.Metrics.UnitsPerEm,
            outlineKind = font.OutlineKind.ToString()
        });

        foreach (var glyph in info.Glyphs)
        {
            var outline = outlines?.ReadGlyph(glyph.GlyphId) ?? cffOutlines!.ReadGlyph(glyph.GlyphId);
            Write(new
            {
                type = "glyph",
                glyphId = glyph.GlyphId,
                glyph.Name,
                codePoints = glyph.CodePoints,
                glyph.Metrics.AdvanceWidth,
                glyph.Metrics.LeftSideBearing,
                bounds = GlyphGeometry.GetBounds(outline) is { } bounds
                    ? new[] { bounds.XMin, bounds.YMin, bounds.XMax, bounds.YMax }
                    : null,
                contours = outline.Contours.Select(contour => new
                {
                    start = new[] { contour.Start.X, contour.Start.Y },
                    segments = contour.Segments.Select(segment => segment switch
                    {
                        LineSegment line => new
                        {
                            kind = "line",
                            values = new[] { line.End.X, line.End.Y }
                        },
                        QuadraticSegment quadratic => new
                        {
                            kind = "quadratic",
                            values = new[]
                            {
                                quadratic.Control.X, quadratic.Control.Y, quadratic.End.X, quadratic.End.Y
                            }
                        },
                        CubicSegment cubic => new
                        {
                            kind = "cubic",
                            values = new[]
                            {
                                cubic.Control1.X, cubic.Control1.Y, cubic.Control2.X, cubic.Control2.Y,
                                cubic.End.X, cubic.End.Y
                            }
                        },
                        _ => throw new NotSupportedException(
                            $"Outline segment {segment.GetType().Name} is not supported.")
                    })
                })
            });
        }
    }

    return 0;
}
catch (Exception exception) when (exception is IOException or InvalidDataException or
    NotSupportedException or ArgumentException or OverflowException)
{
    Console.Error.WriteLine($"{exception.GetType().Name}: {exception.Message}");
    return 1;
}

static void Write<T>(T value) =>
    Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    }));
