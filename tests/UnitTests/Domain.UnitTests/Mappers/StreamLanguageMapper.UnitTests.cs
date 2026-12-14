namespace Reaparr.Domain.UnitTests;

public class StreamLanguageMapperUnitTests
{
    [Test]
    public void ShouldMapEveryLanguageToItsCanonicalCodeAndBack_WhenUsingTheStreamCatalog()
    {
        // Arrange
        // Library of Congress ISO 639-2 assignments, excluding the private-use range, plus vls and yue.
        const string catalog = """
            aar abk ace ach ada ady afa afh afr ain aka akk sqi ale alg alt amh ang anp apa ara arc arg hye arn arp art arw asm ast ath aus ava ave awa aym aze
            bad bai bak bal bam ban eus bas bat bej bel bem ben ber bho bih bik bin bis bla bnt bos bra bre btk bua bug bul mya byn
            cad cai car cat cau ceb cel cha chb che chg zho chk chm chn cho chp chr chu chv chy cmc cnr cop cor cos cpe cpf cpp cre crh crp csb cus ces
            dak dan dar day del den dgr din div doi dra dsb dua dum nld dyu dzo
            efi egy eka elx eng enm epo est ewe ewo
            fan fao fat fij fil fin fiu fon fra frm fro frr frs fry ful fur
            gaa gay gba gem kat deu gez gil gla gle glg glv gmh goh gon gor got grb grc ell grn gsw guj gwi
            hai hat hau haw heb her hil him hin hit hmn hmo hrv hsb hun hup
            iba ibo isl ido iii ijo iku ile ilo ina inc ind ine inh ipk ira iro ita
            jav jbo jpn jpr jrb
            kaa kab kac kal kam kan kar kas kau kaw kaz kbd kha khi khm kho kik kin kir kmb kok kom kon kor kos kpe krc krl kro kru kua kum kur kut
            lad lah lam lao lat lav lez lim lin lit lol loz ltz lua lub lug lui lun luo lus
            mkd mad mag mah mai mak mal man mri map mar mas msa mdf mdr men mga mic min mis mkh mlg mlt mnc mni mno moh mon mos mul mun mus mwl mwr myn myv
            nah nai nap nau nav nbl nde ndo nds nep new nia nic niu nno nob nog non nor nqo nso nub nwc nya nym nyn nyo nzi
            oci oji ori orm osa oss ota oto
            paa pag pal pam pan pap pau peo fas phi phn pli pol pon por pra pro pus
            que raj rap rar roa roh rom ron run rup rus
            sad sag sah sai sal sam san sas sat scn sco sel sem sga sgn shn sid sin sio sit sla slk slv sma sme smi smj smn smo sms sna snd snk sog som son sot spa srd srn srp srr ssa ssw suk sun sus sux swa swe syc syr
            tah tai tam tat tel tem ter tet tgk tgl tha bod tig tir tiv tkl tlh tli tmh tog ton tpi tsi tsn tso tuk tum tup tur tut tvl twi tyv
            udm uga uig ukr umb und urd uzb vai ven vie vls vol vot wak wal war was cym wen wln wol xal xho yao yap yid yor ypk yue zap zbl zen zgh zha znd zul zun zxx zza
            """;
        var expected = catalog.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        // Act
        var actual = Enum.GetValues<StreamLanguageCode>().ToDictionary(language => language.ToCode());

        // Assert
        actual.Keys.Order().ShouldBe(expected.Order());
        foreach (var (code, language) in actual)
        {
            var definition = StreamLanguageMapper.FindByIdentifier(code).ShouldNotBeNull();
            definition.Language.ShouldBe(language);
            definition.Name.ShouldBe(language.ToString());
            StreamLanguageMapper.FindByName(definition.Name).ShouldBe(definition);
            StreamLanguageMapper.FindByIdentifier(definition.Tag).ShouldBe(definition);
            StreamLanguageMapper.CanonicalizeIdentifier(definition.Tag).ShouldBe(code);
        }
    }

    [Test]
    [Arguments("alb", StreamLanguageCode.Albanian, "sqi", "sq", "alb")]
    [Arguments("arm", StreamLanguageCode.Armenian, "hye", "hy", "arm")]
    [Arguments("baq", StreamLanguageCode.Basque, "eus", "eu", "baq")]
    [Arguments("bur", StreamLanguageCode.Burmese, "mya", "my", "bur")]
    [Arguments("chi", StreamLanguageCode.Chinese, "zho", "zh", "chi")]
    [Arguments("cze", StreamLanguageCode.Czech, "ces", "cs", "cze")]
    [Arguments("geo", StreamLanguageCode.Georgian, "kat", "ka", "geo")]
    [Arguments("gre", StreamLanguageCode.Greek, "ell", "el", "gre")]
    [Arguments("ice", StreamLanguageCode.Icelandic, "isl", "is", "ice")]
    [Arguments("mac", StreamLanguageCode.Macedonian, "mkd", "mk", "mac")]
    [Arguments("mao", StreamLanguageCode.Maori, "mri", "mi", "mao")]
    [Arguments("may", StreamLanguageCode.Malay, "msa", "ms", "may")]
    [Arguments("per", StreamLanguageCode.Persian, "fas", "fa", "per")]
    [Arguments("rum", StreamLanguageCode.Romanian, "ron", "ro", "rum")]
    [Arguments("slo", StreamLanguageCode.Slovak, "slk", "sk", "slo")]
    [Arguments("tib", StreamLanguageCode.Tibetan, "bod", "bo", "tib")]
    [Arguments("wel", StreamLanguageCode.Welsh, "cym", "cy", "wel")]
    [Arguments("DUT", StreamLanguageCode.Dutch, "nld", "nl", "dut")]
    [Arguments("ger", StreamLanguageCode.German, "deu", "de", "ger")]
    [Arguments("fre", StreamLanguageCode.French, "fra", "fr", "fre")]
    public void ShouldResolveAliasesToTheSameFilter_WhenUsingAnAlternateCode(
        string input,
        StreamLanguageCode language,
        string code,
        string tag,
        string alias
    )
    {
        // Arrange
        var expected = new[] { code, tag, alias };

        // Act
        var definition = StreamLanguageMapper.FindByIdentifier(input);
        var canonical = StreamLanguageMapper.CanonicalizeIdentifier(input);
        var equivalents = StreamLanguageMapper.GetEquivalentIdentifiers(input);

        // Assert
        definition.ShouldNotBeNull().Language.ShouldBe(language);
        canonical.ShouldBe(code);
        equivalents.ShouldBe(expected);
    }

    [Test]
    [Arguments("pt-br", StreamLanguageCode.Portuguese, "por")]
    [Arguments("es-419", StreamLanguageCode.Spanish, "spa")]
    public void ShouldKeepRegionalFiltersDistinct_WhenSharingABaseLanguage(
        string tag,
        StreamLanguageCode language,
        string code
    )
    {
        // Arrange
        var input = tag.ToUpperInvariant();

        // Act
        var definition = StreamLanguageMapper.FindByIdentifier(input);
        var canonical = StreamLanguageMapper.CanonicalizeIdentifier(input);
        var equivalents = StreamLanguageMapper.GetEquivalentIdentifiers(input);

        // Assert
        definition.ShouldNotBeNull().Language.ShouldBe(language);
        definition.Code.ShouldBe(code);
        definition.Name.ShouldBe(language.ToString());
        canonical.ShouldBe(tag);
        equivalents.ShouldBe([tag]);
        StreamLanguageMapper.GetEquivalentIdentifiers(code).ShouldNotContain(tag);
    }

    [Test]
    [Arguments("Klingon", StreamLanguageCode.Klingon, "tlh", "tlh")]
    [Arguments("Swahili", StreamLanguageCode.Swahili, "swa", "sw")]
    [Arguments("Ga", StreamLanguageCode.Ga, "gaa", "gaa")]
    [Arguments("Irish", StreamLanguageCode.Irish, "gle", "ga")]
    [Arguments("Dansk", StreamLanguageCode.Danish, "dan", "da")]
    [Arguments("Norwegian Bokmål", StreamLanguageCode.NorwegianBokmal, "nob", "nb")]
    [Arguments("Norwegian Bokmal", StreamLanguageCode.NorwegianBokmal, "nob", "nb")]
    [Arguments("Norwegian Nynorsk", StreamLanguageCode.NorwegianNynorsk, "nno", "nn")]
    [Arguments("West Flemish", StreamLanguageCode.WestFlemish, "vls", "vls")]
    [Arguments("Brazilian Portuguese", StreamLanguageCode.Portuguese, "por", "pt-br")]
    [Arguments("Spanish (Latino)", StreamLanguageCode.Spanish, "spa", "es-419")]
    [Arguments("Undetermined", StreamLanguageCode.Undetermined, "und", "und")]
    public void ShouldUseTheEnumIdentity_WhenLookingUpAPlexName(
        string name,
        StreamLanguageCode identity,
        string code,
        string tag
    )
    {
        // Arrange
        var input = $" {name.ToUpperInvariant()} ";

        // Act
        var definition = StreamLanguageMapper.FindByName(input);

        // Assert
        definition.ShouldNotBeNull().Language.ShouldBe(identity);
        definition.Name.ShouldBe(identity.ToString());
        definition.Code.ShouldBe(code);
        definition.Tag.ShouldBe(tag);
    }

    [Test]
    public void ShouldPreserveAnUnrecognizedIdentifier_WhenItIsNotUndetermined()
    {
        // Arrange
        const string input = "QAA";

        // Act
        var definition = StreamLanguageMapper.FindByIdentifier(input);
        var canonical = StreamLanguageMapper.CanonicalizeIdentifier(input);
        var equivalents = StreamLanguageMapper.GetEquivalentIdentifiers(input);

        // Assert
        definition.ShouldBeNull();
        canonical.ShouldBe("qaa");
        equivalents.ShouldBe(["qaa"]);
    }
}
