namespace RequestChecker.Core;

public sealed record FreeNumberGap(long Start, long End)
{
    public long Count => End - Start + 1;
}

public sealed record InvalidRequestNumber(int SourceRowNumber, string Value, string Reason);

public sealed class FreeRequestNumberSearchResult
{
    public const int MaxExpandedNumbers = 10_000;
    public const int ExcelMaxDataRows = 1_048_575;
    public const string NoValidNumbersMessage = "Нет корректных номеров для проверки";
    public const string NoFreeNumbersMessage = "Свободные номера не найдены";
    public const string SheetName = "Свободные номера";
    public const string SheetTitle = "Свободные номера заявок";
    public const string NumberHeader = "Свободный номер заявки";
    public const int ExportColumns = 10;

    public FreeRequestNumberSearchResult(
        long? minimum,
        long? maximum,
        long freeCount,
        IReadOnlyList<FreeNumberGap> gaps,
        IReadOnlyList<InvalidRequestNumber> invalidNumbers)
    {
        Minimum = minimum;
        Maximum = maximum;
        FreeCount = freeCount;
        Gaps = gaps;
        InvalidNumbers = invalidNumbers;
        ListedNumbers = RequiresCompactDisplay ? [] : Expand(gaps, freeCount);
        DisplayItems = BuildDisplayItems();
        CopyText = BuildCopyText();
        StatusMessage = !HasValidNumbers ? NoValidNumbersMessage
            : freeCount == 0 ? NoFreeNumbersMessage
            : "";
    }

    public long? Minimum { get; }
    public long? Maximum { get; }
    public long FreeCount { get; }
    public IReadOnlyList<FreeNumberGap> Gaps { get; }
    public IReadOnlyList<long> ListedNumbers { get; }
    public IReadOnlyList<string> DisplayItems { get; }
    public IReadOnlyList<InvalidRequestNumber> InvalidNumbers { get; }
    public string CopyText { get; }
    public string StatusMessage { get; }
    public bool HasValidNumbers => Minimum is not null && Maximum is not null;
    public bool RequiresCompactDisplay => FreeCount > MaxExpandedNumbers;
    public bool RequiresCompactExport => FreeCount > ExcelMaxDataRows;
    public bool HasInvalidNumbers => InvalidNumbers.Count > 0;

    public IEnumerable<long> EnumerateFreeNumbers()
    {
        foreach (FreeNumberGap gap in Gaps)
        {
            for (long number = gap.Start; ; number++)
            {
                yield return number;
                if (number == gap.End)
                    break;
            }
        }
    }

    public string InvalidNumbersWarning
    {
        get
        {
            if (InvalidNumbers.Count == 0)
                return "";

            const int previewLimit = 20;
            var lines = InvalidNumbers.Take(previewLimit)
                .Select(item => string.IsNullOrWhiteSpace(item.Value)
                    ? $"Строка {item.SourceRowNumber}: {item.Reason}"
                    : $"Строка {item.SourceRowNumber}: «{item.Value}» — {item.Reason}");
            string warning = $"Некорректные номера не участвуют в проверке: {InvalidNumbers.Count}."
                + Environment.NewLine + string.Join(Environment.NewLine, lines);
            if (InvalidNumbers.Count > previewLimit)
                warning += Environment.NewLine + $"И ещё {InvalidNumbers.Count - previewLimit}.";
            return warning;
        }
    }

    private IReadOnlyList<string> BuildDisplayItems()
    {
        if (!HasValidNumbers || FreeCount == 0)
            return [];
        if (RequiresCompactDisplay)
            return Array.AsReadOnly(Gaps.Select(FormatGap).ToArray());
        return Array.AsReadOnly(ListedNumbers.Select(number => number.ToString()).ToArray());
    }

    private string BuildCopyText()
    {
        if (!HasValidNumbers)
            return NoValidNumbersMessage;
        if (FreeCount == 0)
            return NoFreeNumbersMessage;
        if (RequiresCompactDisplay)
            return string.Join(Environment.NewLine, Gaps.Select(gap => $"{gap.Start}\t{gap.End}\t{gap.Count}"));
        return string.Join(Environment.NewLine, ListedNumbers);
    }

    internal static string FormatGap(FreeNumberGap gap) =>
        gap.Start == gap.End ? gap.Start.ToString() : $"{gap.Start}–{gap.End} ({gap.Count})";

    private static IReadOnlyList<long> Expand(IReadOnlyList<FreeNumberGap> gaps, long freeCount)
    {
        if (freeCount == 0)
            return [];

        var numbers = new long[checked((int)freeCount)];
        int index = 0;
        foreach (FreeNumberGap gap in gaps)
        {
            for (long number = gap.Start; ; number++)
            {
                numbers[index++] = number;
                if (number == gap.End)
                    break;
            }
        }

        return Array.AsReadOnly(numbers);
    }
}
