namespace Step7Mcp.Pdf;

/// <summary>
/// Abstraction for rendering PDF pages to PNG images for Vision AI inspection.
/// </summary>
public interface IPdfPageRenderer
{
    IReadOnlyList<string> RenderPages(string pdfPath, IReadOnlyList<int> pages, string outputDir, int dpi = 200);
}
