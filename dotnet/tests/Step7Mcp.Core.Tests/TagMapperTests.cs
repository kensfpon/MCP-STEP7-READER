using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;
using Xunit;

namespace Step7Mcp.Core.Tests;

public sealed class TagMapperTests
{
    [Fact]
    public void RenamePlanCrossCheckAndCollision()
    {
        const string awl = """
FUNCTION FC 1 : VOID
BEGIN
NETWORK
      A I 0.0
      A I 0.1
      A I 0.2
      = Q 4.0
END_FUNCTION
""";

        var blocks = AwlAnalyzer.ParseAwlSource(awl);
        var existing = new[]
        {
            new SymbolEntry("FC_MAIN", "FC 1", "FC 1", "Main FC"),
            new SymbolEntry("OLD_START", "I 0.0", "BOOL", "Old name"),
        };
        var used = AwlAnalyzer.BuildUsedAddressInventory(blocks, existingSymbols: existing);

        var candidates = new[]
        {
            // German E0.0 -> I 0.0 (rename existing)
            new PdfIoCandidate("E0.0", "I_S101_ESTOP", Comment: "Emergency Stop", DeviceTag: "-S101", PageNumber: 14),
            // Deliberate symbol collision with I 0.0
            new PdfIoCandidate("I 0.1", "I_S101_ESTOP", Comment: "Reset Pushbutton", DeviceTag: "-S102", PageNumber: 14),
            // Valid output
            new PdfIoCandidate("A 4.0", "Q_KM1_MOTOR_RUN", Comment: "Main Motor", DeviceTag: "-KM1", PageNumber: 22),
            // Spare channel not used in PLC
            new PdfIoCandidate("I 0.7", "I_SPARE_07", Comment: "Spare Channel", PageNumber: 14),
        };

        var (report, merged) = TagMapper.BuildRenamePlan(
            candidates: candidates,
            existingSymbols: existing,
            usedAddresses: used);

        Assert.Equal(1, report.RenameCount);
        Assert.Equal(3, report.CreateCount);
        Assert.Equal(0, report.ConflictCount);
        Assert.Equal(3, report.MatchedUsedPlcAddresses);
        Assert.Contains("I 0.2", report.UnmappedUsedPlcAddresses);
        Assert.Contains("I 0.7", report.SparePdfAddressesNotInPlc);

        var byAddr = merged.ToDictionary(e => e.Address);
        Assert.Equal("FC_MAIN", byAddr["FC 1"].Symbol);
        Assert.Equal("I_S101_ESTOP", byAddr["I 0.0"].Symbol);
        Assert.Equal("I_S101_ESTOP_1", byAddr["I 0.1"].Symbol);
        Assert.Equal("[P.14] -S101 Emergency Stop", byAddr["I 0.0"].Comment);
        Assert.Equal("Q_KM1_MOTOR_RUN", byAddr["Q 4.0"].Symbol);

        var md = TagMapper.FormatDiffMarkdown(report);
        Assert.Contains("I_S101_ESTOP", md);
        Assert.Contains("`I 0.2`", md);
    }
}
