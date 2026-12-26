using System.Text.RegularExpressions;

namespace Reaparr.PlexApi;

public static partial class MediaFileNameExtensions
{
    // The "1x02" season-by-episode form is constrained to 1-2 digit season / 1-3 digit episode so that
    // pixel resolutions like "1920x1080" or "1280x720" are not mistaken for episode identifiers.
    [GeneratedRegex(
        @"(?:S\d+E\d+|(?<!\d)\d{1,2}x\d{1,3}(?!\d)|\d{4}[-.\s]\d{2}[-.\s]\d{2})",
        RegexOptions.IgnoreCase,
        1000
    )]
    private static partial Regex EpisodeIdentifierRegex();

    [GeneratedRegex(@"\b(?:19\d{2}|20\d{2})\b", RegexOptions.None, 1000)]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"(?:\{|\[)?(?:tmdb|imdb)[-:](?:\d+|tt\d+)(?:\}|\])?|tt\d{7,}", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex ExplicitIdRegex();

    [GeneratedRegex(
        @"\b(?:WEBDL|WEB-DL|WEBRip|WEB-Rip|BluRay|BDRip|BRRip|HDRip|HDTV|DVDRip|Remux)\b",
        RegexOptions.IgnoreCase,
        1000
    )]
    private static partial Regex SourceTagRegex();

    [GeneratedRegex(@"\b(?:720p|1080p|2160p|4k|uhd|480p|576p|1440p|4320p|8k)\b", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex ResolutionRegex();

    [GeneratedRegex(@"\b(?:x264|x265|h264|h265|AVC|HEVC|XviD|DivX|VP9|AV1)\b", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex VideoCodecRegex();

    [GeneratedRegex(@"\b(?:AAC|AC3|EAC3|DTS|DTS-HD|TrueHD|FLAC|Opus|MP3|Atmos)\b", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex AudioTokenRegex();

    [GeneratedRegex(@"\b(?:CD\d+|Part\d+|Disc\d+|DVD\d+)\b", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex MultiPartRegex();

    [GeneratedRegex(
        @"\bpart\s+(?:I{1,3}|IV|VI{0,3}|IX|XI{0,3}|XIV|XVI{0,3}|XIX|XXI{0,3}|\d+)\b",
        RegexOptions.IgnoreCase,
        1000
    )]
    private static partial Regex PartWithRomanOrNumberRegex();

    [GeneratedRegex(@"[a-zA-Z]", RegexOptions.None, 1000)]
    private static partial Regex LetterRegex();

    /// <summary>
    /// Validates whether a media filename is already in a format sufficient for Sonarr/Radarr parsing,
    /// indicating it does not require conversion.
    ///
    /// For TV episodes (with episode identifiers like S01E02):
    /// - At least one letter
    /// - Episode identifier (S01E02, 1x02, or date-based format) - sufficient on its own
    ///
    /// For movies:
    /// - At least one letter
    /// - Identity information (year, or explicit IDs like tmdb/imdb)
    /// - A source tag (WEBDL, WEBRip, BluRay, HDTV, DVDRip, Remux, etc.)
    /// - Technical information (resolution, video codec, or audio codec)
    ///
    /// Exception: Filenames containing multi-part indicators (CD1/CD2, part I/II, Part 1/2, etc.)
    /// always return true, as a better filename cannot be created for multi-part releases.
    /// </summary>
    /// <param name="fileName">The filename to validate (can be a full path or just the filename)</param>
    /// <returns>True if the filename is already in a parseable format; otherwise, false</returns>
    public static bool IsValidMediaFileName(this string? fileName) => IsValidMediaFileName(fileName, HasTechnicalTag);

    internal static bool IsValidMediaFileName(string? fileName, Func<string, bool> hasTechnicalTag)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        try
        {
            if (!LetterRegex().IsMatch(fileName))
                return false;

            var upper = fileName.ToUpperInvariant();
            // Multipart names cannot be improved, and an episode identifier is sufficient on its own.
            if (
                MultiPartRegex().IsMatch(upper)
                || PartWithRomanOrNumberRegex().IsMatch(upper)
                || EpisodeIdentifierRegex().IsMatch(upper)
            )
                return true;

            return (YearRegex().IsMatch(fileName) || ExplicitIdRegex().IsMatch(fileName))
                && SourceTagRegex().IsMatch(upper)
                && hasTechnicalTag(upper);
        }
        catch (RegexMatchTimeoutException)
        {
            // An inconclusive name needs generation, not a failed library sync.
            return false;
        }
    }

    private static bool HasTechnicalTag(string upper)
    {
        return ResolutionRegex().IsMatch(upper) || VideoCodecRegex().IsMatch(upper) || AudioTokenRegex().IsMatch(upper);
    }
}
