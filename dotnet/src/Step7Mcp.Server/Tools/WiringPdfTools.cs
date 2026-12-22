using System.ComponentModel;
using ModelContextProtocol.Server;
using Step7Mcp.Core.Interfaces;

namespace Step7Mcp.Server.Tools;

[McpServerToolType]
public sealed class WiringPdfTools
{
    private readonly IWiringPdfService _pdfService;

    public WiringPdfTools(IWiringPdfService pdfService)
    {
        _pdfService = pdfService;
    }

    [McpServerTool(Name = "wiring_pdf_inspect")]
    [Description("Scan a wiring diagram PDF to find pages containing Siemens S7 PLC I/O modules.")]
    public object Inspect(
        [Description("Path to the wiring diagram PDF file.")] string pdf_path,
        [Description("Minimum keyword/address score to include a page.")] int min_score = 1,
        [Description("Optional maximum number of pages to scan.")] int? max_pages = null)
        => _pdfService.Inspect(pdf_path, min_score, max_pages);

    [McpServerTool(Name = "wiring_pdf_render_pages")]
    [Description("Render specific 1-based wiring diagram PDF pages to high-DPI PNG images.")]
    public object RenderPages(
        [Description("Path to the wiring diagram PDF file.")] string pdf_path,
        [Description("List of 1-based page numbers to render.")] int[] pages,
        [Description("Target DPI for rendered PNG images.")] int dpi = 200,
        [Description("Optional output directory for PNG files.")] string output_dir = "")
    {
        var dir = string.IsNullOrWhiteSpace(output_dir)
            ? Path.Combine(Path.GetTempPath(), "step7_classic_mcp", "pdf_pages")
            : output_dir;

        var files = _pdfService.RenderPages(pdf_path, pages, dir, dpi);
        return files.Select(path => new { image_path = path, dpi }).ToList();
    }

    [McpServerTool(Name = "wiring_pdf_extract_layout")]
    [Description("Extract spatially ordered text lines (sorted by row Y then X) from CAD/EPLAN PDF pages.")]
    public object ExtractLayout(
        [Description("Path to the wiring diagram PDF file.")] string pdf_path,
        [Description("List of 1-based page numbers to extract.")] int[] pages)
        => _pdfService.ExtractLayout(pdf_path, pages);

    [McpServerTool(Name = "wiring_pdf_extract_io_candidates")]
    [Description("Heuristically extract PLC I/O tag candidates from tabular vector CAD wiring diagrams.")]
    public object ExtractIoCandidates(
        [Description("Path to the wiring diagram PDF file.")] string pdf_path,
        [Description("Optional list of 1-based page numbers (auto-detects if empty).")] int[]? pages = null)
    {
        var candidates = _pdfService.ExtractIoCandidates(pdf_path, pages ?? Array.Empty<int>());
        return new
        {
            pdf_path,
            candidate_count = candidates.Count,
            candidates,
        };
    }
}
