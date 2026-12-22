using PDFtoImage;

namespace Step7Mcp.Pdf;

/// <summary>
/// Cross-platform PDF-to-PNG renderer powered by PDFium (PDFtoImage + SkiaSharp).
/// Supports Windows (x86/x64) and Linux without GPL dependencies.
/// </summary>
public sealed class PdfToImageRenderer : IPdfPageRenderer
{
    public IReadOnlyList<string> RenderPages(string pdfPath, IReadOnlyList<int> pages, string outputDir, int dpi = 200)
    {
        if (string.IsNullOrWhiteSpace(outputDir))
            outputDir = Path.Combine(Path.GetTempPath(), "step7_classic_mcp", "pdf_pages");

        Directory.CreateDirectory(outputDir);
        var stem = Path.GetFileNameWithoutExtension(pdfPath);
        var rendered = new List<string>();

        using var pdfStream = File.OpenRead(pdfPath);
#pragma warning disable CA1416 // Validate platform compatibility (Windows/Linux/macOS supported via native PDFium)
        var totalPages = Conversion.GetPageCount(pdfStream, leaveOpen: true);
        var options = new RenderOptions(Dpi: dpi);

        foreach (var pageNum in pages)
        {
            if (pageNum < 1 || pageNum > totalPages)
                continue;

            var outFile = Path.Combine(outputDir, $"{stem}_page_{pageNum:D3}.png");
            pdfStream.Position = 0;
            Conversion.SavePng(outFile, pdfStream, leaveOpen: true, page: new Index(pageNum - 1), options: options);
            rendered.Add(outFile);
        }
#pragma warning restore CA1416

        return rendered;
    }
}
