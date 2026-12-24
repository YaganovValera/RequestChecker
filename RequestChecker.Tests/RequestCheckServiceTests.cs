using Microsoft.VisualStudio.TestTools.UnitTesting;
using RequestChecker.Core;

namespace RequestChecker.Tests;

[TestClass]
public sealed class RequestCheckServiceTests
{
    private const string Email = "person@example.test";
    private const string Service = "Тестовая услуга";
    private readonly RequestCheckService service = new();

    [TestMethod]
    [DataRow(2, 10, true, DisplayName = "История полностью покрывает проверяемый период")]
    [DataRow(5, 7, true, DisplayName = "История целиком внутри проверяемого периода")]
    [DataRow(2, 6, true, DisplayName = "Частичное пересечение слева")]
    [DataRow(6, 10, true, DisplayName = "Частичное пересечение справа")]
    [DataRow(4, 8, true, DisplayName = "Одинаковые начало и окончание")]
    [DataRow(4, 7, true, DisplayName = "Одинаковое начало")]
    [DataRow(6, 8, true, DisplayName = "Одинаковое окончание")]
    [DataRow(1, 4, true, DisplayName = "Окончание истории равно началу заявки")]
    [DataRow(8, 10, true, DisplayName = "Начало истории равно окончанию заявки")]
    [DataRow(8, 8, true, DisplayName = "Нулевой период на границе")]
    [DataRow(1, 3, false, DisplayName = "Период до начала")]
    [DataRow(9, 10, false, DisplayName = "Период после окончания")]
    public void Check_UsesInclusiveIntervalBoundaries(int start, int end, bool overlaps)
    {
        CheckResult result = service.Check([Request()], [Existing("001", start: start, end: end)]).Results.Single();

        Assert.AreEqual(overlaps ? CheckStatus.ConflictFound : CheckStatus.NoConflict, result.Status);
        if (overlaps)
            Assert.AreEqual(new ConflictInfo("001", Service, At(start), At(end)), result.Conflicts.Single());
        else
            Assert.IsEmpty(result.Conflicts);
    }

    [TestMethod]
    public void Check_MatchesTrimmedCaseInsensitiveKeysAndReturnsAllConflictsInSourceOrder()
    {
        var report = service.Check(
            [Request(row: 8, email: "  PERSON@example.test ", name: " ТЕСТОВАЯ УСЛУГА "), Request(row: 3, email: "none@example.test")],
            [
                Existing("009", row: 25, name: " тестовая услуга ", status: "Создана"),
                Existing("008", row: 30, email: "other@example.test"),
                Existing("007", row: 31, name: "Тестовая  услуга"),
                Existing("006", row: 28, status: "Закрыта"),
                Existing("005", row: 33, status: "  оТКЛОНЕНА "),
                Existing("004", row: 2, status: "Произвольный статус", start: 8, end: 9)
            ]);

        CollectionAssert.AreEqual(new[] { 8, 3 }, report.Results.Select(row => row.SourceRowNumber).ToArray());
        Assert.AreEqual(CheckStatus.ConflictFound, report.Results[0].Status);
        CollectionAssert.AreEqual(new[] { "009", "006", "004" },
            report.Results[0].Conflicts.Select(conflict => conflict.RequestNumber).ToArray());
        Assert.AreEqual(CheckStatus.UserNotFound, report.Results[1].Status);
    }

    [TestMethod]
    public void Check_DistinguishesDifferentServiceDifferentUserAndRejectedOnlyHistory()
    {
        var report = service.Check(
            [Request(row: 5), Request(row: 6, email: "absent@example.test"), Request(row: 7, email: "rejected@example.test")],
            [
                Existing("010", name: "Тестовая услуга 2"),
                Existing("011", email: "another@example.test"),
                Existing("012", email: "rejected@example.test", status: "Отклонена")
            ]);

        CollectionAssert.AreEqual(new[] { CheckStatus.NoConflict, CheckStatus.UserNotFound, CheckStatus.NoConflict },
            report.Results.Select(result => result.Status).ToArray());
    }

    [TestMethod]
    public void Check_ReportsUserNotFoundWhenHistoryHasNoRecords()
    {
        Assert.AreEqual(CheckStatus.UserNotFound, service.Check([Request()], []).Results.Single().Status);
    }

    [TestMethod]
    public void Check_PreservesOwnValidationErrorsAndContinuesWithOtherRows()
    {
        string[] reasons = ["Не указан инициатор.", "Дата окончания раньше даты начала."];
        var report = service.Check([Request(row: 3, errors: reasons), Request(row: 6)], [Existing("001")]);

        Assert.AreEqual(CheckStatus.InvalidData, report.Results[0].Status);
        CollectionAssert.AreEqual(reasons, report.Results[0].Errors.ToArray());
        Assert.IsEmpty(report.Results[0].Conflicts);
        Assert.AreEqual(3, report.Results[0].Request.SourceRowNumber);
        Assert.AreEqual(CheckStatus.ConflictFound, report.Results[1].Status);
    }

    [TestMethod]
    public void Check_ReportsHistoryErrorsWithoutSilentlyDroppingUncertainMatches()
    {
        var report = service.Check([Request(), Request(email: "other@example.test", row: 5)],
            [
                Existing("001234", row: 15, withMissingStart: true, errors: ["Отсутствует время начала."]),
                Existing("", row: 17, email: "", errors: ["Не указан email."]),
                Existing("001236", row: 20, status: "Отклонена", withMissingStart: true, errors: ["Не указано начало."]),
                Existing("001237", row: 25, email: "other@example.test", name: "Другая услуга", errors: ["Не указан статус."])
            ]);

        Assert.AreEqual(CheckStatus.InvalidData, report.Results[0].Status);
        CollectionAssert.Contains(report.Results[0].Errors.ToArray(), "Заявка № 001234, строка 15: Отсутствует время начала.");
        Assert.AreEqual(CheckStatus.NoConflict, report.Results[1].Status);
        CollectionAssert.AreEqual(new[] { 15, 17, 20, 25 }, report.HistoryErrors.Select(error => error.SourceRowNumber).ToArray());
        Assert.AreEqual("Строка 17", report.HistoryErrors[1].Location);
        CollectionAssert.Contains(report.HistoryErrors[1].Reasons.ToArray(), "Не указан email.");
    }

    [TestMethod]
    public void Check_PreservesConfirmedConflictsAndWarningsFromInvalidHistory()
    {
        var report = service.Check([Request()],
            [
                Existing("008", row: 7),
                Existing("009", row: 9, withMissingStart: true, errors: ["Некорректная дата начала."]),
                Existing("006", row: 10, end: 8),
                Existing("007", row: 12, name: "", errors: ["Услуга не заполнена."])
            ]);
        CheckResult result = report.Results.Single();

        Assert.AreEqual(CheckStatus.ConflictFound, result.Status);
        CollectionAssert.AreEqual(new[] { "008", "006" }, result.Conflicts.Select(item => item.RequestNumber).ToArray());
        CollectionAssert.AreEqual(new[] { "009", "007" }, result.Warnings.Select(item => item.RequestNumber).ToArray());
        Assert.IsEmpty(result.Errors);
        Assert.HasCount(2, report.HistoryErrors);
    }

    [TestMethod]
    public void Check_MissingServiceIsUncertainButKnownDisjointPeriodDoesNotBlock()
    {
        var unknown = Existing("060", name: "", errors: ["Услуга не заполнена."]);
        var disjoint = Existing("", row: 33, start: 9, end: 10, errors: ["Номер заявки не заполнен."]);

        Assert.AreEqual(CheckStatus.InvalidData, service.Check([Request()], [unknown]).Results.Single().Status);
        CheckResult result = service.Check([Request()], [disjoint]).Results.Single();
        Assert.AreEqual(CheckStatus.NoConflict, result.Status);
        Assert.AreEqual(33, result.Warnings.Single().SourceRowNumber);
    }

    [TestMethod]
    [DataRow("xls")]
    [DataRow("xlsx")]
    public void Check_ConsumesParserResultsAndFindsConflictsAtMidnight(string format)
    {
        var parser = new RequestSheetParser(new ExcelWorkbookReader());
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"date-times.{format}");
        var report = service.Check(parser.ParseRequestsToCheck(path, "Проверка").Rows,
            parser.ParseExistingRequests(path, "История").Rows);

        Assert.HasCount(9, report.Results);
        Assert.AreEqual(CheckStatus.InvalidData, report.Results[0].Status);
        Assert.AreEqual(CheckStatus.ConflictFound, report.Results[2].Status);
        Assert.AreEqual(new DateTime(2025, 6, 12), report.Results[2].Conflicts.Single().StartDate);
        Assert.HasCount(6, report.HistoryErrors);
    }

    [TestMethod]
    public void Check_HonorsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() =>
            service.Check([Request()], [Existing("001")], cancellation.Token));
    }

    [TestMethod]
    [DataRow("Отклонена")]
    [DataRow("  оТкЛоНеНа  ")]
    public void Check_ExcludesRejectedRequestsButRecognizesTheirUser(string status)
    {
        var excluded = Existing("000001", status: status);
        Assert.AreEqual(CheckStatus.NoConflict, service.Check([Request()], [excluded]).Results.Single().Status);
        var mixed = service.Check([Request()], [excluded, Existing("000002", row: 3)]).Results.Single();
        Assert.AreEqual(CheckStatus.ConflictFound, mixed.Status);
        Assert.AreEqual("000002", mixed.Conflicts.Single().RequestNumber);
    }

    [TestMethod]
    public void Check_CancelledRequestParticipates()
    {
        var result = service.Check([Request()], [Existing("000001", status: "  оТмЕнЕнА  ")]).Results.Single();
        Assert.AreEqual(CheckStatus.ConflictFound, result.Status);
        Assert.AreEqual("000001", result.Conflicts.Single().RequestNumber);
    }

    [TestMethod]
    public void CheckRegistry_ReturnsBothSidesInSourceOrderAndExcludesInvalidOrRejectedRows()
    {
        var report = service.CheckRegistry([
            Existing("000001", row: 2, start: 4, end: 8),
            Existing("000002", row: 3, start: 8, end: 9, status: " Отменена ", email: " " + Email.ToUpperInvariant(), name: Service.ToUpperInvariant()),
            Existing("000003", row: 4, start: 5, end: 6),
            Existing("000004", row: 5, start: 10, end: 11, endDayOffset: 29),
            Existing("000005", row: 6, status: " Отклонена "),
            Existing("000006", row: 7, name: "Другая услуга", endDayOffset: 29),
            Existing("000007", row: 8, email: "other@example.test", endDayOffset: 29),
            Existing("000008", row: 9, withMissingStart: true, errors: ["Отсутствует время начала."]),
            Existing("000009", row: 10, start: 8, end: 4, errors: ["Некорректный диапазон."]),
        ]);
        CollectionAssert.AreEqual(new[] { "000001", "000002", "000003" }, report.Results.Select(row => row.RequestNumber).ToArray());
        CollectionAssert.AreEqual(new[] { "000002", "000003" }, report.Results[0].Conflicts.Select(row => row.RequestNumber).ToArray());
        Assert.AreEqual("000001", report.Results[1].Conflicts.Single().RequestNumber);
        Assert.AreEqual("000001", report.Results[2].Conflicts.Single().RequestNumber);
        CollectionAssert.AreEqual(new[] { "000008", "000009" }, report.HistoryErrors.Select(row => row.RequestNumber).ToArray());
        Assert.AreEqual(new RegistrySummary(6, 1), report.Registry);
        Assert.IsEmpty(service.CheckRegistry([Existing("001", endDayOffset: 29)]).Results);
    }

    [TestMethod]
    public void CheckRegistry_DoesNotMatchDuplicateRequestNumbers()
    {
        var first = Existing("1701", row: 2, endDayOffset: 29);
        var duplicate = Existing("1701", row: 3, endDayOffset: 29);
        var other = Existing("1702", row: 4, endDayOffset: 29);

        Assert.IsEmpty(service.CheckRegistry([first, duplicate]).Results);

        var results = service.CheckRegistry([first, duplicate, other]).Results;
        CollectionAssert.AreEqual(new[] { "1701", "1701", "1702" }, results.Select(result => result.RequestNumber).ToArray());
        Assert.AreEqual("1702", results[0].Conflicts.Single().RequestNumber);
        Assert.AreEqual("1702", results[1].Conflicts.Single().RequestNumber);
        CollectionAssert.AreEqual(new[] { "1701", "1701" }, results[2].Conflicts.Select(conflict => conflict.RequestNumber).ToArray());
    }

    [TestMethod]
    [DataRow("2026-04-01 10:00", "2026-04-29 12:00", 29, "календарных дней")]
    [DataRow("2026-04-01 23:59", "2026-04-30 00:01", 30, null)]
    [DataRow("2026-05-01 00:01", "2026-05-31 23:59", 31, "календарный день")]
    [DataRow("2026-04-01 10:00", "2026-04-01 12:00", 1, "календарный день")]
    [DataRow("2025-12-15 10:00", "2026-01-13 12:00", 30, null)]
    [DataRow("2028-02-01 00:01", "2028-03-01 23:59", 30, null)]
    public void CheckRegistry_ValidatesInclusiveCalendarDaysForASingleRequest(
        string start, string end, int days, string? expectedUnit)
    {
        var row = Existing("000001");
        row = row with { Record = row.Record with { StartDate = Parse(start), EndDate = Parse(end) } };

        var report = service.CheckRegistry([row]);
        Assert.IsEmpty(report.HistoryErrors);
        Assert.AreEqual(new RegistrySummary(1, expectedUnit is null ? 0 : 1), report.Registry);
        if (expectedUnit is null)
        {
            Assert.IsEmpty(report.Results);
            return;
        }

        var result = report.Results.Single();
        Assert.AreEqual(CheckStatus.ConflictFound, result.Status);
        Assert.AreEqual(days, result.RegistryAccessDurationDays);
        Assert.IsEmpty(result.Conflicts);
        Assert.AreEqual($"Срок действия заявки составляет {days} {expectedUnit} вместо 30.",
            result.GetRegistryConflictReasons().Single());

        static DateTime Parse(string value) => DateTime.ParseExact(value, "yyyy-MM-dd HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);
    }

    [TestMethod]
    public void CheckRegistry_ValidatesDurationOnlyForEligibleRows()
    {
        var report = service.CheckRegistry([
            Existing("1", row: 2, status: " оТКЛОНЕНА "),
            Existing("2", row: 3, withMissingStart: true, errors: ["Отсутствует время начала."]),
            Existing("3", row: 4, start: 8, end: 4),
            Existing("4", row: 5, withMissingStart: true),
        ]);

        Assert.AreEqual(new RegistrySummary(0, 0), report.Registry);
        Assert.IsEmpty(report.Results);
        CollectionAssert.AreEqual(new[] { "2", "3", "4" }, report.HistoryErrors.Select(error => error.RequestNumber).ToArray());
        Assert.AreEqual("Отсутствует время начала.", report.HistoryErrors[0].Reasons.Single());
    }

    [TestMethod]
    public void CheckRegistry_ReportsBothReasonsOnceAndCountsAffectedUsers()
    {
        var report = service.CheckRegistry([
            Existing("1", row: 2, endDayOffset: 29),
            Existing("2", row: 3, endDayOffset: 28),
            Existing("3", row: 4, email: "other@example.test", status: "Отменена"),
        ]);

        Assert.AreEqual(new RegistrySummary(3, 2), report.Registry);
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, report.Results.Select(result => result.SourceRowNumber).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 1 }, report.Results.Select(result => result.ConflictCount).ToArray());
        Assert.AreEqual("2", report.Results[0].Conflicts.Single().RequestNumber);
        Assert.AreEqual("Пересечение периодов доступа.", report.Results[0].GetRegistryConflictReasons().Single());
        Assert.AreEqual("1", report.Results[1].Conflicts.Single().RequestNumber);
        CollectionAssert.AreEqual(new[] { "Пересечение периодов доступа.",
            "Срок действия заявки составляет 29 календарных дней вместо 30." },
            report.Results[1].GetRegistryConflictReasons().ToArray());
        Assert.IsEmpty(report.Results[2].Conflicts);
        Assert.AreEqual("Срок действия заявки составляет 1 календарный день вместо 30.",
            report.Results[2].GetRegistryConflictReasons().Single());
    }

    [TestMethod]
    public void CheckRegistry_SweepsTenThousandIntervals()
    {
        DateTime origin = new(2025, 6, 12);
        var rows = Enumerable.Range(0, 10_000).Select(index =>
        {
            DateTime start = origin.AddMinutes((index / 2) * 3 + index % 2);
            return new ValidatedRow<ExistingRequest>(
                new(index.ToString("D6"), Service, start, start.AddMinutes(1), "Создана", Email, index + 2), [], null);
        }).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = service.CheckRegistry(rows);
        watch.Stop();
        Console.WriteLine($"Registry 10,000 rows: {watch.Elapsed.TotalMilliseconds:F2} ms.");
        Assert.HasCount(10_000, report.Results);
        Assert.IsTrue(report.Results.All(result => result.Conflicts.Count == 1));
    }

    private static ValidatedRow<RequestToCheck> Request(int row = 2, string email = Email, string name = Service, string[]? errors = null)
        => new(new RequestToCheck(name, At(4), At(8), "Орган", "Организация", "Инициатор", email, row), errors ?? [], null);

    private static ValidatedRow<ExistingRequest> Existing(string number, int row = 2, string email = Email,
        string name = Service, string status = "Создана", int start = 4, int end = 8, bool withMissingStart = false,
        string[]? errors = null, int endDayOffset = 0)
        => new(new ExistingRequest(number, name, withMissingStart ? null : At(start), At(end).AddDays(endDayOffset), status, email, row), errors ?? [], null);

    private static DateTime At(int hour) => new(2025, 6, 12, hour, 0, 0);
}
