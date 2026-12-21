namespace RequestChecker.Core;

public static class CheckStatusText
{
    public static string Label(CheckStatus status) => status switch
    {
        CheckStatus.ConflictFound => "Конфликт найден",
        CheckStatus.NoConflict => "Конфликт не найден",
        CheckStatus.UserNotFound => "Пользователь не найден",
        CheckStatus.InvalidData => "Некорректные данные",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
}
