using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;
using Xunit;

namespace Step7Mcp.Core.Tests;

public sealed class SdfParserTests
{
    [Fact]
    public void NormalizeIecAndGermanAddresses()
    {
        Assert.Equal("I 0.0", SdfParser.NormalizeAddress("I0.0"));
        Assert.Equal("I 4.7", SdfParser.NormalizeAddress("I   4.7"));
        Assert.Equal("I 0.1", SdfParser.NormalizeAddress("E 0.1"));
        Assert.Equal("Q 4.2", SdfParser.NormalizeAddress("a4.2"));
        Assert.Equal("PIW 256", SdfParser.NormalizeAddress("PEW256"));
        Assert.Equal("PQW 272", SdfParser.NormalizeAddress("PAW 272"));
        Assert.Equal("C 12", SdfParser.NormalizeAddress("Z 12"));
        Assert.Equal("FC 10", SdfParser.NormalizeAddress("FC   10"));
        Assert.Equal("DB10.DBX 0.3", SdfParser.NormalizeAddress("DB10.DBX0.3"));
    }

    [Fact]
    public void InferDataType()
    {
        Assert.Equal("BOOL", SdfParser.InferDataType("I 0.0"));
        Assert.Equal("BOOL", SdfParser.InferDataType("Q 4.1"));
        Assert.Equal("WORD", SdfParser.InferDataType("PIW 256"));
        Assert.Equal("DWORD", SdfParser.InferDataType("MD 100"));
        Assert.Equal("TIMER", SdfParser.InferDataType("T 5"));
        Assert.Equal("FC 1", SdfParser.InferDataType("FC 1"));
        Assert.Equal("DB 20", SdfParser.InferDataType("DB 20"));
    }

    [Fact]
    public void SanitizeAndValidateLimits()
    {
        var sanitized = SdfParser.SanitizeSymbolName("123 Main Conveyor-Motor Run Command Very Long Name!!");
        Assert.True(sanitized.Length <= 24);
        Assert.StartsWith("T_", sanitized);
        Assert.DoesNotContain(" ", sanitized);

        var tooLong = new SymbolEntry(new string('A', 25), "I 0.0", "BOOL", "ok");
        var issues = SdfParser.ValidateSymbolEntry(tooLong);
        Assert.Contains(issues, msg => msg.Contains("24-character"));

        var valid = new SymbolEntry("I_S101_ESTOP", "I 0.0", "BOOL", "[P.14] Emergency Stop");
        Assert.Empty(SdfParser.ValidateSymbolEntry(valid));
    }

    [Fact]
    public void SdfRoundtrip()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"step7mcp_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var entries = new[]
            {
                new SymbolEntry("I_S101_ESTOP", "I 0.0", "BOOL", "[P.14] Emergency Stop"),
                new SymbolEntry("Q_KM1_CONV", "Q 4.0", "BOOL", "[P.22] Main Conveyor"),
                new SymbolEntry("FC_MOTOR", "FC 1", "FC 1", "Motor Control"),
            };

            var sdfPath = Path.Combine(tempDir, "symbols.sdf");
            SdfParser.WriteSdfFile(sdfPath, entries, encoding: "auto");

            var loaded = SdfParser.ReadSymbolFile(sdfPath);
            Assert.Equal(3, loaded.Count);
            Assert.Equal("I_S101_ESTOP", loaded[0].Symbol);
            Assert.Equal("I 0.0", loaded[0].Address);
            Assert.Equal("FC 1", loaded[2].Address);
            Assert.Equal("FC 1", loaded[2].DataType);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ParseSeqTabAndFixed()
    {
        var seqText =
            "I_START_PB\tE 0.0\tBOOL\tStart Pushbutton\n" +
            "Q_MOTOR_RUN             A   4.0     BOOL      Motor Contactor\n";

        var parsed = SdfParser.ParseSeqText(seqText);
        Assert.Equal(2, parsed.Count);
        Assert.Equal("I 0.0", parsed[0].Address);
        Assert.Equal("Q 4.0", parsed[1].Address);
        Assert.Equal("Q_MOTOR_RUN", parsed[1].Symbol);
    }

    [Fact]
    public void ParseSdfGermanExport()
    {
        var sdf = "\"E_NOTAUS\",\"E     0.0\",\"BOOL\",\"Not-Aus Taster\"\r\n\"A_MOTOR\",\"A     2.1\",\"BOOL\",\"Hauptmotor\"\r\n";
        var parsed = SdfParser.ParseSdfText(sdf);
        Assert.Equal("I 0.0", parsed[0].Address);
        Assert.Equal("Q 2.1", parsed[1].Address);
    }
}
