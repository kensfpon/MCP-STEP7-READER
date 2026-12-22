using Step7Mcp.Core.Models;
using Step7Mcp.Core.Parsing;
using Xunit;

namespace Step7Mcp.Core.Tests;

public sealed class OpenProjectTitleParserTests
{
    [Fact]
    public void ParseSimaticWindowTitles()
    {
        Assert.Null(OpenProjectTitleParser.ParseWindowTitle("SIMATIC Manager"));
        Assert.Null(OpenProjectTitleParser.ParseWindowTitle(""));

        Assert.Equal(
            ("ZEn01_09_STEP7__Zebra", @"C:\Program Files (x86)\Siemens\Step7\Examples\zen01_09"),
            OpenProjectTitleParser.ParseWindowTitle(
                @"SIMATIC Manager - [ZEn01_09_STEP7__Zebra -- C:\Program Files (x86)\Siemens\Step7\Examples\zen01_09]"));

        Assert.Equal(
            ("Line1_Conv", @"D:\PLC\Line1_Conv"),
            OpenProjectTitleParser.ParseWindowTitle(
                @"SIMATIC Manager - [Line1_Conv (Component view) -- D:\PLC\Line1_Conv]"));

        Assert.Equal(
            ("Anlage_A", @"D:\S7\Anlage_A"),
            OpenProjectTitleParser.ParseWindowTitle(
                @"SIMATIC Manager - [Anlage_A (Komponentensicht) -- D:\S7\Anlage_A]"));

        Assert.Equal(
            ("Line2_Pack", @"D:\PLC\Line2_Pack"),
            OpenProjectTitleParser.ParseWindowTitle(@"Line2_Pack -- D:\PLC\Line2_Pack"));

        Assert.Equal(
            ("Line1_Conv", ""),
            OpenProjectTitleParser.ParseWindowTitle(
                @"LAD/STL/FBD - [FC1 -- Line1_Conv\SIMATIC 300(1)\CPU 315-2 DP\S7 Program(1)\Blocks]"));
    }

    [Fact]
    public void DetectOpenProjectsMatchesRegisteredAndDeduplicates()
    {
        var registered = new[]
        {
            new ProjectInfo("ZEn01_09_STEP7__Zebra", @"C:\Program Files (x86)\Siemens\Step7\Examples\zen01_09"),
            new ProjectInfo("ZEn01_10_STEP7__Com_SFB", @"C:\Program Files (x86)\Siemens\Step7\Examples\zen01_10"),
        };

        var mockWindows = new List<(int Pid, string Title, bool IsMainWindow)>
        {
            (1234, @"SIMATIC Manager - [ZEn01_09_STEP7__Zebra (Component view) -- C:\Program Files (x86)\Siemens\Step7\Examples\zen01_09]", true),
            (1234, @"ZEn01_09_STEP7__Zebra -- C:\Program Files (x86)\Siemens\Step7\Examples\zen01_09", false),
            (1234, @"ZEn01_10_STEP7__Com_SFB -- C:\Program Files (x86)\Siemens\Step7\Examples\zen01_10", false),
        };

        var scan = OpenProjectTitleParser.BuildScanResult(new[] { 1234 }, mockWindows, registered);
        Assert.True(scan.SimaticManagerRunning);
        Assert.Equal(2, scan.OpenProjects.Count);
        Assert.Equal("ZEn01_09_STEP7__Zebra", scan.OpenProjects[0].ProjectName);
        Assert.Equal("ZEn01_09_STEP7__Zebra", scan.OpenProjects[0].MatchedRegisteredName);
        Assert.Equal("ZEn01_10_STEP7__Com_SFB", scan.OpenProjects[1].ProjectName);
    }

    [Fact]
    public void DetectWhenSimaticManagerNotRunning()
    {
        var scan = OpenProjectTitleParser.BuildScanResult(
            Array.Empty<int>(),
            Array.Empty<(int, string, bool)>(),
            Array.Empty<ProjectInfo>());

        Assert.False(scan.SimaticManagerRunning);
        Assert.Empty(scan.OpenProjects);
    }
}
