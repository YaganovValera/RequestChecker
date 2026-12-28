namespace RequestChecker.App.ViewModels;

public sealed class FreeNumberTableRow(IReadOnlyList<string> cells)
{
    public string this[int index] => (uint)index < (uint)cells.Count ? cells[index] : "";
}
