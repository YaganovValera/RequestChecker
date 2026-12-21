namespace RequestChecker.Core;

public class ExcelReadException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
}

public sealed class ExcelPasswordRequiredException(bool incorrectPassword)
    : ExcelReadException(incorrectPassword ? "Неверный пароль Excel." : "Для открытия книги Excel требуется пароль.")
{
    public bool IncorrectPassword { get; } = incorrectPassword;
}
