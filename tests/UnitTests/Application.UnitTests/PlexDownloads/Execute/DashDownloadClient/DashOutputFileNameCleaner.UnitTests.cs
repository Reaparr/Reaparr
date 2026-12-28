namespace Reaparr.Application.UnitTests;

public class DashOutputFileNameCleanerUnitTests
{
    [Test]
    [Arguments("4 for Texas (1963).avi", VideoQuality.FullHD, "4.for.Texas.1963.WEB-DL.1080p.mkv")]
    [Arguments(
        "Nine.and.a.Half.Weeks.1986.1080p.BluRay.DTS.x264-HDMaNiAcS.mkv",
        VideoQuality.FullHD,
        "Nine.and.a.Half.Weeks.1986.WEB-DL.1080p.mkv"
    )]
    [Arguments("22 July (2018) WEBDL-2160p.mkv", VideoQuality.UHD_4K, "22.July.2018.WEB-DL.2160p.mkv")]
    [Arguments(
        "The Amityville Horror (1979) [imdb-tt0078767][tmdb-11449][Bluray-2160p][HDR][HDR10][AC3 5.1][x265].mp4",
        VideoQuality.UHD_4K,
        "The.Amityville.Horror.1979.imdb-tt0078767.tmdb-11449.WEB-DL.2160p.mkv"
    )]
    [Arguments(
        "风味原产地·潮汕.Flavorful.Origins.S01E06.1080p.NF.WEB-DL.DDP2.0.x264-Ao.mkv",
        VideoQuality.FullHD,
        "风味原产地·潮汕.Flavorful.Origins.S01E06.NF.Ao.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "Ōoku - The Inner Chambers - S01E04 - Episode 4 WEBDL-1080p.mkv",
        VideoQuality.FullHD,
        "Ōoku.The.Inner.Chambers.S01E04.Episode.4.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "Øen (2019) - S01E05 [DANiSH WEBRip-1080p h264 8bit 2.0ch AAC].mkv",
        VideoQuality.FullHD,
        "Øen.2019.S01E05.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "Årgang 20 - S05E03 - Episode 3 WEBDL-1080p.mkv",
        VideoQuality.FullHD,
        "Årgang.20.S05E03.Episode.3.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "¿A Qué Estás Esperando! (2024) - S01E04 [WEBDL-1080p 8-bit h264 EAC3 2.0][ES]-NTb.mkv",
        VideoQuality.FullHD,
        "¿A.Qué.Estás.Esperando!.2024.S01E04.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "wtFOCK (2018) - S01E09 [WEBDL-1080p 8-bit h264 AAC 2.0][NL]-BTN.mkv",
        VideoQuality.FullHD,
        "wtFOCK.2018.S01E09.WEB-DL.1080p.mkv"
    )]
    [Arguments("title_t11.mkv", VideoQuality.FullHD, "title.t11.WEB-DL.1080p.mkv")]
    [Arguments(
        "the.road.trip.s01e04.repack.dv.2160p.web.h265-nhtfs.mkv",
        VideoQuality.UHD_4K,
        "the.road.trip.s01e04.web.nhtfs.WEB-DL.2160p.mkv"
    )]
    [Arguments(
        "ted - S01E02 - My Two Dads Bluray-1080p.mkv",
        VideoQuality.FullHD,
        "ted.S01E02.My.Two.Dads.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "south.park.s22e04.1080p.bluray.x264-turmoil.mkv",
        VideoQuality.FullHD,
        "south.park.s22e04.turmoil.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "sMothered - S01E05 - Make Room For Mom WEBDL-1080p.mkv",
        VideoQuality.FullHD,
        "sMothered.S01E05.Make.Room.For.Mom.WEB-DL.1080p.mkv"
    )]
    [Arguments("rick and morty S04 E03.mkv", VideoQuality.FullHD, "rick.and.morty.S04.E03.WEB-DL.1080p.mkv")]
    [Arguments(
        "pet (2020) - S01E06.006 - BACK DOOR [Bluray-1080p Remux][8bit][h264][FLAC 2.0][JA]-npz.mkv",
        VideoQuality.FullHD,
        "pet.2020.S01E06.WEB-DL.1080p.mkv"
    )]
    [Arguments(
        "lol-) (2011) - S01E08 [HDTV-720p 8-bit x264 AC3 5.1]-BAWLS.mkv",
        VideoQuality.HD,
        "lol.2011.S01E08.WEB-DL.720p.mkv"
    )]
    [Arguments(
        "Show.Name.2024.S01E01.E02.1080p.WEB-DL.DDP5.1.x265-Group.mkv",
        VideoQuality.FullHD,
        "Show.Name.2024.S01E01.E02.WEB-DL.1080p.mkv"
    )]
    public void ShouldNormalizeToSceneStyleWebDlAndMkv_WhenInputContainsMixedReleaseTokens(
        string input,
        VideoQuality quality,
        string expected
    )
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, quality);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    public void ShouldUseProvidedQualityAndNotKeepOriginalQualityTokens_WhenOriginalContainsDifferentQuality()
    {
        // Arrange
        const string input = "All Quiet on the Western Front (2022) 4K.mkv";

        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, VideoQuality.HD);

        // Assert
        result.ShouldBe("All.Quiet.on.the.Western.Front.2022.WEB-DL.720p.mkv");
    }

    [Test]
    [Arguments(
        "All Quiet on the Western Front (2022) 4K.mkv",
        VideoQuality.Unknown,
        "All.Quiet.on.the.Western.Front.2022.WEB-DL.mkv"
    )]
    [Arguments(
        "All Quiet on the Western Front (2022) 4K.mkv",
        VideoQuality.None,
        "All.Quiet.on.the.Western.Front.2022.WEB-DL.mkv"
    )]
    [Arguments("Show.Name.2024.S01E01.1080p.WEB-DL.mkv", VideoQuality.Unknown, "Show.Name.2024.S01E01.WEB-DL.mkv")]
    public void ShouldOmitResolutionToken_WhenQualityIsUnknown(string input, VideoQuality quality, string expected)
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, quality);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    [Arguments("22 July (2018) WEBDL-2160p.mkv", 2160, "22.July.2018.WEB-DL.2160p.mkv")]
    [Arguments("Show (2024).mkv", 1088, "Show.2024.WEB-DL.1088p.mkv")]
    [Arguments("Show.Name.2024.S01E01.1080p.WEB-DL.mkv", null, "Show.Name.2024.S01E01.WEB-DL.mkv")]
    [Arguments("Show (2024).mkv", null, "Show.2024.WEB-DL.mkv")]
    public void ShouldUseExactManifestHeightOrOmitResolution_WhenNormalizingWithHeight(
        string input,
        int? height,
        string expected
    )
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, height);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    [Arguments("AEGIS.1x01.Ep1.WEB-DL.1080p.mkv", null, "AEGIS.1x01.Ep1.WEB-DL.mkv")]
    [Arguments("AEGIS.1x01.Ep1.WEB-DL.1080p.mkv", 720, "AEGIS.1x01.Ep1.WEB-DL.720p.mkv")]
    [Arguments("Show.WEB-DL.1088p.mkv", null, "Show.WEB-DL.mkv")]
    public void ShouldNotRetainStaleQualityToken_WhenRetryingWithAnAlreadyNormalizedName(
        string input,
        int? height,
        string expected
    )
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, height);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    public void ShouldNotDuplicateWebDlTokens_WhenNormalizingAnAlreadyNormalizedName()
    {
        // Arrange
        var firstPass = DashOutputFileNameCleaner.NormalizeForDashOutput("AEGIS - 1x01 - Ep1.mov", VideoQuality.FullHD);

        // Act
        var secondPass = DashOutputFileNameCleaner.NormalizeForDashOutput(firstPass, VideoQuality.FullHD);

        // Assert
        secondPass.ShouldBe("AEGIS.1x01.Ep1.WEB-DL.1080p.mkv");
    }

    [Test]
    public void ShouldStripFilesystemInvalidCharacters_WhenNormalizingFileNameTokens()
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(
            "Show: Name? * \"<test>|.mkv",
            VideoQuality.FullHD
        );

        // Assert
        result.ShouldBe("Show.Name.test.WEB-DL.1080p.mkv");
    }

    [Test]
    [Arguments("", VideoQuality.FullHD, "download.WEB-DL.1080p.mkv")]
    [Arguments("   ", VideoQuality.HD, "download.WEB-DL.720p.mkv")]
    [Arguments("", VideoQuality.Unknown, "download.WEB-DL.mkv")]
    public void ShouldUseDefaultDownloadName_WhenInputIsEmptyOrWhitespace(
        string input,
        VideoQuality quality,
        string expected
    )
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, quality);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    [Arguments("", null, "download.WEB-DL.mkv")]
    [Arguments("   ", 720, "download.WEB-DL.720p.mkv")]
    public void ShouldUseDefaultDownloadName_WhenInputIsEmptyOrWhitespaceAndHeightIsUsed(
        string input,
        int? height,
        string expected
    )
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, height);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    public void ShouldUseDefaultDownloadName_WhenInputIsNullAndHeightIsUnknown()
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(null!, null);

        // Assert
        result.ShouldBe("download.WEB-DL.mkv");
    }

    [Test]
    public void ShouldUseDefaultDownloadName_WhenInputIsNull()
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(null!, VideoQuality.HD);

        // Assert
        result.ShouldBe("download.WEB-DL.720p.mkv");
    }

    [Test]
    public void ShouldProduceDistinctOutputNames_WhenSeasonEpisodeTokensDiffer()
    {
        // Arrange
        const string first = "Show.2024.S01E01.1080p.WEB-DL.mkv";
        const string second = "Show.2024.S01E02.1080p.WEB-DL.mkv";

        // Act
        var firstResult = DashOutputFileNameCleaner.NormalizeForDashOutput(first, VideoQuality.FullHD);
        var secondResult = DashOutputFileNameCleaner.NormalizeForDashOutput(second, VideoQuality.FullHD);

        // Assert
        firstResult.ShouldBe("Show.2024.S01E01.WEB-DL.1080p.mkv");
        secondResult.ShouldBe("Show.2024.S01E02.WEB-DL.1080p.mkv");
    }

    [Test]
    public void ShouldProduceDistinctOutputNames_WhenMovieReleaseYearsDiffer()
    {
        // Arrange
        const string first = "The Movie (2020).mkv";
        const string second = "The Movie (2021).mkv";

        // Act
        var firstResult = DashOutputFileNameCleaner.NormalizeForDashOutput(first, VideoQuality.FullHD);
        var secondResult = DashOutputFileNameCleaner.NormalizeForDashOutput(second, VideoQuality.FullHD);

        // Assert
        firstResult.ShouldBe("The.Movie.2020.WEB-DL.1080p.mkv");
        secondResult.ShouldBe("The.Movie.2021.WEB-DL.1080p.mkv");
    }

    [Test]
    [Arguments("The Movie (2020) [tmdb-100].mkv", "The.Movie.2020.tmdb-100.WEB-DL.1080p.mkv")]
    [Arguments("The Movie (2020) [tmdb-200].mkv", "The.Movie.2020.tmdb-200.WEB-DL.1080p.mkv")]
    [Arguments("The Movie (2020) tmdb:100.mkv", "The.Movie.2020.tmdb-100.WEB-DL.1080p.mkv")]
    public void ShouldAppendDatabaseIdsToDisambiguateSameTitleAndYear_WhenIdsArePresent(string input, string expected)
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(input, VideoQuality.FullHD);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    public void ShouldPreserveContiguousMultiEpisodeToken_WhenSingleFileCoversMultipleEpisodes()
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput(
            "Show.2024.S01E01E02.1080p.mkv",
            VideoQuality.FullHD
        );

        // Assert
        result.ShouldBe("Show.2024.S01E01E02.WEB-DL.1080p.mkv");
    }

    [Test]
    [Arguments("Movie.2024", "part101", "part102")]
    [Arguments("Show.2024.S01E01", "part101", "part102")]
    [Arguments("Movie.2024", "cd1", "cd2")]
    [Arguments("Movie.2024", "Disc1", "Disc2")]
    [Arguments("Movie.2024", "disk01", "disk02")]
    [Arguments("Show.2024.S01E01E02", "pt1", "pt2")]
    [Arguments("Movie.2024", "part101.part101", "part101")]
    public void ShouldKeepMultipartIdentity_WhenTrimmingReleaseNoise(string title, string first, string second)
    {
        foreach (var suffix in new[] { first, second })
        {
            var output = DashOutputFileNameCleaner.NormalizeForDashOutput($"{title}.BluRay.Group.{suffix}.mp4", 1080);
            output.ShouldBe($"{title}.{suffix}.WEB-DL.1080p.mkv");
            DashOutputFileNameCleaner.NormalizeForDashOutput(output, VideoQuality.FullHD).ShouldBe(output);
        }
    }

    [Test]
    public void ShouldFallBackToDownloadName_WhenEveryTokenIsReleaseNoise()
    {
        // Act
        var result = DashOutputFileNameCleaner.NormalizeForDashOutput("1080p.WEB-DL.x264.mkv", VideoQuality.FullHD);

        // Assert
        result.ShouldBe("download.WEB-DL.1080p.mkv");
    }
}
