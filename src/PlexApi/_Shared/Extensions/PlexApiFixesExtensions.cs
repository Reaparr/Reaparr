using System.Text.RegularExpressions;

namespace Reaparr.PlexApi;

public static class PlexApiFixesExtensions
{
    private static readonly Regex[] _compiledPatterns =
    [
        new Regex(
            @"(?<!\d)(?<quality>4320p|8K)(?!\d)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled,
            TimeSpan.FromSeconds(1)
        ),
        new Regex(
            @"(?<!\d)(?<quality>2160p|4K)(?!\d)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled,
            TimeSpan.FromSeconds(1)
        ),
        new Regex(@"(?<!\d)1440p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)1080p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)720p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)576p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)480p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)360p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)240p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        new Regex(@"(?<!\d)144p(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
    ];

    internal static VideoQuality ToVideoQualityByWidth(int width) =>
        width switch
        {
            >= 7600 => VideoQuality.UHD_8K,
            >= 3800 => VideoQuality.UHD_4K,
            >= 2500 => VideoQuality.QHD,
            >= 1700 => VideoQuality.FullHD,
            >= 1200 => VideoQuality.HD,
            >= 950 => VideoQuality.DVD,
            >= 700 => VideoQuality.SD,
            >= 450 => VideoQuality.nHD,
            >= 300 => VideoQuality.SubSD_CIF,
            _ => VideoQuality.SubSD_144p,
        };

    internal static VideoQuality ToVideoQualityByHeight(int height) =>
        height switch
        {
            >= 3800 => VideoQuality.UHD_8K,
            >= 2000 => VideoQuality.UHD_4K,
            >= 1300 => VideoQuality.QHD,
            >= 1000 => VideoQuality.FullHD,
            >= 700 => VideoQuality.HD,
            >= 560 => VideoQuality.DVD,
            >= 470 => VideoQuality.SD,
            >= 350 => VideoQuality.nHD,
            >= 200 => VideoQuality.SubSD_CIF,
            _ => VideoQuality.SubSD_144p,
        };

    /// <summary>
    /// Sometimes Plex does not return the quality of a media item.
    /// This extension method will parse the filename and return the quality if it can be determined.
    /// </summary>
    /// <param name="filename"> The filename of the media item to parse.</param>
    /// <returns>The quality of the media item as a string, or an empty string if it cannot be determined.</returns>
    public static string ParseQualityFromFileName(this string? filename)
    {
        if (string.IsNullOrWhiteSpace(filename))
            return string.Empty;
        foreach (var regex in _compiledPatterns)
        {
            var match = regex.Match(filename);
            if (match.Success)
                return match.Groups["quality"].Success
                    ? match.Groups["quality"].Value.ToLowerInvariant()
                    : match.Value.ToLowerInvariant();
        }
        return string.Empty;
    }
}
