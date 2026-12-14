namespace Reaparr.PublicAPI.UnitTests;

public class TorznabLanguageMappersUnitTests
{
    [Test]
    [Arguments("afr", "af", "Afrikaans")]
    [Arguments("sqi", "sq", "Albanian")]
    [Arguments("ara", "ar", "Arabic")]
    [Arguments("aze", "az", "Azerbaijani")]
    [Arguments("ben", "bn", "Bengali")]
    [Arguments("bos", "bs", "Bosnian")]
    [Arguments("bul", "bg", "Bulgarian")]
    [Arguments("cat", "ca", "Catalan")]
    [Arguments("zho", "zh", "Chinese")]
    [Arguments("hrv", "hr", "Croatian")]
    [Arguments("ces", "cs", "Czech")]
    [Arguments("dan", "da", "Danish")]
    [Arguments("nld", "nl", "Dutch")]
    [Arguments("eng", "en", "English")]
    [Arguments("est", "et", "Estonian")]
    [Arguments("fin", "fi", "Finnish")]
    [Arguments("fra", "fr", "French")]
    [Arguments("kat", "ka", "Georgian")]
    [Arguments("deu", "de", "German")]
    [Arguments("ell", "el", "Greek")]
    [Arguments("heb", "he", "Hebrew")]
    [Arguments("hin", "hi", "Hindi")]
    [Arguments("hun", "hu", "Hungarian")]
    [Arguments("isl", "is", "Icelandic")]
    [Arguments("ind", "id", "Indonesian")]
    [Arguments("gle", "ga", "Irish")]
    [Arguments("ita", "it", "Italian")]
    [Arguments("jpn", "ja", "Japanese")]
    [Arguments("kan", "kn", "Kannada")]
    [Arguments("kor", "ko", "Korean")]
    [Arguments("lav", "lv", "Latvian")]
    [Arguments("lit", "lt", "Lithuanian")]
    [Arguments("mkd", "mk", "Macedonian")]
    [Arguments("msa", "ms", "Malay")]
    [Arguments("mal", "ml", "Malayalam")]
    [Arguments("mar", "mr", "Marathi")]
    [Arguments("mon", "mn", "Mongolian")]
    [Arguments("nor", "no", "Norwegian")]
    [Arguments("nob", "nb", "Norwegian")]
    [Arguments("nno", "nn", "Norwegian")]
    [Arguments("fas", "fa", "Persian")]
    [Arguments("pol", "pl", "Polish")]
    [Arguments("por", "pt", "Portuguese")]
    [Arguments("ron", "ro", "Romanian")]
    [Arguments("roh", "rm", "Romansh")]
    [Arguments("rus", "ru", "Russian")]
    [Arguments("srp", "sr", "Serbian")]
    [Arguments("slk", "sk", "Slovak")]
    [Arguments("slv", "sl", "Slovenian")]
    [Arguments("spa", "es", "Spanish")]
    [Arguments("swe", "sv", "Swedish")]
    [Arguments("tgl", "tl", "Tagalog")]
    [Arguments("tam", "ta", "Tamil")]
    [Arguments("tel", "te", "Telugu")]
    [Arguments("tha", "th", "Thai")]
    [Arguments("tur", "tr", "Turkish")]
    [Arguments("ukr", "uk", "Ukrainian")]
    [Arguments("urd", "ur", "Urdu")]
    [Arguments("uzb", "uz", "Uzbek")]
    [Arguments("vie", "vi", "Vietnamese")]
    public void ShouldEmitTheSameArrName_WhenOnlyOnePlexIdentifierIsPresent(string code, string tag, string expected)
    {
        // Arrange
        var codeOnly = new StreamLanguage { LanguageCode = code, LanguageTag = "" };
        var tagOnly = new StreamLanguage { LanguageCode = "", LanguageTag = tag };
        var nameOnly = new StreamLanguage { LanguageCode = "", LanguageTag = expected.ToLowerInvariant() };

        // Act
        var fromCode = codeOnly.ToTorznabLanguage();
        var fromTag = tagOnly.ToTorznabLanguage();
        var fromName = nameOnly.ToTorznabLanguage();

        // Assert
        fromCode.ShouldBe(expected);
        fromTag.ShouldBe(expected);
        fromName.ShouldBe(expected);
    }

    [Test]
    [Arguments("", "spa-419", "Spanish (Latino)")]
    [Arguments("", "spa-uy", "Spanish (Latino)")]
    [Arguments("", "es-ve", "Spanish (Latino)")]
    [Arguments("pt-br", "", "Portuguese (Brazil)")]
    [Arguments("und", "pt-x-br", "Portuguese")]
    [Arguments("und", "nl", "Dutch")]
    [Arguments("und", "es-419", "Spanish (Latino)")]
    [Arguments("und", "por-br", "Portuguese (Brazil)")]
    [Arguments("spa", "pt-br", "Spanish")]
    [Arguments("por", "es-mx", "Portuguese")]
    [Arguments("por", "pt-br", "Portuguese (Brazil)")]
    [Arguments("por", "pt-br-x-full", "Portuguese (Brazil)")]
    [Arguments("", "pt-br-x-sdh", "Portuguese (Brazil)")]
    [Arguments("por", "pt-latn-br", "Portuguese (Brazil)")]
    [Arguments("", "pt-latn-br-x-full", "Portuguese (Brazil)")]
    [Arguments("", "pt-x-br", "Portuguese")]
    [Arguments("", "zh-hant-hk", "Chinese")]
    [Arguments("", "zh-hans", "Chinese")]
    [Arguments("", "es-latn-mx", "Spanish (Latino)")]
    [Arguments("spa", "es-latn-419", "Spanish (Latino)")]
    [Arguments("por", "pt-br-!!!", "Portuguese")]
    [Arguments("fra", "en-!!!", "French")]
    [Arguments("por", "pt-pt", "Portuguese")]
    [Arguments("spa", "es-419", "Spanish (Latino)")]
    [Arguments("spa", "es-mx-x-main", "Spanish (Latino)")]
    [Arguments("spa", "es-ar", "Spanish (Latino)")]
    [Arguments("", "es-co", "Spanish (Latino)")]
    [Arguments("spa", "es-es", "Spanish")]
    [Arguments("spa", "es-us", "Spanish")]
    [Arguments("fra", "fr-ca", "French")]
    [Arguments("eng", "pt-br", "English")]
    [Arguments("nld", "nl-be", "Dutch")]
    [Arguments("vls", "vls", "Flemish")]
    [Arguments("", "flemish", "Flemish")]
    [Arguments("", "portuguese (brazil)", "Portuguese (Brazil)")]
    [Arguments("", "spanish (latino)", "Spanish (Latino)")]
    [Arguments("", "norwegian bokmal", "Norwegian")]
    [Arguments("", "dansk", "Danish")]
    [Arguments("", "cn", "Chinese")]
    [Arguments("", "zhtw", "Chinese")]
    [Arguments("yue", "yue-hant-hk", "Chinese")]
    [Arguments("chi", "", "Chinese")]
    [Arguments("alb", "", "Albanian")]
    [Arguments("cze", "", "Czech")]
    [Arguments("dut", "", "Dutch")]
    [Arguments("fre", "", "French")]
    [Arguments("geo", "", "Georgian")]
    [Arguments("ger", "", "German")]
    [Arguments("gre", "", "Greek")]
    [Arguments("ice", "", "Icelandic")]
    [Arguments("mac", "", "Macedonian")]
    [Arguments("may", "", "Malay")]
    [Arguments("per", "", "Persian")]
    [Arguments("rum", "", "Romanian")]
    [Arguments("slo", "", "Slovak")]
    public void ShouldResolveArrNames_WhenPlexUsesRegionsOrAliases(string code, string tag, string expected)
    {
        // Arrange
        var language = new StreamLanguage { LanguageCode = code, LanguageTag = tag };

        // Act
        var name = language.ToTorznabLanguage();

        // Assert
        name.ShouldBe(expected);
    }

    [Test]
    [Arguments("", "")]
    [Arguments("und", "unknown")]
    [Arguments("mul", "mul")]
    [Arguments("mis", "mis")]
    [Arguments("zxx", "zxx")]
    [Arguments("fil", "fil-ph")]
    [Arguments("pan", "pa")]
    [Arguments("guj", "gu")]
    [Arguments("zul", "zu")]
    [Arguments("", "en-")]
    [Arguments("", "es--mx")]
    [Arguments("", "en-!!!")]
    [Arguments("", "en-invalid-value")]
    [Arguments("", "en-u1")]
    [Arguments("", "es-4a9")]
    [Arguments("", "pt-latn-br-")]
    [Arguments("", "pt-br-x")]
    [Arguments("", "pt-br-x-!!!")]
    [Arguments("", "es-mx-es")]
    [Arguments("", "en-us-x-commentary")]
    [Arguments("", "en-1234-us")]
    [Arguments("english[eng]", "english[eng]")]
    [Arguments("", "english-commentary.mkv")]
    [Arguments("", "unknown-language")]
    public void ShouldOmitLanguage_WhenNeitherIdentifierIsRecognized(string code, string tag)
    {
        // Arrange
        var language = new StreamLanguage { LanguageCode = code, LanguageTag = tag };

        // Act
        var name = language.ToTorznabLanguage();

        // Assert
        name.ShouldBeNull();
    }
}
