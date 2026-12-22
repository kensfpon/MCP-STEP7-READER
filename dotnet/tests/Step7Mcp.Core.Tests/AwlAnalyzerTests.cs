using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;
using Xunit;

namespace Step7Mcp.Core.Tests;

public sealed class AwlAnalyzerTests
{
    private const string SampleAwl = """
ORGANIZATION_BLOCK OB 1
TITLE = Main Program Sweep (Cycle)
VERSION : 0.1
VAR_TEMP
  OB1_EV_CLASS : BYTE ;
  OB1_SCAN_1 : BYTE ;
END_VAR
BEGIN
NETWORK
TITLE = Call Motor & Tank Logic
      CALL FC 1
      CALL FB 10 , DB 10
       START := I 0.0
       STOP  := I 0.1
       RUN   := Q 4.0
END_ORGANIZATION_BLOCK

FUNCTION FC 1 : VOID
TITLE = Conveyor Control
AUTHOR : S7USER
FAMILY : CONV
VERSION : 1.0
BEGIN
NETWORK
TITLE = Interlock and Run
      // Comment mentioning I 99.7 and Q 88.0 should be ignored!
      A     I 0.0
      AN    I 0.1
      A     DB20.DBX 0.0
      L     S5T#5S
      SD    T 1
      A     T 1
      =     M 10.0
      =     Q 4.0
      L     PIW 256
      T     DB20.DBW 2
      L     MW 20
      T     PQW 272
END_FUNCTION

DATA_BLOCK DB 10
TITLE = Instance DB for FB 10
VERSION : 0.1
  FB 10
BEGIN
   RUN := FALSE;
END_DATA_BLOCK

DATA_BLOCK DB 20
TITLE = Shared Process Data
VERSION : 0.1
  STRUCT
   AUTO_ENABLE : BOOL := FALSE; // Auto mode enable bit
   PRESSURE_RAW : INT := 0; // Raw analog input value
  END_STRUCT ;
BEGIN
   AUTO_ENABLE := FALSE;
   PRESSURE_RAW := 0;
END_DATA_BLOCK
""";

    [Fact]
    public void ParseMultipleAwlBlocks()
    {
        var blocks = AwlAnalyzer.ParseAwlSource(SampleAwl);
        Assert.Equal(4, blocks.Count);
        var byId = blocks.ToDictionary(b => b.RawIdentifier);

        var ob1 = byId["OB 1"];
        Assert.Equal("OB", ob1.BlockType);
        Assert.Equal(1, ob1.NetworkCount);
        Assert.Contains("FC 1", ob1.CalledBlocks);
        Assert.Contains("FB 10 (DB 10)", ob1.CalledBlocks);
        Assert.Contains("I 0.0", ob1.UsedAddresses);
        Assert.Contains("Q 4.0", ob1.UsedAddresses);

        var fc1 = byId["FC 1"];
        Assert.Equal("S7USER", fc1.Author);
        Assert.Equal("CONV", fc1.Family);
        Assert.Contains("I 0.0", fc1.UsedAddresses);
        Assert.Contains("I 0.1", fc1.UsedAddresses);
        Assert.Contains("Q 4.0", fc1.UsedAddresses);
        Assert.Contains("M 10.0", fc1.UsedAddresses);
        Assert.Contains("MW 20", fc1.UsedAddresses);
        Assert.Contains("PIW 256", fc1.UsedAddresses);
        Assert.Contains("PQW 272", fc1.UsedAddresses);
        Assert.Contains("T 1", fc1.UsedAddresses);
        Assert.Contains("DB20.DBX 0.0", fc1.UsedAddresses);
        Assert.Contains("DB20.DBW 2", fc1.UsedAddresses);
        Assert.DoesNotContain("I 99.7", fc1.UsedAddresses);
        Assert.DoesNotContain("Q 88.0", fc1.UsedAddresses);

        var db10 = byId["DB 10"];
        Assert.True(db10.IsInstanceDb);
        Assert.Equal("FB 10", db10.InstanceOf);

        var db20 = byId["DB 20"];
        Assert.False(db20.IsInstanceDb);
        Assert.Equal(2, db20.DbFields.Count);
        Assert.Equal("AUTO_ENABLE", db20.DbFields[0].Name);
        Assert.Equal("INT", db20.DbFields[1].DataType);
    }

    [Fact]
    public void UsedAddressInventoryAndFilter()
    {
        var blocks = AwlAnalyzer.ParseAwlSource(SampleAwl);
        var existing = new[] { new SymbolEntry("I_ESTOP", "I 0.0", "BOOL", "Emergency Stop") };

        var ioInv = AwlAnalyzer.BuildUsedAddressInventory(
            blocks,
            existingSymbols: existing,
            areas: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "I", "Q", "PIW", "PQW" });

        var addrs = ioInv.ToDictionary(item => item.Address);
        Assert.Equal(
            new[] { "I 0.0", "I 0.1", "Q 4.0", "PIW 256", "PQW 272" }.OrderBy(x => x),
            addrs.Keys.OrderBy(x => x));
        Assert.Equal("I_ESTOP", addrs["I 0.0"].CurrentSymbol);
        Assert.Equal("", addrs["I 0.1"].CurrentSymbol);
        Assert.Contains("OB 1", addrs["I 0.0"].UsedInBlocks);
        Assert.Contains("FC 1", addrs["I 0.0"].UsedInBlocks);
    }
}
