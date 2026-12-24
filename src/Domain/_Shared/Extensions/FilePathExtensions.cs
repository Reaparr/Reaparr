using System.Security.Cryptography;
using System.Text;

namespace Reaparr.Domain;

public static class FilePathExtensions
{
    public const string TempDownloadFileSuffix = ".reaptemp";
    public const int MaxFileNameComponentLength = 255;
    public const int WindowsMaxPathLength = 259;
    private const int HASH_LENGTH = 8;
    public static readonly int MaxDownloadFileNameLength = MaxFileNameComponentLength - TempDownloadFileSuffix.Length;

    public static string ClampDownloadFileName(this string fileName) =>
        Path.GetFileName(fileName).ClampFileNameComponent(MaxDownloadFileNameLength);

    public static string ClampDownloadFileName(this string fileName, string? directoryPath) =>
        fileName.TryClampDownloadFileName(directoryPath)
        ?? throw new PathTooLongException("The download directory leaves no space for a safe temporary filename.");

    public static string? TryClampDownloadFileName(this string fileName, string? directoryPath)
    {
        var name = Path.GetFileName(fileName);
        var available = GetMaxDownloadFileNameLength(directoryPath);
        if (available <= 0 || (available < HASH_LENGTH && !FitsWithinComponentLimit(name, available)))
            return null;

        return name.ClampFileNameComponent(available);
    }

    public static string AddReaparrTempSuffixToFileName(this string fileName) =>
        $"{fileName.ClampDownloadFileName()}{TempDownloadFileSuffix}";

    public static string AddReaparrTempSuffixToFileName(this string fileName, string? directoryPath) =>
        $"{fileName.ClampDownloadFileName(directoryPath)}{TempDownloadFileSuffix}";

    public static int GetMaxDownloadFileNameLength(string? directoryPath)
    {
        if (string.IsNullOrEmpty(directoryPath) || !UsesWindowsMaxPathLimit(directoryPath))
            return MaxDownloadFileNameLength;

        var separatorLength = directoryPath[^1] is '\\' or '/' ? 0 : 1;
        var available = WindowsMaxPathLength - directoryPath.Length - separatorLength - TempDownloadFileSuffix.Length;
        return Math.Clamp(available, 0, MaxDownloadFileNameLength);
    }

    private static bool UsesWindowsMaxPathLimit(string directoryPath) =>
        OperatingSystem.IsWindows() || IsWindowsDriveOrUncPath(directoryPath);

    private static bool IsWindowsDriveOrUncPath(string path) =>
        (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
        || path.StartsWith(@"\\", StringComparison.Ordinal);

    public static bool IsValidDownloadRoot(this string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
            return false;

        if (
            OperatingSystem.IsWindows()
            || path.StartsWith('\\')
            || path.StartsWith("//", StringComparison.Ordinal)
            || path is [_, ':', ..]
        )
            return GetWindowsRootLength(path) > 0;

        return Path.IsPathFullyQualified(path);
    }

    // Check the configured path itself: appending a category can turn a bare server into a share.
    public static int GetWindowsRootLength(string path)
    {
        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
            return 2;
        if (!path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal))
            return 0;

        var serverEnd = path.AsSpan(2).IndexOfAny('\\', '/');
        if (serverEnd <= 0)
            return 0;
        var shareStart = serverEnd + 3;
        var rest = path.AsSpan(shareStart);
        var shareEnd = rest.IndexOfAny('\\', '/');
        var share = shareEnd < 0 ? rest : rest[..shareEnd];
        return share.IsWhiteSpace() || share is "." or ".." ? 0 : shareStart + share.Length;
    }

    public static string ClampFileNameComponent(this string fileName, int maxLength = MaxFileNameComponentLength)
    {
        if (string.IsNullOrEmpty(fileName) || FitsWithinComponentLimit(fileName, maxLength))
            return fileName;

        if (maxLength < HASH_LENGTH)
            throw new PathTooLongException("The download directory leaves no space for a unique shortened filename.");

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fileName)))[..HASH_LENGTH];
        if (maxLength == HASH_LENGTH)
            return hash;
        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);

        var suffix = $"_{hash}{extension}";
        if (!FitsWithinComponentLimit(suffix, maxLength - 1))
        {
            suffix = $"_{hash}";
            stem = fileName;
        }

        var maxStemChars = maxLength - suffix.Length;
        var maxStemBytes = maxLength - Encoding.UTF8.GetByteCount(suffix);
        return $"{TruncateToLimits(stem, maxStemChars, maxStemBytes)}{suffix}";
    }

    public static string RemoveReapTempSuffix(this string filePath) =>
        filePath.EndsWith(TempDownloadFileSuffix, StringComparison.OrdinalIgnoreCase)
            ? filePath[..^TempDownloadFileSuffix.Length]
            : filePath;

    private static bool FitsWithinComponentLimit(string value, int maxLength) =>
        value.Length <= maxLength && Encoding.UTF8.GetByteCount(value) <= maxLength;

    private static string TruncateToLimits(string value, int maxChars, int maxBytes)
    {
        var chars = 0;
        var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var nextChars = chars + rune.Utf16SequenceLength;
            var nextBytes = bytes + rune.Utf8SequenceLength;
            if (nextChars > maxChars || nextBytes > maxBytes)
                break;

            chars = nextChars;
            bytes = nextBytes;
        }

        return value[..chars];
    }
}
