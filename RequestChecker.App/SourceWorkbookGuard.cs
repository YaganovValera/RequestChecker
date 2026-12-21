using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32.SafeHandles;

namespace RequestChecker.App;

internal static class SourceWorkbookGuard
{
    public static void CheckDestination(string destination, params string?[] sources)
    {
        string targetPath = Path.GetFullPath(destination);
        FileIdentity? target = ReadIdentity(targetPath);
        foreach (string? source in sources)
        {
            if (source is null)
                continue;

            if (string.Equals(targetPath, Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase)
                || target is FileIdentity existing && existing == ReadIdentity(source))
                throw new IOException("Выберите отдельный файл для отчёта. Исходная книга Excel должна остаться без изменений.");
        }
    }

    private static FileIdentity? ReadIdentity(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out FileInformation information))
                throw new IOException("Не удалось определить, совпадает ли путь отчёта с путём исходной книги.",
                    new Win32Exception(Marshal.GetLastWin32Error()));
            return new FileIdentity(information.Volume, information.IndexHigh, information.IndexLow);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private readonly record struct FileIdentity(uint Volume, uint IndexHigh, uint IndexLow);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public FILETIME Creation;
        public FILETIME Access;
        public FILETIME Write;
        public uint Volume;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Links;
        public uint IndexHigh;
        public uint IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
}
