using System.Globalization;
using System.Numerics;

namespace RequestChecker.Core;

public static class FreeRequestNumberFinder
{
    public static FreeRequestNumberSearchResult Find(
        IReadOnlyList<ValidatedRow<ExistingRequest>> rows,
        CancellationToken cancellationToken = default)
    {
        var entries = new (int SourceRowNumber, string RequestNumber)[rows.Count];
        for (int index = 0; index < rows.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExistingRequest request = rows[index].Record;
            entries[index] = (request.SourceRowNumber, request.RequestNumber);
        }

        return Find(entries, cancellationToken);
    }

    public static FreeRequestNumberSearchResult Find(
        IReadOnlyList<string> requestNumbers,
        CancellationToken cancellationToken = default)
    {
        var entries = new (int SourceRowNumber, string RequestNumber)[requestNumbers.Count];
        for (int index = 0; index < requestNumbers.Count; index++)
            entries[index] = (index + 2, requestNumbers[index]);
        return Find(entries, cancellationToken);
    }

    internal static FreeRequestNumberSearchResult Find(
        IReadOnlyList<(int SourceRowNumber, string RequestNumber)> entries,
        CancellationToken cancellationToken = default)
    {
        var occupied = new HashSet<long>();
        List<InvalidRequestNumber> invalid = [];
        foreach (var (rowNumber, requestNumber) in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryParseOccupiedNumber(requestNumber, out long number, out string? reason))
                occupied.Add(number);
            else
                invalid.Add(new(rowNumber, requestNumber.Trim(), reason!));
        }

        if (occupied.Count == 0)
            return new(null, null, 0, [], invalid.AsReadOnly());

        long[] sorted = occupied.ToArray();
        Array.Sort(sorted);
        long minimum = sorted[0];
        long maximum = sorted[^1];
        List<FreeNumberGap> gaps = [];
        long freeCount = 0;
        for (int index = 1; index < sorted.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long previous = sorted[index - 1];
            long current = sorted[index];
            if (current <= previous + 1)
                continue;

            var gap = new FreeNumberGap(previous + 1, current - 1);
            gaps.Add(gap);
            freeCount = checked(freeCount + gap.Count);
        }

        return new(minimum, maximum, freeCount, gaps.AsReadOnly(), invalid.AsReadOnly());
    }

    internal static bool TryParseOccupiedNumber(string? text, out long number, out string? reason)
    {
        number = 0;
        reason = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            reason = "номер заявки не заполнен.";
            return false;
        }

        string value = text.Trim();
        if (value.Contains('.') || value.Contains(',') || value.Contains('e') || value.Contains('E'))
        {
            reason = IsFractional(value)
                ? "номер заявки должен быть целым числом."
                : "номер заявки не является целым числом.";
            return false;
        }

        if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
        {
            if (number > 0)
                return true;

            reason = "номер заявки должен быть положительным целым числом.";
            number = 0;
            return false;
        }

        if (BigInteger.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
        {
            reason = "номер заявки слишком большой для проверки.";
            return false;
        }

        reason = "номер заявки не является целым числом.";
        return false;
    }

    private static bool IsFractional(string value) =>
        decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out decimal parsed)
        && parsed != decimal.Truncate(parsed);
}
