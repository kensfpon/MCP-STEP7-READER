using System.Text.RegularExpressions;
using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Parsing;

/// <summary>
/// Parser and analyzer for Siemens STEP 7 Classic .AWL / .STL exported source files.
/// </summary>
public static class AwlAnalyzer
{
    private static readonly Regex BlockStartRegex = new(
        @"^\s*(ORGANIZATION_BLOCK|FUNCTION_BLOCK|FUNCTION|DATA_BLOCK|TYPE)\s+(.+?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, string> BlockEndMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ORGANIZATION_BLOCK"] = "END_ORGANIZATION_BLOCK",
        ["FUNCTION_BLOCK"] = "END_FUNCTION_BLOCK",
        ["FUNCTION"] = "END_FUNCTION",
        ["DATA_BLOCK"] = "END_DATA_BLOCK",
        ["TYPE"] = "END_TYPE",
    };

    private static readonly Dictionary<string, string> BlockShortType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ORGANIZATION_BLOCK"] = "OB",
        ["FUNCTION_BLOCK"] = "FB",
        ["FUNCTION"] = "FC",
        ["DATA_BLOCK"] = "DB",
        ["TYPE"] = "UDT",
    };

    private static readonly Regex AbsBlockIdRegex = new(
        @"^(OB|FB|FC|DB|UDT)\s*(\d+)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstanceFbRegex = new(
        @"^\s*(FB|SFB)\s*(\d+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstanceSymFbRegex = new(
        @"^\s*""([^""]+)""\s*$",
        RegexOptions.Compiled);

    private static readonly Regex VarSectionRegex = new(
        @"^\s*(VAR_INPUT|VAR_OUTPUT|VAR_IN_OUT|VAR_TEMP|VAR|STRUCT)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VarEndRegex = new(
        @"^\s*(END_VAR|END_STRUCT)\s*;?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DeclLineRegex = new(
        @"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*:\s*([^;:=]+?)(?:\s*:=\s*([^;]+?))?\s*;\s*(?://\s*(.*))?$",
        RegexOptions.Compiled);

    private static readonly Regex CallRegex = new(
        @"\b(?:CALL|UC|CC)\s+((?:FB|FC|SFB|SFC)\s*\d+|""[^""]+"")(?:\s*,\s*(DB\s*\d+|""[^""]+""))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstrDbElemRegex = new(
        @"(?<![A-Za-z0-9_#])(DB\s*\d+\s*\.\s*(?:DBX\s*\d+\.[0-7]|DB[BWD]\s*\d+))(?![A-Za-z0-9_])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstrBitRegex = new(
        @"(?<![A-Za-z0-9_.#])([IQMEA]\s*\d+\.[0-7])(?![A-Za-z0-9_])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstrWordRegex = new(
        @"(?<![A-Za-z0-9_.#])((?:PI|PQ|PE|PA)[BWD]\s*\d+|[IQMEA][BWD]\s*\d+)(?![A-Za-z0-9_.])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstrTimerCounterRegex = new(
        @"(?<![A-Za-z0-9_.#])([TCZ]\s+\d+)(?![A-Za-z0-9_.#])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InstrTcCompactRegex = new(
        @"(?:^|[\s,])([TCZ]\d+)(?=$|[\s,;])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SingleQuotedLiteralRegex = new(@"'[^']*'", RegexOptions.Compiled);
    private static readonly Regex TypedLiteralRegex = new(@"\b(?:S5T|T|D|TOD|DT|C|B|W|DW|P)#[^\s,;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DoubleQuotedIdentRegex = new(@"""[^""]+""", RegexOptions.Compiled);
    private static readonly Regex DigitsRegex = new(@"\d+", RegexOptions.Compiled);

    private static readonly Dictionary<string, int> AreaOrder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["I"] = 1, ["IB"] = 2, ["IW"] = 3, ["ID"] = 4,
        ["PIB"] = 5, ["PIW"] = 6, ["PID"] = 7,
        ["Q"] = 10, ["QB"] = 11, ["QW"] = 12, ["QD"] = 13,
        ["PQB"] = 14, ["PQW"] = 15, ["PQD"] = 16,
        ["M"] = 20, ["MB"] = 21, ["MW"] = 22, ["MD"] = 23,
        ["T"] = 30, ["C"] = 31, ["DB"] = 40,
    };

    private static string StripCommentAndStrings(string line)
    {
        var noStr = SingleQuotedLiteralRegex.Replace(line, "''");
        var idx = noStr.IndexOf("//", StringComparison.Ordinal);
        return idx >= 0 ? noStr[..idx] : noStr;
    }

    public static List<ParsedBlock> ParseAwlSource(string text)
    {
        var blocks = new List<ParsedBlock>();
        var lines = (text ?? "").Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        var i = 0;

        while (i < lines.Length)
        {
            var m = BlockStartRegex.Match(lines[i]);
            if (!m.Success)
            {
                i++;
                continue;
            }

            var kindFull = m.Groups[1].Value.ToUpperInvariant();
            var endToken = BlockEndMap[kindFull];
            var rawIdPart = m.Groups[2].Value.Trim();

            // FUNCTION FC 1 : VOID -> strip return type
            if (kindFull == "FUNCTION" && rawIdPart.Contains(':'))
            {
                rawIdPart = rawIdPart.Split(':', 2)[0].Trim();
            }

            var blockLines = new List<string> { lines[i] };
            i++;
            while (i < lines.Length)
            {
                blockLines.Add(lines[i]);
                if (lines[i].Trim().ToUpperInvariant().StartsWith(endToken, StringComparison.Ordinal))
                {
                    i++;
                    break;
                }
                i++;
            }

            blocks.Add(ParseSingleBlock(kindFull, rawIdPart, blockLines));
        }

        return blocks;
    }

    private static ParsedBlock ParseSingleBlock(string kindFull, string rawId, List<string> lines)
    {
        var shortType = BlockShortType[kindFull];
        int? blockNum = null;
        string canonicalId;

        var mAbs = AbsBlockIdRegex.Match(rawId);
        if (mAbs.Success)
        {
            blockNum = int.Parse(mAbs.Groups[2].Value);
            canonicalId = $"{shortType} {blockNum}";
        }
        else
        {
            canonicalId = rawId;
        }

        var parsed = new ParsedBlock
        {
            BlockType = shortType,
            BlockNumber = blockNum,
            RawIdentifier = canonicalId,
            RawSource = string.Join("\n", lines),
        };

        var inBegin = false;
        string? section = null;
        var calledSeen = new HashSet<string>(StringComparer.Ordinal);
        var usedSeen = new HashSet<string>(StringComparer.Ordinal);

        for (var idx = 1; idx < lines.Count - 1; idx++)
        {
            var line = lines[idx];
            var stripped = line.Trim();
            var upper = stripped.ToUpperInvariant();

            if (!inBegin)
            {
                if (upper.StartsWith("TITLE", StringComparison.Ordinal))
                {
                    var val = stripped.Contains('=') ? stripped.Split('=', 2)[1].Trim() : "";
                    if (parsed.Title.Length == 0)
                        parsed.Title = val;
                    continue;
                }
                if (upper.StartsWith("VERSION", StringComparison.Ordinal))
                {
                    parsed.Version = stripped.Contains(':') ? stripped.Split(':', 2)[1].Trim() : "";
                    continue;
                }
                if (upper.StartsWith("AUTHOR", StringComparison.Ordinal))
                {
                    parsed.Author = stripped.Contains(':') ? stripped.Split(':', 2)[1].Trim() : "";
                    continue;
                }
                if (upper.StartsWith("FAMILY", StringComparison.Ordinal))
                {
                    parsed.Family = stripped.Contains(':') ? stripped.Split(':', 2)[1].Trim() : "";
                    continue;
                }
                if (upper.StartsWith("NAME", StringComparison.Ordinal))
                {
                    parsed.NameHeader = stripped.Contains(':') ? stripped.Split(':', 2)[1].Trim() : "";
                    continue;
                }
                if (stripped.StartsWith("//", StringComparison.Ordinal) && idx <= 6 && parsed.Comment.Length == 0)
                {
                    parsed.Comment = stripped.TrimStart('/').Trim();
                    continue;
                }

                if (shortType == "DB" && section == null)
                {
                    var mInst = InstanceFbRegex.Match(stripped);
                    if (mInst.Success)
                    {
                        parsed.IsInstanceDb = true;
                        parsed.InstanceOf = $"{mInst.Groups[1].Value.ToUpperInvariant()} {int.Parse(mInst.Groups[2].Value)}";
                        continue;
                    }
                    var mInstSym = InstanceSymFbRegex.Match(stripped);
                    if (mInstSym.Success)
                    {
                        parsed.IsInstanceDb = true;
                        parsed.InstanceOf = $"\"{mInstSym.Groups[1].Value}\"";
                        continue;
                    }
                }

                if (upper == "BEGIN")
                {
                    inBegin = true;
                    section = null;
                    continue;
                }

                var mSec = VarSectionRegex.Match(stripped);
                if (mSec.Success)
                {
                    section = mSec.Groups[1].Value.ToUpperInvariant();
                    continue;
                }
                if (VarEndRegex.IsMatch(stripped))
                {
                    section = null;
                    continue;
                }

                if (section != null)
                {
                    var mDecl = DeclLineRegex.Match(line);
                    if (mDecl.Success)
                    {
                        var field = new DbField(
                            Name: mDecl.Groups[1].Value,
                            DataType: mDecl.Groups[2].Value.Trim(),
                            InitialValue: mDecl.Groups[3].Success ? mDecl.Groups[3].Value.Trim() : "",
                            Comment: mDecl.Groups[4].Success ? mDecl.Groups[4].Value.Trim() : "",
                            Section: section
                        );

                        switch (section)
                        {
                            case "VAR_INPUT": parsed.Inputs.Add(field); break;
                            case "VAR_OUTPUT": parsed.Outputs.Add(field); break;
                            case "VAR_IN_OUT": parsed.InOuts.Add(field); break;
                            case "VAR": parsed.Statics.Add(field); break;
                            case "VAR_TEMP": parsed.Temps.Add(field); break;
                            case "STRUCT": parsed.DbFields.Add(field); break;
                        }
                    }
                }
                continue;
            }

            // Inside BEGIN ... END_*
            if (upper == "NETWORK")
            {
                parsed.NetworkCount++;
                continue;
            }
            if (upper.StartsWith("TITLE", StringComparison.Ordinal))
                continue;

            // Skip initial value assignments inside DATA_BLOCK BEGIN section
            if (shortType == "DB")
                continue;

            var codeLine = StripCommentAndStrings(line).Trim();
            if (codeLine.Length == 0)
                continue;

            foreach (Match mCall in CallRegex.Matches(codeLine))
            {
                var callee = mCall.Groups[1].Value.Trim();
                if (!callee.StartsWith('"'))
                    callee = SdfParser.NormalizeAddress(callee);

                string callSig;
                if (mCall.Groups[2].Success)
                {
                    var instDb = mCall.Groups[2].Value.Trim();
                    var instDbNorm = instDb.StartsWith('"') ? instDb : SdfParser.NormalizeAddress(instDb);
                    callSig = $"{callee} ({instDbNorm})";
                }
                else
                {
                    callSig = callee;
                }

                if (calledSeen.Add(callSig))
                    parsed.CalledBlocks.Add(callSig);
            }

            var maskedLine = codeLine;
            foreach (Match mDb in InstrDbElemRegex.Matches(maskedLine))
            {
                var addr = SdfParser.NormalizeAddress(mDb.Groups[1].Value);
                if (usedSeen.Add(addr))
                    parsed.UsedAddresses.Add(addr);
            }
            maskedLine = InstrDbElemRegex.Replace(maskedLine, " ");
            maskedLine = TypedLiteralRegex.Replace(maskedLine, " ");
            maskedLine = DoubleQuotedIdentRegex.Replace(maskedLine, " ");

            foreach (var regex in new[] { InstrBitRegex, InstrWordRegex, InstrTimerCounterRegex, InstrTcCompactRegex })
            {
                foreach (Match mAddr in regex.Matches(maskedLine))
                {
                    var addr = SdfParser.NormalizeAddress(mAddr.Groups[1].Value);
                    if (addr.Length > 0 && usedSeen.Add(addr))
                        parsed.UsedAddresses.Add(addr);
                }
            }
        }

        return parsed;
    }

    public static List<ParsedBlock> ParseAwlFile(string path, string? encoding = null)
    {
        var text = SdfParser.DecodeBytes(File.ReadAllBytes(path), encoding);
        return ParseAwlSource(text);
    }

    public static List<UsedAddressInfo> BuildUsedAddressInventory(
        IEnumerable<ParsedBlock> blocks,
        IEnumerable<SymbolEntry>? existingSymbols = null,
        IReadOnlySet<string>? areas = null)
    {
        var symByAddr = new Dictionary<string, SymbolEntry>(StringComparer.OrdinalIgnoreCase);
        if (existingSymbols != null)
        {
            foreach (var sym in existingSymbols)
            {
                symByAddr[SdfParser.NormalizeAddress(sym.Address)] = sym;
            }
        }

        var blockRefs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var blk in blocks)
        {
            var blkId = blk.RawIdentifier;
            foreach (var addr in blk.UsedAddresses)
            {
                var norm = SdfParser.NormalizeAddress(addr);
                var area = SdfParser.GetAddressArea(norm);
                if (areas != null && !areas.Contains(area))
                    continue;

                counts[norm] = counts.TryGetValue(norm, out var c) ? c + 1 : 1;
                if (!blockRefs.TryGetValue(norm, out var refs))
                {
                    refs = new List<string>();
                    blockRefs[norm] = refs;
                }
                if (!refs.Contains(blkId))
                    refs.Add(blkId);
            }
        }

        return blockRefs.Keys
            .OrderBy(AddressSortKey)
            .Select(addr =>
            {
                symByAddr.TryGetValue(addr, out var existing);
                return new UsedAddressInfo(
                    Address: addr,
                    Area: SdfParser.GetAddressArea(addr),
                    InferredDataType: existing != null ? existing.DataType : SdfParser.InferDataType(addr),
                    UsedInBlocks: blockRefs[addr],
                    OccurrenceCount: counts[addr],
                    CurrentSymbol: existing?.Symbol ?? "",
                    CurrentComment: existing?.Comment ?? ""
                );
            })
            .ToList();
    }

    private static (int Order, string Area, int N1, int N2) AddressSortKey(string address)
    {
        var area = SdfParser.GetAddressArea(address);
        var matches = DigitsRegex.Matches(address);
        var n1 = matches.Count > 0 ? int.Parse(matches[0].Value) : 0;
        var n2 = matches.Count > 1 ? int.Parse(matches[1].Value) : 0;
        var order = AreaOrder.TryGetValue(area, out var ord) ? ord : 99;
        return (order, area, n1, n2);
    }
}
