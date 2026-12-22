namespace Step7Mcp.Com;

/// <summary>
/// Siemens STEP 7 Classic COM constants (from S7ABATCX.DLL TypeLib).
/// </summary>
public static class Step7Constants
{
    public const string SimaticProgId = "Simatic.Simatic.1";
    public const int BlockContainerType = 1138689;
    public const int SourceContainerType = 1122308;
    public const int DefaultGenerateSourceFlags = 128; // S7GSFDoOverwrite
    public const int GenerateSourceAbsoluteFlag = 32;  // S7GSFAbsoluteSource
    public const int SymbolImportInsert = 0;
    public const int SymbolImportOverwriteName = 1;
    public const int DefaultSymbolImportFlags = 2;     // OverwriteOperandLeading

    public static readonly IReadOnlyDictionary<int, string> BlockTypeMap = new Dictionary<int, string>
    {
        [1138945] = "FB",
        [1138946] = "FC",
        [1138947] = "DB",
        [1138948] = "OB",
        [1138949] = "SDB",
        [1138950] = "UDT",
        [1138951] = "SFC",
        [1138952] = "SFB",
        [1138953] = "VAT",
        [1138955] = "SDBs",
    };

    public static readonly IReadOnlyDictionary<int, string> AddressPriorityMap = new Dictionary<int, string>
    {
        [0] = "Absolute (pre-v5.2)",
        [1] = "Symbolic (pre-v5.2)",
        [2] = "Absolute (since v5.2)",
        [3] = "Symbolic (since v5.2)",
    };

    public static readonly IReadOnlySet<string> DefaultExportBlockTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OB", "FB", "FC", "DB", "UDT" };
}
