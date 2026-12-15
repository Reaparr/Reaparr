using System.Security.Cryptography;
using System.Text;

namespace Reaparr.Domain;

public static class FilePathExtensions
{
    public const string TempDownloadFileSuffix = ".reaptemp";
    public const int MaxFileNameComponentLength = 255;
    public static readonly int MaxDownloadFileNameLength = MaxFileNameComponentLength - TempDownloadFileSuffix.Length;

    public static string ClampDownloadFileName(this string fileName) =>
        Path.GetFileName(fileName).ClampFileNameComponent(MaxDownloadFileNameLength);

    public static string AddReaparrTempSuffixToFileName(this string fileName) =>
        $"{fileName.ClampDownloadFileName()}{TempDownloadFileSuffix}";

    public static string ClampFileNameComponent(this string fileName, int maxLength = MaxFileNameComponentLength)
    {
        if (string.IsNullOrEmpty(fileName) || FitsWithinComponentLimit(fileName, maxLength))
            return fileName;

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fileName)))[..8];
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
