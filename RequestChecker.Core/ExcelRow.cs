namespace RequestChecker.Core;

public sealed record ExcelRow(int SourceRowNumber, IReadOnlyList<object?> Cells)
{
    internal IReadOnlyDictionary<int, string>? NumberFormats { get; init; }
}

public sealed class ExcelSheetSnapshot
{
    internal ExcelSheetSnapshot(string name, IReadOnlyList<ExcelRow> rows, string path, byte[] fingerprint, bool isEncrypted)
    {
        Name = name;
        Rows = rows;
        Path = path;
        Fingerprint = fingerprint;
        IsEncrypted = isEncrypted;
    }

    public string Name { get; }
    public IReadOnlyList<ExcelRow> Rows { get; }
    public bool IsLegacy => string.Equals(System.IO.Path.GetExtension(Path), ".xls", StringComparison.OrdinalIgnoreCase);
    public bool IsEncrypted { get; }
    internal string Path { get; }
    internal byte[] Fingerprint { get; }
}
