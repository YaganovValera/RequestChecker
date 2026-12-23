using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Mail;
using ExcelDataReader;

namespace RequestChecker.Core;

public sealed class RequestSheetParser(ExcelWorkbookReader reader)
{
    internal const string Service = "Услуга";
    internal const string StartDate = "Дата и время начала предоставления доступа";
    internal const string EndDate = "Дата и время окончания предоставления доступа";
    internal const string ExecutiveAuthority = "Наименование ОИВ";
    internal const string SubordinateOrganization = "Наименование подведомственной организации";
    internal const string SubordinateOrganizationAlias = "Наименование подвед. орг.";
    internal const string Initiator = "Инициатор";
    internal const string UserEmail = "Электронная почта пользователя";
    private const string RequestNumber = "Номер Заявки";
    private const string Status = "Статус";

    private static readonly string[] ToCheckHeaders =
        [Service, StartDate, EndDate, ExecutiveAuthority, SubordinateOrganization, Initiator, UserEmail];
    private static readonly string[] ExistingHeaders = [RequestNumber, Service, StartDate, EndDate, Status, UserEmail];
    private static readonly string[] DateFormats = ["dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm"];

    public SheetValidationResult<RequestToCheck> ParseRequestsToCheck(string path, string sheetName,
        CancellationToken cancellationToken = default, string? password = null)
    {
        return Parse<RequestToCheck>(path, sheetName, ToCheckHeaders, (row, start, end) => new RequestToCheck(
            row.Text(Service), start, end, row.Text(ExecutiveAuthority), row.Text(SubordinateOrganization),
            row.Text(Initiator), row.Text(UserEmail), row.SourceRowNumber), MarkDuplicates, cancellationToken, password);
    }

    public SheetValidationResult<ExistingRequest> ParseExistingRequests(string path, string sheetName,
        CancellationToken cancellationToken = default, string? password = null)
    {
        return Parse<ExistingRequest>(path, sheetName, ExistingHeaders, (row, start, end) => new ExistingRequest(
            row.Text(RequestNumber), row.Text(Service), start, end, row.Text(Status),
            row.Text(UserEmail), row.SourceRowNumber)
        {
            FormattedRequestNumber = row.ZeroPaddedNumber(RequestNumber)
        }, null, cancellationToken, password);
    }

    private SheetValidationResult<T> Parse<T>(string path, string sheetName, string[] headers,
        Func<RequestRow, DateTime?, DateTime?, T> createRecord,
        Action<List<ParsedRow<T>>, CancellationToken>? validateDuplicates,
        CancellationToken cancellationToken, string? password)
    {
        ExcelSheetSnapshot snapshot = reader.ReadSnapshot(path, sheetName, cancellationToken, password);
        IReadOnlyList<ExcelRow> source = snapshot.Rows;
        if (source.Count == 0)
            return new(0, [], ["Лист пуст. Добавьте строку заголовков и строки с данными."]);

        List<string> structureErrors = [];
        var columns = MapColumns(source[0], headers, structureErrors);
        int total = source.Count - 1;
        if (total == 0)
            structureErrors.Add("Под строкой заголовков нет строк с данными.");
        if (structureErrors.Count > 0)
            return new(total, [], structureErrors.AsReadOnly());

        List<ParsedRow<T>> parsed = new(total);
        for (int index = 1; index < source.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = new RequestRow(source[index], columns);
            List<string> errors = [];
            foreach (string header in headers)
            {
                if (row.Value(header) is CellError)
                    errors.Add($"{row.Location}: столбец «{header}» содержит значение ошибки Excel.");
                else if (row.Text(header).Length == 0)
                    errors.Add(header is StartDate or EndDate
                        ? $"{row.Location}: столбец «{header}» не заполнен."
                        : $"Столбец «{header}»: обязательное поле не заполнено.");
            }

            DateTime? start = ParseDate(row, StartDate, errors);
            DateTime? end = ParseDate(row, EndDate, errors);
            if (start is DateTime startDate && end is DateTime endDate && endDate < startDate)
                errors.Add($"{row.Location}: столбец «{EndDate}», дата окончания раньше даты начала.");

            string email = row.Text(UserEmail);
            if (email.Length > 0 && !IsEmail(email))
                errors.Add($"Столбец «{UserEmail}»: указан некорректный адрес.");

            parsed.Add(new ParsedRow<T>(createRecord(row, start, end), row, errors));
        }

        validateDuplicates?.Invoke(parsed, cancellationToken);
        List<ValidatedRow<T>> rows = new(total);
        foreach (ParsedRow<T> item in parsed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new ValidatedRow<T>(item.Record, item.Errors.AsReadOnly(),
                item.Errors.Count == 0 ? null : item.Input.CopyValues())
            {
                SourceStartDateFormat = item.Errors.Count == 0 ? null : item.Input.DateFormat(StartDate),
                SourceEndDateFormat = item.Errors.Count == 0 ? null : item.Input.DateFormat(EndDate)
            });
        }

        return new(total, rows.AsReadOnly(), [])
        {
            SourceSheet = snapshot
        };
    }

    private static Dictionary<string, int> MapColumns(ExcelRow headerRow, string[] headers, List<string> errors)
    {
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        string[] normalized = headerRow.Cells.Select(NormalizeHeader).ToArray();

        foreach (string header in headers)
        {
            List<int> matches = [];
            for (int index = 0; index < normalized.Length; index++)
            {
                if (string.Equals(normalized[index], header, StringComparison.OrdinalIgnoreCase)
                    || (header == SubordinateOrganization
                        && string.Equals(normalized[index], SubordinateOrganizationAlias, StringComparison.OrdinalIgnoreCase)))
                    matches.Add(index);
            }

            if (matches.Count == 0)
                errors.Add($"Отсутствует обязательный столбец «{header}».");
            else if (matches.Count > 1)
                errors.Add($"Неоднозначный столбец «{header}»: совпадающие заголовки в столбцах {string.Join(", ", matches.Select(ExcelColumnName))}.");
            else
                columns.Add(header, matches[0]);
        }

        return columns;
    }

    private static string ExcelColumnName(int index)
    {
        string name = "";
        for (int number = index + 1; number > 0; number = (number - 1) / 26)
            name = (char)('A' + (number - 1) % 26) + name;
        return name;
    }

    private static DateTime? ParseDate(RequestRow row, string header, List<string> errors)
    {
        if (row.Value(header) is DateTime native)
        {
            if (ExcelDateFormat.HasTime(row.DateFormat(header)))
                return DateTime.SpecifyKind(native, DateTimeKind.Unspecified);

            AddMissingTimeError(row, header, errors);
            return null;
        }

        string text = row.Text(header);
        if (text.Length == 0)
            return null;
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
            return date;

        if (DateTime.TryParseExact(text, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            AddMissingTimeError(row, header, errors);
        else
            errors.Add($"{row.Location}: столбец «{header}» должен содержать дату и время в формате ДД.ММ.ГГГГ ЧЧ:ММ или ДД.ММ.ГГГГ ЧЧ:ММ:СС.");

        return null;
    }

    private static void AddMissingTimeError(RequestRow row, string header, List<string> errors)
    {
        string boundary = header == StartDate ? "начала" : "окончания";
        errors.Add($"{row.Location}: отсутствует время {boundary} предоставления доступа.");
    }

    private static bool IsEmail(string value) =>
        MailAddress.TryCreate(value, out MailAddress? address)
        && string.Equals(address.Address, value, StringComparison.Ordinal)
        && address.Host.Contains('.')
        && Uri.CheckHostName(address.Host) == UriHostNameType.Dns;

    private static void MarkDuplicates(List<ParsedRow<RequestToCheck>> rows, CancellationToken cancellationToken)
    {
        var groups = new Dictionary<(RequestToCheck Record, string InvalidStart, string InvalidEnd), List<ParsedRow<RequestToCheck>>>();
        foreach (ParsedRow<RequestToCheck> row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = (row.Record with { SourceRowNumber = 0 },
                row.Record.StartDate is null ? row.Input.Text(StartDate) : "",
                row.Record.EndDate is null ? row.Input.Text(EndDate) : "");
            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups.Add(key, group);
            }
            group.Add(row);
        }

        foreach (var group in groups.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Count < 2)
                continue;

            int first = group[0].Record.SourceRowNumber;
            group[0].Errors.Add($"Дубликат заявки: первое повторение в строке {group[1].Record.SourceRowNumber}.");
            foreach (var row in group.Skip(1))
                row.Errors.Add($"Дубликат заявки: совпадает со строкой {first}.");
        }
    }

    private static string ToText(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";

    internal static string NormalizeHeader(object? value) =>
        string.Join(" ", ToText(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private sealed record ParsedRow<T>(T Record, RequestRow Input, List<string> Errors);

    private sealed class RequestRow(ExcelRow row, Dictionary<string, int> columns)
    {
        public int SourceRowNumber => row.SourceRowNumber;

        public string Location => columns.ContainsKey(RequestNumber) && Text(RequestNumber) is { Length: > 0 } number
            ? $"Заявка № {number}, строка {SourceRowNumber}"
            : $"Строка {SourceRowNumber}";

        public object? Value(string header) =>
            columns[header] < row.Cells.Count ? row.Cells[columns[header]] : null;

        public string? DateFormat(string header) => row.NumberFormats?.GetValueOrDefault(columns[header]);

        public string? ZeroPaddedNumber(string header) =>
            Value(header) is IFormattable number && Value(header) is (int or double)
                && DateFormat(header) is { Length: > 1 } format && format.All(character => character == '0')
                ? number.ToString(format, CultureInfo.InvariantCulture)
                : null;

        public string Text(string header) => Value(header) is CellError ? "" : ToText(Value(header));

        public IReadOnlyDictionary<string, object?> CopyValues() => new ReadOnlyDictionary<string, object?>(
            columns.Keys.ToDictionary(header => header, Value, StringComparer.Ordinal));
    }
}
