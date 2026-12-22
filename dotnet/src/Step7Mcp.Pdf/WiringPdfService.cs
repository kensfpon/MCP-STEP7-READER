using System.Text.RegularExpressions;
using Step7Mcp.Core.Interfaces;
using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Step7Mcp.Pdf;

/// <summary>
/// PDF Wiring Diagram analyzer using PdfPig (text + layout + heuristic I/O parser)
/// and pluggable <see cref="IPdfPageRenderer"/> for high-DPI PNG rendering.
/// </summary>
public sealed class WiringPdfService : IWiringPdfService
{
    private readonly IPdfPageRenderer _renderer;

    public WiringPdfService(IPdfPageRenderer? renderer = null)
    {
        _renderer = renderer ?? new PdfToImageRenderer();
    }

    // Keywords strongly indicative of Siemens S7 PLC I/O wiring schematic pages
    private static readonly (string Keyword, int Weight)[] PlcKeywords =
    [
        ("SM321", 8), ("SM322", 8), ("SM323", 8), ("SM331", 8), ("SM332", 8),
        ("SM 321", 8), ("SM 322", 8), ("SM 323", 8), ("SM 331", 8), ("SM 332", 8),
        ("6ES7", 7),
        ("S7-300", 6), ("S7-400", 6),
        ("ET200", 5), ("ET 200", 5),
        ("DIGITAL INPUT", 6), ("DIGITAL OUTPUT", 6),
        ("ANALOG INPUT", 6), ("ANALOG OUTPUT", 6),
        ("PLC INPUT", 6), ("PLC OUTPUT", 6),
        ("DI 32", 5), ("DI 16", 5), ("DO 32", 5), ("DO 16", 5),
        ("DI32", 5), ("DI16", 5), ("DO32", 5), ("DO16", 5),
        ("AI8", 5), ("AO4", 5),
        ("EINGANG", 4), ("AUSGANG", 4),
        ("PLC", 2), ("RACK", 2), ("SLOT", 2), ("24VDC", 1),
    ];

    private static readonly Regex PdfAddrRegex = new(
        @"(?<![A-Za-z0-9_.])((?:PIW|PQW|PEW|PAW|PID|PQD|IW|QW|EW|AW|IB|QB|EB|AB)\s*\d+|(?:I|Q|E|A)\s*\d{1,4}\.[0-7])(?![A-Za-z0-9_.])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DeviceTagRegex = new(
        @"(?:^|\s)([+-]?[A-Z]{1,3}\d{1,4}[A-Z0-9.-]*)(?=\s|$)",
        RegexOptions.Compiled);

    private static readonly Regex IgnoredDeviceTagRegex = new(
        @"^(?:24V|0V|DC|AC|DI\d+|DO\d+|AI\d+|AO\d+|NC|NO)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LeadingChannelRegex = new(
        @"^(?:CH\.?\s*\d+|PIN\s*\d+|\d{1,2})\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AlphaNumTokenRegex = new(@"[A-Za-z0-9]+", RegexOptions.Compiled);

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "THE", "AND", "FOR", "WITH", "FROM", "INTO", "OF", "TO", "IN", "ON", "AT", "A", "AN", "BY",
    };

    public PdfInspectResult Inspect(string pdfPath, int minScore = 1, int? maxPages = null)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException($"Wiring diagram PDF not found: {pdfPath}", pdfPath);

        using var doc = PdfDocument.Open(pdfPath);
        var totalPages = doc.NumberOfPages;
        var limit = maxPages.HasValue ? Math.Min(totalPages, maxPages.Value) : totalPages;
        var summaries = new List<PdfPageSummary>();
        var scannedPages = new List<int>();

        for (var pageNum = 1; pageNum <= limit; pageNum++)
        {
            var page = doc.GetPage(pageNum);
            var text = page.Text ?? "";
            var upper = text.ToUpperInvariant();
            var hasImages = page.GetImages().Any();
            var isScanned = text.Trim().Length < 40 && hasImages;
            if (isScanned)
                scannedPages.Add(pageNum);

            var score = 0;
            var matchedKw = new List<string>();
            foreach (var (kw, weight) in PlcKeywords)
            {
                if (upper.Contains(kw, StringComparison.Ordinal))
                {
                    score += weight;
                    matchedKw.Add(kw);
                }
            }

            var foundAddrs = new List<string>();
            var seenAddrs = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in PdfAddrRegex.Matches(text))
            {
                var norm = SdfParser.NormalizeAddress(m.Groups[1].Value);
                if (norm.Length > 0 && seenAddrs.Add(norm))
                    foundAddrs.Add(norm);
            }

            score += Math.Min(foundAddrs.Count * 3, 30);

            if (score >= minScore && !isScanned)
            {
                var snippet = Regex.Replace(text, @"\s+", " ").Trim();
                if (snippet.Length > 240)
                    snippet = snippet[..240];

                summaries.Add(new PdfPageSummary(
                    PageNumber: pageNum,
                    Score: score,
                    MatchedKeywords: matchedKw,
                    DetectedAddresses: foundAddrs.Take(40).ToList(),
                    TextSnippet: snippet,
                    IsLikelyScanned: isScanned
                ));
            }
        }

        var ordered = summaries
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.PageNumber)
            .ToList();

        var recommendation = scannedPages.Count > 0
            ? "Scanned pages detected: use wiring_pdf_render_pages to inspect them visually with a Vision model."
            : "Vector text detected: you can use wiring_pdf_extract_io_candidates or wiring_pdf_render_pages for visual verification.";

        return new PdfInspectResult(pdfPath, totalPages, ordered, scannedPages, recommendation);
    }

    public IReadOnlyList<string> RenderPages(string pdfPath, IReadOnlyList<int> pages, string outputDir, int dpi = 200)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException($"Wiring diagram PDF not found: {pdfPath}", pdfPath);

        return _renderer.RenderPages(pdfPath, pages, outputDir, dpi);
    }

    public IReadOnlyList<PdfLayoutRow> ExtractLayout(string pdfPath, IReadOnlyList<int> pages)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException($"Wiring diagram PDF not found: {pdfPath}", pdfPath);

        var rows = new List<PdfLayoutRow>();
        using var doc = PdfDocument.Open(pdfPath);
        var total = doc.NumberOfPages;

        foreach (var pageNum in pages)
        {
            if (pageNum < 1 || pageNum > total)
                continue;

            var page = doc.GetPage(pageNum);
            var pageHeight = page.Height;
            var words = page.GetWords()
                .Select(w => (
                    TopY: pageHeight - w.BoundingBox.Top,
                    LeftX: w.BoundingBox.Left,
                    Text: w.Text
                ))
                .OrderBy(w => Math.Round(w.TopY / 4.0))
                .ThenBy(w => w.LeftX)
                .ToList();

            var grouped = new List<List<(double TopY, double LeftX, string Text)>>();
            foreach (var w in words)
            {
                if (grouped.Count == 0 || Math.Abs(w.TopY - grouped[^1][0].TopY) > 4.5)
                {
                    grouped.Add(new List<(double, double, string)> { w });
                }
                else
                {
                    grouped[^1].Add(w);
                }
            }

            foreach (var group in grouped)
            {
                var sorted = group.OrderBy(w => w.LeftX).ToList();
                var text = string.Join(" ", sorted.Select(w => w.Text)).Trim();
                if (text.Length > 0)
                {
                    rows.Add(new PdfLayoutRow(
                        PageNumber: pageNum,
                        Y: Math.Round(sorted[0].TopY, 1),
                        Text: text
                    ));
                }
            }
        }

        return rows;
    }

    public IReadOnlyList<PdfIoCandidate> ExtractIoCandidates(string pdfPath, IReadOnlyList<int> pages)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException($"Wiring diagram PDF not found: {pdfPath}", pdfPath);

        IReadOnlyList<int> targetPages = pages;
        if (targetPages.Count == 0)
        {
            var inspected = Inspect(pdfPath, minScore: 3);
            targetPages = inspected.CandidatePages.Select(p => p.PageNumber).ToList();
        }

        if (targetPages.Count == 0)
            return Array.Empty<PdfIoCandidate>();

        var layoutRows = ExtractLayout(pdfPath, targetPages);
        var candidates = new List<PdfIoCandidate>();
        var seenAddrs = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in layoutRows)
        {
            var matches = PdfAddrRegex.Matches(row.Text);
            if (matches.Count != 1)
                continue;

            var m = matches[0];
            var normAddr = SdfParser.NormalizeAddress(m.Groups[1].Value);
            if (normAddr.Length == 0 || seenAddrs.Contains(normAddr))
                continue;

            var remainder = (row.Text[..m.Index] + " " + row.Text[(m.Index + m.Length)..]).Trim();
            remainder = remainder.Trim('|', '-', ':', ',', ';', ' ', '\t');
            remainder = LeadingChannelRegex.Replace(remainder, "");

            if (remainder.Length == 0)
                continue;

            var deviceTag = "";
            var desc = remainder;
            var mDev = DeviceTagRegex.Match(remainder);
            if (mDev.Success)
            {
                var candDev = mDev.Groups[1].Value.Trim();
                if (!IgnoredDeviceTagRegex.IsMatch(candDev))
                {
                    deviceTag = candDev;
                    desc = (remainder[..mDev.Index] + " " + remainder[(mDev.Index + mDev.Length)..]).Trim();
                    desc = Regex.Replace(desc, @"\s+", " ").Trim(' ', '-', '|', ':', ',', ';');
                }
            }

            var finalDesc = desc.Length > 0 ? desc : remainder;
            var symbol = BuildSuggestedSymbol(normAddr, deviceTag, finalDesc, includeAreaPrefix: true);
            var comment = deviceTag.Length > 0 ? $"{deviceTag} {finalDesc}".Trim() : finalDesc;

            seenAddrs.Add(normAddr);
            candidates.Add(new PdfIoCandidate(
                Address: normAddr,
                Symbol: symbol,
                DataType: SdfParser.InferDataType(normAddr),
                Comment: comment,
                DeviceTag: deviceTag,
                PageNumber: row.PageNumber,
                Confidence: "medium"
            ));
        }

        return candidates;
    }

    private static string BuildSuggestedSymbol(
        string normAddr,
        string deviceTag,
        string description,
        bool includeAreaPrefix)
    {
        var spaceIdx = normAddr.IndexOf(' ');
        var area = spaceIdx >= 0 ? normAddr[..spaceIdx] : normAddr;
        var prefix = "";
        if (includeAreaPrefix)
        {
            if (area.StartsWith("PI", StringComparison.Ordinal) || area.StartsWith('I'))
                prefix = area == "I" ? "I_" : $"{area}_";
            else if (area.StartsWith("PQ", StringComparison.Ordinal) || area.StartsWith('Q'))
                prefix = area == "Q" ? "Q_" : $"{area}_";
        }

        var devClean = Regex.Replace(deviceTag.TrimStart('+', '-'), @"[^A-Za-z0-9]", "");
        var words = AlphaNumTokenRegex.Matches(description)
            .Select(m => m.Value.ToUpperInvariant())
            .Where(w => w.Length > 1 && !StopWords.Contains(w))
            .Take(3)
            .ToList();

        var parts = new List<string>();
        if (devClean.Length > 0)
            parts.Add(devClean.ToUpperInvariant());
        parts.AddRange(words);

        var rawName = parts.Count > 0 ? prefix + string.Join("_", parts) : $"{prefix}TAG";
        return SdfParser.SanitizeSymbolName(rawName);
    }
}
