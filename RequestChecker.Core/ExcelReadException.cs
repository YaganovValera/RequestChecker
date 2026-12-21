namespace RequestChecker.Core;

public sealed class ExcelReadException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
}
