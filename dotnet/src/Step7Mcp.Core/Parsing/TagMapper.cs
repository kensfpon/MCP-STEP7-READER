using Step7Mcp.Core.Models;

namespace Step7Mcp.Core.Parsing;

/// <summary>
/// Cross-check and safe tag renaming engine for Siemens STEP 7 Classic.
/// </summary>
public static class TagMapper
{
    private static readonly HashSet<string> IoAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "I", "IB", "IW", "ID", "PIB", "PIW", "PID",
        "Q", "QB", "QW", "QD", "PQB", "PQW", "PQD",
    };

    public static (RenameDiffReport Report, List<SymbolEntry> MergedEntries) BuildRenamePlan(
        IEnumerable<PdfIoCandidate> candidates,
        IEnumerable<SymbolEntry>? existingSymbols = null,
        IEnumerable<UsedAddressInfo>? usedAddresses = null,
        bool includePageRefInComment = true,
        bool autoSanitize = true,
        bool autoResolveCollisions = true,
        bool preserveUnmatchedExisting = true)
    {
        var existingByAddr = new Dictionary<string, SymbolEntry>(StringComparer.Ordinal);
        if (existingSymbols != null)
        {
            foreach (var sym in existingSymbols)
            {
                var normAddr = SdfParser.NormalizeAddress(sym.Address);
                var rawDt = (sym.DataType ?? "").Trim();
                existingByAddr[normAddr] = new SymbolEntry(
                    Symbol: (sym.Symbol ?? "").Trim(),
                    Address: normAddr,
                    DataType: rawDt.Length > 0 ? rawDt : SdfParser.InferDataType(normAddr),
                    Comment: (sym.Comment ?? "").Trim()
                );
            }
        }

        var usedByAddr = new Dictionary<string, UsedAddressInfo>(StringComparer.Ordinal);
        if (usedAddresses != null)
        {
            foreach (var u in usedAddresses)
            {
                usedByAddr[SdfParser.NormalizeAddress(u.Address)] = u;
            }
        }

        var actions = new List<RenameAction>();
        var reportWarnings = new List<string>();
        var candidateList = candidates.ToList();

        var mergedByAddr = preserveUnmatchedExisting
            ? new Dictionary<string, SymbolEntry>(existingByAddr, StringComparer.Ordinal)
            : new Dictionary<string, SymbolEntry>(StringComparer.Ordinal);

        var candidateAddrs = candidateList
            .Where(c => !string.IsNullOrWhiteSpace(c.Address))
            .Select(c => SdfParser.NormalizeAddress(c.Address))
            .ToHashSet(StringComparer.Ordinal);

        var claimedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (addr, sym) in mergedByAddr)
        {
            if (!candidateAddrs.Contains(addr) && sym.Symbol.Length > 0)
                claimedNames[sym.Symbol] = addr;
        }

        var seenCandAddrs = new HashSet<string>(StringComparer.Ordinal);
        int createCount = 0, renameCount = 0, updateCommentCount = 0, unchangedCount = 0, conflictCount = 0;
        var matchedUsedPlc = 0;
        var sparePdfNotInPlc = new List<string>();

        foreach (var cand in candidateList)
        {
            var normAddr = SdfParser.NormalizeAddress(cand.Address);
            var itemWarnings = new List<string>();

            if (normAddr.Length == 0 || !SdfParser.IsValidStep7Address(normAddr))
            {
                conflictCount++;
                actions.Add(new RenameAction(
                    Address: cand.Address,
                    OldSymbol: "",
                    NewSymbol: cand.Symbol ?? "",
                    DataType: string.IsNullOrWhiteSpace(cand.DataType) ? "UNKNOWN" : cand.DataType,
                    OldComment: "",
                    NewComment: cand.Comment ?? "",
                    Status: RenameStatus.Conflict,
                    Warnings: new[] { $"Invalid STEP 7 operand address: '{cand.Address}'." }
                ));
                continue;
            }

            if (!seenCandAddrs.Add(normAddr))
            {
                reportWarnings.Add($"Duplicate PDF candidate for address '{normAddr}' ignored.");
                continue;
            }

            var rawSym = (cand.Symbol ?? "").Trim();
            var newSym = autoSanitize ? SdfParser.SanitizeSymbolName(rawSym, SdfParser.MaxSymbolLength) : rawSym;
            if (newSym != rawSym)
                itemWarnings.Add($"Sanitized symbol '{rawSym}' -> '{newSym}'.");

            var commentParts = new List<string>();
            if (includePageRefInComment && cand.PageNumber.HasValue)
                commentParts.Add($"[P.{cand.PageNumber.Value}]");

            var deviceTag = (cand.DeviceTag ?? "").Trim();
            var candComment = (cand.Comment ?? "").Trim();
            if (deviceTag.Length > 0 && !candComment.Contains(deviceTag, StringComparison.Ordinal))
                commentParts.Add(deviceTag);
            if (candComment.Length > 0)
                commentParts.Add(candComment);

            var newComment = string.Join(" ", commentParts).Trim();
            if (newComment.Length > SdfParser.MaxCommentLength)
            {
                newComment = newComment[..SdfParser.MaxCommentLength].TrimEnd();
                itemWarnings.Add($"Truncated comment to {SdfParser.MaxCommentLength} chars.");
            }

            existingByAddr.TryGetValue(normAddr, out var oldEntry);
            var oldSym = oldEntry?.Symbol ?? "";
            var oldComment = oldEntry?.Comment ?? "";
            var candDt = (cand.DataType ?? "").Trim();
            var dataType = candDt.Length > 0
                ? candDt.ToUpperInvariant()
                : (oldEntry != null ? oldEntry.DataType : SdfParser.InferDataType(normAddr));

            var hasConflict = false;
            if (claimedNames.TryGetValue(newSym, out var conflictAddr) && conflictAddr != normAddr)
            {
                if (autoResolveCollisions)
                {
                    var resolved = MakeUniqueSymbol(newSym, claimedNames);
                    itemWarnings.Add($"Symbol '{newSym}' collided with address '{conflictAddr}'; renamed to '{resolved}'.");
                    newSym = resolved;
                }
                else
                {
                    hasConflict = true;
                    itemWarnings.Add($"Symbol '{newSym}' already assigned to address '{conflictAddr}'.");
                }
            }

            var proposedEntry = new SymbolEntry(newSym, normAddr, dataType, newComment);
            var validationIssues = SdfParser.ValidateSymbolEntry(proposedEntry);
            if (validationIssues.Count > 0)
            {
                itemWarnings.AddRange(validationIssues);
                if (validationIssues.Any(msg =>
                    msg.Contains("exceeds", StringComparison.OrdinalIgnoreCase)
                    || msg.Contains("empty", StringComparison.OrdinalIgnoreCase)
                    || msg.Contains("illegal", StringComparison.OrdinalIgnoreCase)
                    || msg.Contains("not a valid", StringComparison.OrdinalIgnoreCase)))
                {
                    hasConflict = true;
                }
            }

            usedByAddr.TryGetValue(normAddr, out var usedInfo);
            var isUsed = usedInfo != null;
            var usedBlocks = usedInfo != null ? usedInfo.UsedInBlocks.ToList() : new List<string>();
            if (usedByAddr.Count > 0)
            {
                if (isUsed)
                    matchedUsedPlc++;
                else
                    sparePdfNotInPlc.Add(normAddr);
            }

            string status;
            if (hasConflict)
            {
                conflictCount++;
                status = RenameStatus.Conflict;
            }
            else
            {
                claimedNames[newSym] = normAddr;
                mergedByAddr[normAddr] = proposedEntry;
                if (oldEntry == null || oldSym.Length == 0)
                {
                    createCount++;
                    status = RenameStatus.Create;
                }
                else if (oldSym != newSym)
                {
                    renameCount++;
                    status = RenameStatus.Rename;
                }
                else if (oldComment != newComment)
                {
                    updateCommentCount++;
                    status = RenameStatus.UpdateComment;
                }
                else
                {
                    unchangedCount++;
                    status = RenameStatus.Unchanged;
                }
            }

            actions.Add(new RenameAction(
                Address: normAddr,
                OldSymbol: oldSym,
                NewSymbol: newSym,
                DataType: dataType,
                OldComment: oldComment,
                NewComment: newComment,
                Status: status,
                UsedInPlc: isUsed,
                UsedInBlocks: usedBlocks,
                Warnings: itemWarnings
            ));
        }

        var unmappedUsedPlc = usedByAddr
            .Where(kv => IoAreas.Contains(kv.Value.Area)
                && (!mergedByAddr.TryGetValue(kv.Key, out var sym) || sym.Symbol.Length == 0))
            .Select(kv => kv.Key)
            .OrderBy(a => a, StringComparer.Ordinal)
            .ToList();

        sparePdfNotInPlc.Sort(StringComparer.Ordinal);

        var report = new RenameDiffReport(
            TotalCandidates: actions.Count,
            CreateCount: createCount,
            RenameCount: renameCount,
            UpdateCommentCount: updateCommentCount,
            UnchangedCount: unchangedCount,
            ConflictCount: conflictCount,
            MatchedUsedPlcAddresses: matchedUsedPlc,
            UnmappedUsedPlcAddresses: unmappedUsedPlc,
            SparePdfAddressesNotInPlc: sparePdfNotInPlc,
            Actions: actions,
            Warnings: reportWarnings
        );

        var mergedEntries = mergedByAddr.Values
            .OrderBy(e => e.Address, StringComparer.Ordinal)
            .ThenBy(e => e.Symbol, StringComparer.Ordinal)
            .ToList();

        return (report, mergedEntries);
    }

    private static string MakeUniqueSymbol(string baseName, Dictionary<string, string> claimedNames)
    {
        for (var idx = 1; idx < 100; idx++)
        {
            var suffix = $"_{idx}";
            var maxBase = Math.Max(0, SdfParser.MaxSymbolLength - suffix.Length);
            var trimmed = (baseName.Length > maxBase ? baseName[..maxBase] : baseName).TrimEnd('_');
            var candidate = $"{trimmed}{suffix}";
            if (!claimedNames.ContainsKey(candidate))
                return candidate;
        }
        return baseName.Length > SdfParser.MaxSymbolLength
            ? baseName[..SdfParser.MaxSymbolLength]
            : baseName;
    }

    public static string FormatDiffMarkdown(RenameDiffReport report)
    {
        var lines = new List<string>
        {
            "### STEP 7 Tag Rename Dry-Run Summary",
            "",
            $"- **Total Candidates:** {report.TotalCandidates}",
            $"- **Create (New Tag):** {report.CreateCount} | **Rename:** {report.RenameCount} | " +
            $"**Update Comment:** {report.UpdateCommentCount} | **Unchanged:** {report.UnchangedCount} | " +
            $"**Conflicts:** {report.ConflictCount}",
        };

        if (report.MatchedUsedPlcAddresses > 0 || report.UnmappedUsedPlcAddresses.Count > 0)
        {
            lines.Add(
                $"- **PLC Cross-Check:** {report.MatchedUsedPlcAddresses} matched used PLC addresses | " +
                $"{report.UnmappedUsedPlcAddresses.Count} used PLC I/O addresses still unmapped | " +
                $"{report.SparePdfAddressesNotInPlc.Count} PDF addresses not found in scanned blocks");
        }

        lines.Add("");
        lines.Add("| Status | Address | Old Symbol | New Symbol | Type | Used in PLC | Comment | Warnings |");
        lines.Add("|---|---|---|---|---|---|---|---|");

        foreach (var act in report.Actions)
        {
            var usedStr = act.UsedInBlocks.Count > 0
                ? string.Join(", ", act.UsedInBlocks.Take(4))
                : (act.UsedInPlc ? "Yes" : "-");
            var warnStr = act.Warnings.Count > 0 ? string.Join("; ", act.Warnings) : "";
            var oldSym = act.OldSymbol.Length > 0 ? act.OldSymbol : "-";
            lines.Add(
                $"| `{act.Status}` | `{act.Address}` | `{oldSym}` | `{act.NewSymbol}` | " +
                $"`{act.DataType}` | {usedStr} | {act.NewComment} | {warnStr} |");
        }

        if (report.UnmappedUsedPlcAddresses.Count > 0)
        {
            lines.Add("");
            lines.Add(
                "**Used PLC I/O addresses still unmapped:** " +
                string.Join(", ", report.UnmappedUsedPlcAddresses.Take(50).Select(a => $"`{a}`")));
        }

        return string.Join("\n", lines);
    }
}
