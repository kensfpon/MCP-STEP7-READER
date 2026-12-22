using System.Text;
using System.Text.RegularExpressions;
using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Parsing;

/// <summary>
/// Siemens STEP 7 Classic Symbol Table (.SDF / .SEQ) parser, validator, normalizer, and writer.
/// </summary>
public static partial class SdfParser
{
    public const int MaxSymbolLength = 24;
    public const int MaxCommentLength = 80;

    private static bool _codePagesRegistered;

    private static readonly Dictionary<string, string> GermanToIecArea = new(StringComparer.OrdinalIgnoreCase)
    {
        ["E"] = "I",
        ["EB"] = "IB",
        ["EW"] = "IW",
        ["ED"] = "ID",
        ["A"] = "Q",
        ["AB"] = "QB",
        ["AW"] = "QW",
        ["AD"] = "QD",
        ["PEB"] = "PIB",
        ["PEW"] = "PIW",
        ["PED"] = "PID",
        ["PAB"] = "PQB",
        ["PAW"] = "PQW",
        ["PAD"] = "PQD",
        ["Z"] = "C",
    };

    private static readonly Dictionary<string, string> DataTypeByArea = new(StringComparer.OrdinalIgnoreCase)
    {
        ["I"] = "BOOL",
        ["Q"] = "BOOL",
        ["M"] = "BOOL",
        ["IB"] = "BYTE",
        ["QB"] = "BYTE",
        ["MB"] = "BYTE",
        ["PIB"] = "BYTE",
        ["PQB"] = "BYTE",
        ["IW"] = "WORD",
        ["QW"] = "WORD",
        ["MW"] = "WORD",
        ["PIW"] = "WORD",
        ["PQW"] = "WORD",
        ["ID"] = "DWORD",
        ["QD"] = "DWORD",
        ["MD"] = "DWORD",
        ["PID"] = "DWORD",
        ["PQD"] = "DWORD",
        ["T"] = "TIMER",
        ["C"] = "COUNTER",
        ["DBX"] = "BOOL",
        ["DBB"] = "BYTE",
        ["DBW"] = "WORD",
        ["DBD"] = "DWORD",
    };

    private static readonly HashSet<string> ValidSymbolDataTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "BOOL", "BYTE", "WORD", "DWORD", "INT", "DINT", "REAL", "CHAR",
        "S5TIME", "TIME", "DATE", "TIME_OF_DAY", "TOD", "TIMER", "COUNTER",
        "BLOCK_FB", "BLOCK_FC", "BLOCK_DB", "BLOCK_SDB",
    };

    private static readonly HashSet<string> BlockAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "OB", "FB", "FC", "DB", "SFB", "SFC", "UDT", "VAT", "SDB",
    };

    private static readonly HashSet<string> ValidatableBlockAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "OB", "FB", "FC", "DB", "SFB", "SFC", "UDT", "VAT",
    };

    private static readonly Regex BitAddrRegex = new(
        @"^(I|Q|M|E|A)\s*(\d+)\s*\.\s*([0-7])$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WordAddrRegex = new(
        @"^(IB|IW|ID|QB|QW|QD|MB|MW|MD|PIB|PIW|PID|PQB|PQW|PQD|EB|EW|ED|AB|AW|AD|PEB|PEW|PED|PAB|PAW|PAD)\s*(\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static readonly Regex ObjAddrRegex = new(
        @"^(T|C|Z|OB|FB|FC|DB|SFB|SFC|UDT|VAT|SDB)\s*(\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DbElemRegex = new(
        @"^DB\s*(\d+)\s*\.\s*(DBX|DBB|DBW|DBD)\s*(\d+)(?:\s*\.\s*([0-7]))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static void EnsureCodePages()
    {
        if (!_codePagesRegistered)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _codePagesRegistered = true;
        }
    }

    public static string NormalizeAddress(string raw)
    {
        var text = (raw ?? "").Trim().ToUpperInvariant();
        if (text.Length == 0)
            return "";

        var m = BitAddrRegex.Match(text);
        if (m.Success)
        {
            var area = MapGermanToIec(m.Groups[1].Value);
            var byteIdx = int.Parse(m.Groups[2].Value);
            var bitIdx = int.Parse(m.Groups[3].Value);
            return $"{area} {byteIdx}.{bitIdx}";
        }

        m = WordAddrRegex.Match(text);
        if (m.Success)
        {
            var area = MapGermanToIec(m.Groups[1].Value);
            var num = int.Parse(m.Groups[2].Value);
            return $"{area} {num}";
        }

        m = ObjAddrRegex.Match(text);
        if (m.Success)
        {
            var area = MapGermanToIec(m.Groups[1].Value);
            var num = int.Parse(m.Groups[2].Value);
            return $"{area} {num}";
        }

        m = DbElemRegex.Match(text);
        if (m.Success)
        {
            var dbNum = int.Parse(m.Groups[1].Value);
            var elem = m.Groups[2].Value.ToUpperInvariant();
            var offset = int.Parse(m.Groups[3].Value);
            if (elem == "DBX" && m.Groups[4].Success)
            {
                var bit = int.Parse(m.Groups[4].Value);
                return $"DB{dbNum}.DBX {offset}.{bit}";
            }
            return $"DB{dbNum}.{elem} {offset}";
        }

        return Regex.Replace(text, @"\s+", " ");
    }

    private static string MapGermanToIec(string area)
    {
        var upper = area.ToUpperInvariant();
        return GermanToIecArea.TryGetValue(upper, out var iec) ? iec : upper;
    }

    public static string FormatSdfAddress(string address)
    {
        var norm = NormalizeAddress(address);
        var parts = norm.Split(' ', 2);
        if (parts.Length != 2)
            return norm;

        var area = parts[0];
        var operand = parts[1];
        var pad = Math.Max(1, 10 - area.Length - operand.Length);
        return area + new string(' ', pad) + operand;
    }

    public static string GetAddressArea(string address)
    {
        var norm = NormalizeAddress(address);
        if (norm.Length == 0)
            return "";
        if (norm.StartsWith("DB", StringComparison.Ordinal) && norm.Contains('.'))
            return "DB";
        var spaceIdx = norm.IndexOf(' ');
        return spaceIdx >= 0 ? norm[..spaceIdx] : norm;
    }

    public static string InferDataType(string address)
    {
        var norm = NormalizeAddress(address);
        if (norm.Length == 0)
            return "BOOL";

        var m = DbElemRegex.Match(norm);
        if (m.Success)
        {
            var elem = m.Groups[2].Value.ToUpperInvariant();
            return DataTypeByArea.TryGetValue(elem, out var dbType) ? dbType : "WORD";
        }

        var spaceIdx = norm.IndexOf(' ');
        var area = spaceIdx >= 0 ? norm[..spaceIdx] : norm;
        if (BlockAreas.Contains(area))
            return norm;

        return DataTypeByArea.TryGetValue(area, out var dt) ? dt : "WORD";
    }

    public static bool IsValidStep7Address(string address)
    {
        var text = (address ?? "").Trim().ToUpperInvariant();
        return BitAddrRegex.IsMatch(text)
            || WordAddrRegex.IsMatch(text)
            || ObjAddrRegex.IsMatch(text);
    }

    public static string SanitizeSymbolName(string raw, int maxLen = MaxSymbolLength)
    {
        var cleaned = (raw ?? "").Trim().Replace("\"", "").Replace("'", "");
        cleaned = Regex.Replace(cleaned, @"[\s\-/\\.,:;()\[\]{}]+", "_");
        cleaned = Regex.Replace(cleaned, @"[^\w]", "");
        cleaned = Regex.Replace(cleaned, @"_+", "_").Trim('_');

        if (cleaned.Length == 0)
            cleaned = "TAG";

        if (char.IsDigit(cleaned[0]))
            cleaned = $"T_{cleaned}";

        if (cleaned.Length > maxLen)
            cleaned = cleaned[..maxLen].TrimEnd('_');

        return cleaned;
    }

    public static List<string> ValidateSymbolEntry(SymbolEntry entry)
    {
        var issues = new List<string>();
        var sym = (entry.Symbol ?? "").Trim();

        if (sym.Length == 0)
            issues.Add("Symbol name is empty.");
        if (sym.Length > MaxSymbolLength)
            issues.Add($"Symbol '{sym}' exceeds STEP 7 Classic 24-character limit ({sym.Length} chars).");
        if (sym.Contains('"') || sym.Contains('\n') || sym.Contains('\r'))
            issues.Add($"Symbol '{sym}' contains illegal characters (quotes or newlines).");

        var normAddr = NormalizeAddress(entry.Address);
        if (!IsValidStep7Address(normAddr))
            issues.Add($"Address '{entry.Address}' is not a valid STEP 7 Symbol Table operand.");

        var comment = entry.Comment ?? "";
        if (comment.Length > MaxCommentLength)
            issues.Add($"Comment for '{sym}' exceeds STEP 7 Classic 80-character limit ({comment.Length} chars).");

        var dt = (entry.DataType ?? "").Trim().ToUpperInvariant();
        if (dt.Length > 0)
        {
            var dtNorm = NormalizeAddress(dt);
            var area = GetAddressArea(normAddr);
            if (!ValidatableBlockAreas.Contains(area)
                && !ValidSymbolDataTypes.Contains(dtNorm)
                && !ObjAddrRegex.IsMatch(dtNorm))
            {
                issues.Add($"Unusual STEP 7 data type '{entry.DataType}' for '{sym}' ({normAddr}).");
            }
        }

        return issues;
    }

    internal static string DecodeBytes(byte[] data, string? encodingName = null)
    {
        EnsureCodePages();

        if (!string.IsNullOrEmpty(encodingName))
        {
            var enc = ResolveEncoding(encodingName, throwOnFallback: false);
            return enc.GetString(data);
        }

        // Strict fallback order matching Python: utf-8-sig, utf-8, cp874, cp1252, latin-1
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false)
                .GetString(data, 3, data.Length - 3);
        }

        var candidates = new[] { "utf-8", "cp874", "cp1252", "iso-8859-1" };
        foreach (var name in candidates)
        {
            try
            {
                var enc = ResolveEncoding(name, throwOnFallback: true);
                return enc.GetString(data);
            }
            catch (DecoderFallbackException)
            {
                continue;
            }
        }

        return Encoding.Latin1.GetString(data);
    }

    private static Encoding ResolveEncoding(string name, bool throwOnFallback)
    {
        EnsureCodePages();
        var lower = name.Trim().ToLowerInvariant();
        var decoderFallback = throwOnFallback ? DecoderFallback.ExceptionFallback : DecoderFallback.ReplacementFallback;
        var encoderFallback = throwOnFallback ? EncoderFallback.ExceptionFallback : EncoderFallback.ReplacementFallback;

        return lower switch
        {
            "utf-8" or "utf8" => new UTF8Encoding(false, throwOnInvalidBytes: throwOnFallback),
            "utf-8-sig" => new UTF8Encoding(true, throwOnInvalidBytes: throwOnFallback),
            "cp1252" or "windows-1252" => Encoding.GetEncoding(1252, encoderFallback, decoderFallback),
            "cp874" or "windows-874" => Encoding.GetEncoding(874, encoderFallback, decoderFallback),
            "latin-1" or "iso-8859-1" => Encoding.GetEncoding("iso-8859-1", encoderFallback, decoderFallback),
            _ => Encoding.GetEncoding(name, encoderFallback, decoderFallback),
        };
    }

    public static List<SymbolEntry> ParseSdfText(string text)
    {
        var entries = new List<SymbolEntry>();
        foreach (var row in ParseCsvRows(text))
        {
            if (row.Count == 0 || row.All(c => string.IsNullOrWhiteSpace(c)))
                continue;

            while (row.Count < 4)
                row.Add("");

            var symbol = row[0].Trim();
            var address = NormalizeAddress(row[1]);
            if (address.Length == 0)
                continue;

            var rawDt = row[2].Trim();
            var dataType = ObjAddrRegex.IsMatch(rawDt)
                ? NormalizeAddress(rawDt)
                : rawDt.ToUpperInvariant();
            if (dataType.Length == 0)
                dataType = InferDataType(address);

            var comment = row[3].Trim();
            entries.Add(new SymbolEntry(symbol, address, dataType, comment));
        }

        return entries;
    }

    public static List<SymbolEntry> ParseSeqText(string text)
    {
        var entries = new List<SymbolEntry>();
        using var reader = new StringReader(text ?? "");
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            string symbol, rawAddr, rawDt, comment;
            if (line.Contains('\t'))
            {
                var parts = line.Split('\t').Select(p => p.Trim()).ToList();
                while (parts.Count < 4)
                    parts.Add("");
                symbol = parts[0];
                rawAddr = parts[1];
                rawDt = parts[2];
                comment = parts[3];
            }
            else
            {
                // Classic STEP 7 .SEQ fixed widths:
                // Col 0..24: Symbol (24), Col 24..36: Address (12), Col 36..46: DataType (10), Col 46..: Comment
                symbol = SliceTrim(line, 0, 24);
                rawAddr = SliceTrim(line, 24, 12);
                rawDt = SliceTrim(line, 36, 10);
                comment = line.Length > 46 ? line[46..].Trim() : "";
            }

            var address = NormalizeAddress(rawAddr);
            if (address.Length == 0)
                continue;

            var dataType = ObjAddrRegex.IsMatch(rawDt)
                ? NormalizeAddress(rawDt)
                : (rawDt.Length > 0 ? rawDt.ToUpperInvariant() : InferDataType(address));

            entries.Add(new SymbolEntry(symbol, address, dataType, comment));
        }

        return entries;
    }

    private static string SliceTrim(string s, int start, int length)
    {
        if (start >= s.Length)
            return "";
        var take = Math.Min(length, s.Length - start);
        return s.Substring(start, take).Trim();
    }

    public static string ReadTextWithFallback(string path, string? encoding = null)
        => DecodeBytes(File.ReadAllBytes(path), encoding);

    public static List<SymbolEntry> ReadSymbolFile(string path, string? encoding = null)
    {
        var text = ReadTextWithFallback(path, encoding);
        return string.Equals(Path.GetExtension(path), ".seq", StringComparison.OrdinalIgnoreCase)
            ? ParseSeqText(text)
            : ParseSdfText(text);
    }

    public static string FormatSdfText(IEnumerable<SymbolEntry> entries, bool padAddress = true)
    {
        var sb = new StringBuilder();
        foreach (var entry in entries)
        {
            var addr = padAddress ? FormatSdfAddress(entry.Address) : NormalizeAddress(entry.Address);
            var dtRaw = (entry.DataType ?? "").Trim();
            if (dtRaw.Length == 0)
                dtRaw = InferDataType(entry.Address);

            var dt = ObjAddrRegex.IsMatch(dtRaw)
                ? (padAddress ? FormatSdfAddress(dtRaw) : NormalizeAddress(dtRaw))
                : dtRaw.ToUpperInvariant();

            var comment = (entry.Comment ?? "")
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Trim();
            if (comment.Length > MaxCommentLength)
                comment = comment[..MaxCommentLength];

            var symbol = (entry.Symbol ?? "").Trim();
            if (symbol.Length > MaxSymbolLength)
                symbol = symbol[..MaxSymbolLength];

            sb.Append(CsvQuote(symbol)).Append(',')
              .Append(CsvQuote(addr)).Append(',')
              .Append(CsvQuote(dt)).Append(',')
              .Append(CsvQuote(comment))
              .Append("\r\n");
        }

        return sb.ToString();
    }

    public static string WriteSdfFile(
        string path,
        IEnumerable<SymbolEntry> entries,
        string encoding = "cp1252",
        bool padAddress = true)
    {
        EnsureCodePages();
        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var text = FormatSdfText(entries, padAddress);
        byte[] data;

        if (string.Equals(encoding, "auto", StringComparison.OrdinalIgnoreCase))
        {
            data = EncodeAuto(text);
        }
        else
        {
            data = ResolveEncoding(encoding, throwOnFallback: false).GetBytes(text);
        }

        File.WriteAllBytes(fullPath, data);
        return fullPath;
    }

    private static byte[] EncodeAuto(string text)
    {
        foreach (var name in new[] { "cp1252", "cp874" })
        {
            try
            {
                return ResolveEncoding(name, throwOnFallback: true).GetBytes(text);
            }
            catch (EncoderFallbackException)
            {
                continue;
            }
        }
        return new UTF8Encoding(false).GetBytes(text);
    }

    private static string CsvQuote(string value)
    {
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static List<List<string>> ParseCsvRows(string text)
    {
        var rows = new List<List<string>>();
        if (string.IsNullOrEmpty(text))
            return rows;

        var currentRow = new List<string>();
        var currentField = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(ch);
                }
            }
            else
            {
                if (ch == '"')
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    rows.Add(currentRow);
                    currentRow = new List<string>();
                }
                else
                {
                    currentField.Append(ch);
                }
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            rows.Add(currentRow);
        }

        return rows;
    }
}
