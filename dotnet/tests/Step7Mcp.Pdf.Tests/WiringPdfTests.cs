using Step7Mcp.Pdf;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Step7Mcp.Pdf.Tests;

public sealed class WiringPdfTests
{
    private static string CreateSampleWiringPdf(string pdfPath)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        // Page 1: Cover page (no PLC I/O)
        var p1 = builder.AddPage(595, 842);
        p1.AddText("ELECTRICAL SCHEMATIC - CONVEYOR LINE 1", 14, new PdfPoint(72, 740), font);
        p1.AddText("Drawing No: EPLAN-2026-001", 11, new PdfPoint(72, 710), font);

        // Page 2: Siemens S7-300 SM321 Digital Input Card (mixed IEC + German)
        var p2 = builder.AddPage(595, 842);
        p2.AddText("PLC RACK 0 SLOT 4 - S7-300 SM321 DI16x24VDC (6ES7 321-1BH02-0AA0)", 12, new PdfPoint(50, 790), font);
        p2.AddText("CH0   I 0.0   -S101   Emergency Stop Pushbutton", 10, new PdfPoint(50, 745), font);
        p2.AddText("CH1   I 0.1   -S102   System Start Pushbutton", 10, new PdfPoint(50, 723), font);
        p2.AddText("CH2   E 0.2   -B201   Infeed Optical Sensor", 10, new PdfPoint(50, 701), font);

        // Page 3: Siemens S7-300 SM322 Digital Output + SM331 Analog Input
        var p3 = builder.AddPage(595, 842);
        p3.AddText("PLC RACK 0 SLOT 5 - SM322 DO16x24VDC & SM331 AI8", 12, new PdfPoint(50, 790), font);
        p3.AddText("CH0   Q 4.0   -KM1    Main Conveyor Motor Contactor", 10, new PdfPoint(50, 745), font);
        p3.AddText("CH1   A 4.1   -YV101  Diverter Solenoid Valve", 10, new PdfPoint(50, 723), font);
        p3.AddText("CH2   PIW 256 -PT301  Air Pressure Transmitter", 10, new PdfPoint(50, 701), font);

        File.WriteAllBytes(pdfPath, builder.Build());
        return pdfPath;
    }

    [Fact]
    public void PdfWiringEndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"step7mcp_pdf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var pdfPath = CreateSampleWiringPdf(Path.Combine(tempDir, "wiring_diagram.pdf"));
            var service = new WiringPdfService();

            // 1. Inspect PDF pages
            var info = service.Inspect(pdfPath, minScore: 5);
            Assert.Equal(3, info.TotalPages);
            var ioPageNums = info.CandidatePages.Select(p => p.PageNumber).ToHashSet();
            Assert.True(ioPageNums.SetEquals(new[] { 2, 3 }));

            // 2. Extract layout
            var layout = service.ExtractLayout(pdfPath, new[] { 2 });
            Assert.NotEmpty(layout);
            Assert.Contains(layout, row => row.Text.Contains("SM321"));

            // 3. Extract heuristic I/O candidates
            var candidates = service.ExtractIoCandidates(pdfPath, Array.Empty<int>());
            var byAddr = candidates.ToDictionary(c => c.Address);
            Assert.True(byAddr.Keys.ToHashSet().SetEquals(new[] { "I 0.0", "I 0.1", "I 0.2", "Q 4.0", "Q 4.1", "PIW 256" }));
            Assert.Equal("-S101", byAddr["I 0.0"].DeviceTag);
            Assert.Equal(2, byAddr["I 0.0"].PageNumber);
            Assert.Equal("-B201", byAddr["I 0.2"].DeviceTag);
            Assert.Equal("-KM1", byAddr["Q 4.0"].DeviceTag);
            Assert.Equal("WORD", byAddr["PIW 256"].DataType);
            Assert.True(byAddr["Q 4.0"].Symbol.Length <= 24);

            // 4. Render target page to PNG
            var imgDir = Path.Combine(tempDir, "imgs");
            var rendered = service.RenderPages(pdfPath, new[] { 2 }, imgDir, dpi: 150);
            Assert.Single(rendered);
            Assert.True(File.Exists(rendered[0]));
            Assert.True(new FileInfo(rendered[0]).Length > 1000);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
