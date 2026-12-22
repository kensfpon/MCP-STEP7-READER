using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Interfaces;

public sealed record PdfInspectResult(
    string PdfPath,
    int TotalPages,
    IReadOnlyList<PdfPageSummary> CandidatePages,
    IReadOnlyList<int>? ScannedPages = null,
    string Recommendation = ""
)
{
    public IReadOnlyList<int> ScannedPages { get; init; } = ScannedPages ?? Array.Empty<int>();
}

public sealed record PdfLayoutRow(
    int PageNumber,
    double Y,
    string Text
);

public interface IWiringPdfService
{
    PdfInspectResult Inspect(string pdfPath, int minScore = 1, int? maxPages = null);
    IReadOnlyList<string> RenderPages(string pdfPath, IReadOnlyList<int> pages, string outputDir, int dpi = 200);
    IReadOnlyList<PdfLayoutRow> ExtractLayout(string pdfPath, IReadOnlyList<int> pages);
    IReadOnlyList<PdfIoCandidate> ExtractIoCandidates(string pdfPath, IReadOnlyList<int> pages);
}
