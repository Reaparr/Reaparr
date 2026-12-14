namespace Reaparr.Domain;

/// <summary>
/// ISO 639-2 assignments plus Cantonese and West Flemish. The local-use range qaa–qtz is not a language.
/// Codes follow https://www.loc.gov/standards/iso639-2/ISO-639-2_utf-8.txt, preferring terminology codes.
/// </summary>
public enum StreamLanguageCode
{
    [Iso639("und", ExcludeFromTorznab = true)]
    Undetermined = 0,

    [Iso639("aar", "aa")]
    Afar,

    [Iso639("abk", "ab")]
    Abkhazian,

    [Iso639("ace")]
    Achinese,

    [Iso639("ach")]
    Acoli,

    [Iso639("ada")]
    Adangme,

    [Iso639("ady")]
    Adyghe,

    [Iso639("afa")]
    AfroAsiaticLanguages,

    [Iso639("afh")]
    Afrihili,

    [Iso639("afr", "af")]
    Afrikaans,

    [Iso639("ain")]
    Ainu,

    [Iso639("aka", "ak")]
    Akan,

    [Iso639("akk")]
    Akkadian,

    [Iso639("sqi", "sq", "alb")]
    Albanian,

    [Iso639("ale")]
    Aleut,

    [Iso639("alg")]
    AlgonquianLanguages,

    [Iso639("alt")]
    SouthernAltai,

    [Iso639("amh", "am")]
    Amharic,

    [Iso639("ang")]
    OldEnglish,

    [Iso639("anp")]
    Angika,

    [Iso639("apa")]
    ApacheLanguages,

    [Iso639("ara", "ar")]
    Arabic,

    [Iso639("arc")]
    OfficialAramaic,

    [Iso639("arg", "an")]
    Aragonese,

    [Iso639("hye", "hy", "arm")]
    Armenian,

    [Iso639("arn")]
    Mapudungun,

    [Iso639("arp")]
    Arapaho,

    [Iso639("art")]
    ArtificialLanguages,

    [Iso639("arw")]
    Arawak,

    [Iso639("asm", "as")]
    Assamese,

    [Iso639("ast")]
    Asturian,

    [Iso639("ath")]
    AthapascanLanguages,

    [Iso639("aus")]
    AustralianLanguages,

    [Iso639("ava", "av")]
    Avaric,

    [Iso639("ave", "ae")]
    Avestan,

    [Iso639("awa")]
    Awadhi,

    [Iso639("aym", "ay")]
    Aymara,

    [Iso639("aze", "az")]
    Azerbaijani,

    [Iso639("bad")]
    BandaLanguages,

    [Iso639("bai")]
    BamilekeLanguages,

    [Iso639("bak", "ba")]
    Bashkir,

    [Iso639("bal")]
    Baluchi,

    [Iso639("bam", "bm")]
    Bambara,

    [Iso639("ban")]
    Balinese,

    [Iso639("eus", "eu", "baq")]
    Basque,

    [Iso639("bas")]
    Basa,

    [Iso639("bat")]
    BalticLanguages,

    [Iso639("bej")]
    Beja,

    [Iso639("bel", "be")]
    Belarusian,

    [Iso639("bem")]
    Bemba,

    [Iso639("ben", "bn")]
    Bengali,

    [Iso639("ber")]
    BerberLanguages,

    [Iso639("bho")]
    Bhojpuri,

    [Iso639("bih")]
    BihariLanguages,

    [Iso639("bik")]
    Bikol,

    [Iso639("bin")]
    Bini,

    [Iso639("bis", "bi")]
    Bislama,

    [Iso639("bla")]
    Siksika,

    [Iso639("bnt")]
    BantuLanguages,

    [Iso639("bos", "bs")]
    Bosnian,

    [Iso639("bra")]
    Braj,

    [Iso639("bre", "br")]
    Breton,

    [Iso639("btk")]
    BatakLanguages,

    [Iso639("bua")]
    Buriat,

    [Iso639("bug")]
    Buginese,

    [Iso639("bul", "bg")]
    Bulgarian,

    [Iso639("mya", "my", "bur")]
    Burmese,

    [Iso639("byn")]
    Blin,

    [Iso639("cad")]
    Caddo,

    [Iso639("cai")]
    CentralAmericanIndianLanguages,

    [Iso639("car")]
    GalibiCarib,

    [Iso639("cat", "ca")]
    Catalan,

    [Iso639("cau")]
    CaucasianLanguages,

    [Iso639("ceb")]
    Cebuano,

    [Iso639("cel")]
    CelticLanguages,

    [Iso639("cha", "ch")]
    Chamorro,

    [Iso639("chb")]
    Chibcha,

    [Iso639("che", "ce")]
    Chechen,

    [Iso639("chg")]
    Chagatai,

    [Iso639("zho", "zh", "chi", TorznabAliases = new[] { "cn", "zhtw" })]
    Chinese,

    [Iso639("chk")]
    Chuukese,

    [Iso639("chm")]
    Mari,

    [Iso639("chn")]
    ChinookJargon,

    [Iso639("cho")]
    Choctaw,

    [Iso639("chp")]
    Chipewyan,

    [Iso639("chr")]
    Cherokee,

    [Iso639("chu", "cu")]
    ChurchSlavic,

    [Iso639("chv", "cv")]
    Chuvash,

    [Iso639("chy")]
    Cheyenne,

    [Iso639("cmc")]
    ChamicLanguages,

    [Iso639("cnr")]
    Montenegrin,

    [Iso639("cop")]
    Coptic,

    [Iso639("cor", "kw")]
    Cornish,

    [Iso639("cos", "co")]
    Corsican,

    [Iso639("cpe")]
    EnglishBasedCreolesAndPidgins,

    [Iso639("cpf")]
    FrenchBasedCreolesAndPidgins,

    [Iso639("cpp")]
    PortugueseBasedCreolesAndPidgins,

    [Iso639("cre", "cr")]
    Cree,

    [Iso639("crh")]
    CrimeanTatar,

    [Iso639("crp")]
    CreolesAndPidgins,

    [Iso639("csb")]
    Kashubian,

    [Iso639("cus")]
    CushiticLanguages,

    [Iso639("ces", "cs", "cze")]
    Czech,

    [Iso639("dak")]
    Dakota,

    [Iso639("dan", "da", Aliases = new[] { "Dansk" })]
    Danish,

    [Iso639("dar")]
    Dargwa,

    [Iso639("day")]
    LandDayakLanguages,

    [Iso639("del")]
    Delaware,

    [Iso639("den")]
    SlaveAthapascan,

    [Iso639("dgr")]
    Tlicho,

    [Iso639("din")]
    Dinka,

    [Iso639("div", "dv")]
    Divehi,

    [Iso639("doi")]
    Dogri,

    [Iso639("dra")]
    DravidianLanguages,

    [Iso639("dsb")]
    LowerSorbian,

    [Iso639("dua")]
    Duala,

    [Iso639("dum")]
    MiddleDutch,

    [Iso639("nld", "nl", "dut")]
    Dutch,

    [Iso639("dyu")]
    Dyula,

    [Iso639("dzo", "dz")]
    Dzongkha,

    [Iso639("efi")]
    Efik,

    [Iso639("egy")]
    AncientEgyptian,

    [Iso639("eka")]
    Ekajuk,

    [Iso639("elx")]
    Elamite,

    [Iso639("eng", "en")]
    English,

    [Iso639("enm")]
    MiddleEnglish,

    [Iso639("epo", "eo")]
    Esperanto,

    [Iso639("est", "et")]
    Estonian,

    [Iso639("ewe", "ee")]
    Ewe,

    [Iso639("ewo")]
    Ewondo,

    [Iso639("fan")]
    Fang,

    [Iso639("fao", "fo")]
    Faroese,

    [Iso639("fat")]
    Fanti,

    [Iso639("fij", "fj")]
    Fijian,

    [Iso639("fil", ExcludeFromTorznab = true)]
    Filipino,

    [Iso639("fin", "fi")]
    Finnish,

    [Iso639("fiu")]
    FinnoUgrianLanguages,

    [Iso639("fon")]
    Fon,

    [Iso639("fra", "fr", "fre")]
    French,

    [Iso639("frm")]
    MiddleFrench,

    [Iso639("fro")]
    OldFrench,

    [Iso639("frr")]
    NorthernFrisian,

    [Iso639("frs")]
    EasternFrisian,

    [Iso639("fry", "fy")]
    WesternFrisian,

    [Iso639("ful", "ff")]
    Fulah,

    [Iso639("fur")]
    Friulian,

    [Iso639("gaa")]
    Ga,

    [Iso639("gay")]
    Gayo,

    [Iso639("gba")]
    Gbaya,

    [Iso639("gem")]
    GermanicLanguages,

    [Iso639("kat", "ka", "geo")]
    Georgian,

    [Iso639("deu", "de", "ger")]
    German,

    [Iso639("gez")]
    Geez,

    [Iso639("gil")]
    Gilbertese,

    [Iso639("gla", "gd")]
    ScottishGaelic,

    [Iso639("gle", "ga")]
    Irish,

    [Iso639("glg", "gl")]
    Galician,

    [Iso639("glv", "gv")]
    Manx,

    [Iso639("gmh")]
    MiddleHighGerman,

    [Iso639("goh")]
    OldHighGerman,

    [Iso639("gon")]
    Gondi,

    [Iso639("gor")]
    Gorontalo,

    [Iso639("got")]
    Gothic,

    [Iso639("grb")]
    Grebo,

    [Iso639("grc")]
    AncientGreek,

    [Iso639("ell", "el", "gre")]
    Greek,

    [Iso639("grn", "gn")]
    Guarani,

    [Iso639("gsw")]
    SwissGerman,

    [Iso639("guj", "gu", ExcludeFromTorznab = true)]
    Gujarati,

    [Iso639("gwi")]
    Gwichin,

    [Iso639("hai")]
    Haida,

    [Iso639("hat", "ht")]
    Haitian,

    [Iso639("hau", "ha")]
    Hausa,

    [Iso639("haw")]
    Hawaiian,

    [Iso639("heb", "he")]
    Hebrew,

    [Iso639("her", "hz")]
    Herero,

    [Iso639("hil")]
    Hiligaynon,

    [Iso639("him")]
    HimachaliLanguages,

    [Iso639("hin", "hi")]
    Hindi,

    [Iso639("hit")]
    Hittite,

    [Iso639("hmn")]
    Hmong,

    [Iso639("hmo", "ho")]
    HiriMotu,

    [Iso639("hrv", "hr")]
    Croatian,

    [Iso639("hsb")]
    UpperSorbian,

    [Iso639("hun", "hu")]
    Hungarian,

    [Iso639("hup")]
    Hupa,

    [Iso639("iba")]
    Iban,

    [Iso639("ibo", "ig")]
    Igbo,

    [Iso639("isl", "is", "ice")]
    Icelandic,

    [Iso639("ido", "io")]
    Ido,

    [Iso639("iii", "ii")]
    SichuanYi,

    [Iso639("ijo")]
    IjoLanguages,

    [Iso639("iku", "iu")]
    Inuktitut,

    [Iso639("ile", "ie")]
    Interlingue,

    [Iso639("ilo")]
    Iloko,

    [Iso639("ina", "ia")]
    Interlingua,

    [Iso639("inc")]
    IndicLanguages,

    [Iso639("ind", "id")]
    Indonesian,

    [Iso639("ine")]
    IndoEuropeanLanguages,

    [Iso639("inh")]
    Ingush,

    [Iso639("ipk", "ik")]
    Inupiaq,

    [Iso639("ira")]
    IranianLanguages,

    [Iso639("iro")]
    IroquoianLanguages,

    [Iso639("ita", "it")]
    Italian,

    [Iso639("jav", "jv")]
    Javanese,

    [Iso639("jbo")]
    Lojban,

    [Iso639("jpn", "ja")]
    Japanese,

    [Iso639("jpr")]
    JudeoPersian,

    [Iso639("jrb")]
    JudeoArabic,

    [Iso639("kaa")]
    KaraKalpak,

    [Iso639("kab")]
    Kabyle,

    [Iso639("kac")]
    Kachin,

    [Iso639("kal", "kl")]
    Kalaallisut,

    [Iso639("kam")]
    Kamba,

    [Iso639("kan", "kn")]
    Kannada,

    [Iso639("kar")]
    KarenLanguages,

    [Iso639("kas", "ks")]
    Kashmiri,

    [Iso639("kau", "kr")]
    Kanuri,

    [Iso639("kaw")]
    Kawi,

    [Iso639("kaz", "kk")]
    Kazakh,

    [Iso639("kbd")]
    Kabardian,

    [Iso639("kha")]
    Khasi,

    [Iso639("khi")]
    KhoisanLanguages,

    [Iso639("khm", "km")]
    CentralKhmer,

    [Iso639("kho")]
    Khotanese,

    [Iso639("kik", "ki")]
    Kikuyu,

    [Iso639("kin", "rw")]
    Kinyarwanda,

    [Iso639("kir", "ky")]
    Kyrgyz,

    [Iso639("kmb")]
    Kimbundu,

    [Iso639("kok")]
    Konkani,

    [Iso639("kom", "kv")]
    Komi,

    [Iso639("kon", "kg")]
    Kongo,

    [Iso639("kor", "ko")]
    Korean,

    [Iso639("kos")]
    Kosraean,

    [Iso639("kpe")]
    Kpelle,

    [Iso639("krc")]
    KarachayBalkar,

    [Iso639("krl")]
    Karelian,

    [Iso639("kro")]
    KruLanguages,

    [Iso639("kru")]
    Kurukh,

    [Iso639("kua", "kj")]
    Kuanyama,

    [Iso639("kum")]
    Kumyk,

    [Iso639("kur", "ku")]
    Kurdish,

    [Iso639("kut")]
    Kutenai,

    [Iso639("lad")]
    Ladino,

    [Iso639("lah")]
    Lahnda,

    [Iso639("lam")]
    Lamba,

    [Iso639("lao", "lo")]
    Lao,

    [Iso639("lat", "la")]
    Latin,

    [Iso639("lav", "lv")]
    Latvian,

    [Iso639("lez")]
    Lezghian,

    [Iso639("lim", "li")]
    Limburgish,

    [Iso639("lin", "ln")]
    Lingala,

    [Iso639("lit", "lt")]
    Lithuanian,

    [Iso639("lol")]
    Mongo,

    [Iso639("loz")]
    Lozi,

    [Iso639("ltz", "lb")]
    Luxembourgish,

    [Iso639("lua")]
    LubaLulua,

    [Iso639("lub", "lu")]
    LubaKatanga,

    [Iso639("lug", "lg")]
    Ganda,

    [Iso639("lui")]
    Luiseno,

    [Iso639("lun")]
    Lunda,

    [Iso639("luo")]
    Luo,

    [Iso639("lus")]
    Lushai,

    [Iso639("mkd", "mk", "mac")]
    Macedonian,

    [Iso639("mad")]
    Madurese,

    [Iso639("mag")]
    Magahi,

    [Iso639("mah", "mh")]
    Marshallese,

    [Iso639("mai")]
    Maithili,

    [Iso639("mak")]
    Makasar,

    [Iso639("mal", "ml")]
    Malayalam,

    [Iso639("man")]
    Mandingo,

    [Iso639("mri", "mi", "mao")]
    Maori,

    [Iso639("map")]
    AustronesianLanguages,

    [Iso639("mar", "mr")]
    Marathi,

    [Iso639("mas")]
    Masai,

    [Iso639("msa", "ms", "may")]
    Malay,

    [Iso639("mdf")]
    Moksha,

    [Iso639("mdr")]
    Mandar,

    [Iso639("men")]
    Mende,

    [Iso639("mga")]
    MiddleIrish,

    [Iso639("mic")]
    Mikmaq,

    [Iso639("min")]
    Minangkabau,

    [Iso639("mis", ExcludeFromTorznab = true)]
    UncodedLanguages,

    [Iso639("mkh")]
    MonKhmerLanguages,

    [Iso639("mlg", "mg")]
    Malagasy,

    [Iso639("mlt", "mt")]
    Maltese,

    [Iso639("mnc")]
    Manchu,

    [Iso639("mni")]
    Manipuri,

    [Iso639("mno")]
    ManoboLanguages,

    [Iso639("moh")]
    Mohawk,

    [Iso639("mon", "mn")]
    Mongolian,

    [Iso639("mos")]
    Mossi,

    [Iso639("mul", ExcludeFromTorznab = true)]
    MultipleLanguages,

    [Iso639("mun")]
    MundaLanguages,

    [Iso639("mus")]
    Creek,

    [Iso639("mwl")]
    Mirandese,

    [Iso639("mwr")]
    Marwari,

    [Iso639("myn")]
    MayanLanguages,

    [Iso639("myv")]
    Erzya,

    [Iso639("nah")]
    NahuatlLanguages,

    [Iso639("nai")]
    NorthAmericanIndianLanguages,

    [Iso639("nap")]
    Neapolitan,

    [Iso639("nau", "na")]
    Nauru,

    [Iso639("nav", "nv")]
    Navajo,

    [Iso639("nbl", "nr")]
    SouthNdebele,

    [Iso639("nde", "nd")]
    NorthNdebele,

    [Iso639("ndo", "ng")]
    Ndonga,

    [Iso639("nds")]
    LowGerman,

    [Iso639("nep", "ne")]
    Nepali,

    [Iso639("new")]
    NepalBhasa,

    [Iso639("nia")]
    Nias,

    [Iso639("nic")]
    NigerKordofanianLanguages,

    [Iso639("niu")]
    Niuean,

    [Iso639("nno", "nn", Aliases = new[] { "Norwegian Nynorsk" }, TorznabName = nameof(Norwegian))]
    NorwegianNynorsk,

    [Iso639("nob", "nb", Aliases = new[] { "Norwegian Bokmål", "Norwegian Bokmal" }, TorznabName = nameof(Norwegian))]
    NorwegianBokmal,

    [Iso639("nog")]
    Nogai,

    [Iso639("non")]
    OldNorse,

    [Iso639("nor", "no")]
    Norwegian,

    [Iso639("nqo")]
    Nko,

    [Iso639("nso")]
    NorthernSotho,

    [Iso639("nub")]
    NubianLanguages,

    [Iso639("nwc")]
    ClassicalNewari,

    [Iso639("nya", "ny")]
    Chichewa,

    [Iso639("nym")]
    Nyamwezi,

    [Iso639("nyn")]
    Nyankole,

    [Iso639("nyo")]
    Nyoro,

    [Iso639("nzi")]
    Nzima,

    [Iso639("oci", "oc")]
    Occitan,

    [Iso639("oji", "oj")]
    Ojibwa,

    [Iso639("ori", "or")]
    Oriya,

    [Iso639("orm", "om")]
    Oromo,

    [Iso639("osa")]
    Osage,

    [Iso639("oss", "os")]
    Ossetian,

    [Iso639("ota")]
    OttomanTurkish,

    [Iso639("oto")]
    OtomianLanguages,

    [Iso639("paa")]
    PapuanLanguages,

    [Iso639("pag")]
    Pangasinan,

    [Iso639("pal")]
    Pahlavi,

    [Iso639("pam")]
    Pampanga,

    [Iso639("pan", "pa", ExcludeFromTorznab = true)]
    Punjabi,

    [Iso639("pap")]
    Papiamento,

    [Iso639("pau")]
    Palauan,

    [Iso639("peo")]
    OldPersian,

    [Iso639("fas", "fa", "per")]
    Persian,

    [Iso639("phi")]
    PhilippineLanguages,

    [Iso639("phn")]
    Phoenician,

    [Iso639("pli", "pi")]
    Pali,

    [Iso639("pol", "pl")]
    Polish,

    [Iso639("pon")]
    Pohnpeian,

    [Iso639("por", "pt")]
    [StreamLanguageRegion("pt-br", "Portuguese (Brazil)", "Brazilian Portuguese")]
    Portuguese,

    [Iso639("pra")]
    PrakritLanguages,

    [Iso639("pro")]
    OldProvencal,

    [Iso639("pus", "ps")]
    Pashto,

    [Iso639("que", "qu")]
    Quechua,

    [Iso639("raj")]
    Rajasthani,

    [Iso639("rap")]
    Rapanui,

    [Iso639("rar")]
    Rarotongan,

    [Iso639("roa")]
    RomanceLanguages,

    [Iso639("roh", "rm")]
    Romansh,

    [Iso639("rom")]
    Romany,

    [Iso639("ron", "ro", "rum")]
    Romanian,

    [Iso639("run", "rn")]
    Rundi,

    [Iso639("rup")]
    Aromanian,

    [Iso639("rus", "ru")]
    Russian,

    [Iso639("sad")]
    Sandawe,

    [Iso639("sag", "sg")]
    Sango,

    [Iso639("sah")]
    Yakut,

    [Iso639("sai")]
    SouthAmericanIndianLanguages,

    [Iso639("sal")]
    SalishanLanguages,

    [Iso639("sam")]
    SamaritanAramaic,

    [Iso639("san", "sa")]
    Sanskrit,

    [Iso639("sas")]
    Sasak,

    [Iso639("sat")]
    Santali,

    [Iso639("scn")]
    Sicilian,

    [Iso639("sco")]
    Scots,

    [Iso639("sel")]
    Selkup,

    [Iso639("sem")]
    SemiticLanguages,

    [Iso639("sga")]
    OldIrish,

    [Iso639("sgn")]
    SignLanguages,

    [Iso639("shn")]
    Shan,

    [Iso639("sid")]
    Sidamo,

    [Iso639("sin", "si")]
    Sinhala,

    [Iso639("sio")]
    SiouanLanguages,

    [Iso639("sit")]
    SinoTibetanLanguages,

    [Iso639("sla")]
    SlavicLanguages,

    [Iso639("slk", "sk", "slo")]
    Slovak,

    [Iso639("slv", "sl")]
    Slovenian,

    [Iso639("sma")]
    SouthernSami,

    [Iso639("sme", "se")]
    NorthernSami,

    [Iso639("smi")]
    SamiLanguages,

    [Iso639("smj")]
    LuleSami,

    [Iso639("smn")]
    InariSami,

    [Iso639("smo", "sm")]
    Samoan,

    [Iso639("sms")]
    SkoltSami,

    [Iso639("sna", "sn")]
    Shona,

    [Iso639("snd", "sd")]
    Sindhi,

    [Iso639("snk")]
    Soninke,

    [Iso639("sog")]
    Sogdian,

    [Iso639("som", "so")]
    Somali,

    [Iso639("son")]
    SonghaiLanguages,

    [Iso639("sot", "st")]
    SouthernSotho,

    [Iso639("spa", "es")]
    [StreamLanguageRegion(
        "es-419",
        "Spanish (Latino)",
        "Spanish (Latin America)",
        "ar",
        "bo",
        "cl",
        "co",
        "cr",
        "cu",
        "do",
        "ec",
        "gt",
        "hn",
        "mx",
        "ni",
        "pa",
        "pe",
        "pr",
        "py",
        "sv",
        "uy",
        "ve"
    )]
    Spanish,

    [Iso639("srd", "sc")]
    Sardinian,

    [Iso639("srn")]
    SrananTongo,

    [Iso639("srp", "sr")]
    Serbian,

    [Iso639("srr")]
    Serer,

    [Iso639("ssa")]
    NiloSaharanLanguages,

    [Iso639("ssw", "ss")]
    Swati,

    [Iso639("suk")]
    Sukuma,

    [Iso639("sun", "su")]
    Sundanese,

    [Iso639("sus")]
    Susu,

    [Iso639("sux")]
    Sumerian,

    [Iso639("swa", "sw")]
    Swahili,

    [Iso639("swe", "sv")]
    Swedish,

    [Iso639("syc")]
    ClassicalSyriac,

    [Iso639("syr")]
    Syriac,

    [Iso639("tah", "ty")]
    Tahitian,

    [Iso639("tai")]
    TaiLanguages,

    [Iso639("tam", "ta")]
    Tamil,

    [Iso639("tat", "tt")]
    Tatar,

    [Iso639("tel", "te")]
    Telugu,

    [Iso639("tem")]
    Timne,

    [Iso639("ter")]
    Tereno,

    [Iso639("tet")]
    Tetum,

    [Iso639("tgk", "tg")]
    Tajik,

    [Iso639("tgl", "tl")]
    Tagalog,

    [Iso639("tha", "th")]
    Thai,

    [Iso639("bod", "bo", "tib")]
    Tibetan,

    [Iso639("tig")]
    Tigre,

    [Iso639("tir", "ti")]
    Tigrinya,

    [Iso639("tiv")]
    Tiv,

    [Iso639("tkl")]
    Tokelau,

    [Iso639("tlh")]
    Klingon,

    [Iso639("tli")]
    Tlingit,

    [Iso639("tmh")]
    Tamashek,

    [Iso639("tog")]
    TongaNyasa,

    [Iso639("ton", "to")]
    Tongan,

    [Iso639("tpi")]
    TokPisin,

    [Iso639("tsi")]
    Tsimshian,

    [Iso639("tsn", "tn")]
    Tswana,

    [Iso639("tso", "ts")]
    Tsonga,

    [Iso639("tuk", "tk")]
    Turkmen,

    [Iso639("tum")]
    Tumbuka,

    [Iso639("tup")]
    TupiLanguages,

    [Iso639("tur", "tr")]
    Turkish,

    [Iso639("tut")]
    AltaicLanguages,

    [Iso639("tvl")]
    Tuvalu,

    [Iso639("twi", "tw")]
    Twi,

    [Iso639("tyv")]
    Tuvinian,

    [Iso639("udm")]
    Udmurt,

    [Iso639("uga")]
    Ugaritic,

    [Iso639("uig", "ug")]
    Uyghur,

    [Iso639("ukr", "uk")]
    Ukrainian,

    [Iso639("umb")]
    Umbundu,

    [Iso639("urd", "ur")]
    Urdu,

    [Iso639("uzb", "uz")]
    Uzbek,

    [Iso639("vai")]
    Vai,

    [Iso639("ven", "ve")]
    Venda,

    [Iso639("vie", "vi")]
    Vietnamese,

    [Iso639("vls", Aliases = new[] { "West Flemish" }, TorznabName = "Flemish", TorznabAliases = new[] { "flemish" })]
    WestFlemish,

    [Iso639("vol", "vo")]
    Volapuk,

    [Iso639("vot")]
    Votic,

    [Iso639("wak")]
    WakashanLanguages,

    [Iso639("wal")]
    Wolaitta,

    [Iso639("war")]
    Waray,

    [Iso639("was")]
    Washo,

    [Iso639("cym", "cy", "wel")]
    Welsh,

    [Iso639("wen")]
    SorbianLanguages,

    [Iso639("wln", "wa")]
    Walloon,

    [Iso639("wol", "wo")]
    Wolof,

    [Iso639("xal")]
    Kalmyk,

    [Iso639("xho", "xh")]
    Xhosa,

    [Iso639("yao")]
    Yao,

    [Iso639("yap")]
    Yapese,

    [Iso639("yid", "yi")]
    Yiddish,

    [Iso639("yor", "yo")]
    Yoruba,

    [Iso639("ypk")]
    YupikLanguages,

    [Iso639("yue", TorznabName = nameof(Chinese))]
    Cantonese,

    [Iso639("zap")]
    Zapotec,

    [Iso639("zbl")]
    Blissymbols,

    [Iso639("zen")]
    Zenaga,

    [Iso639("zgh")]
    StandardMoroccanTamazight,

    [Iso639("zha", "za")]
    Zhuang,

    [Iso639("znd")]
    ZandeLanguages,

    [Iso639("zul", "zu", ExcludeFromTorznab = true)]
    Zulu,

    [Iso639("zun")]
    Zuni,

    [Iso639("zxx", ExcludeFromTorznab = true)]
    NoLinguisticContent,

    [Iso639("zza")]
    Zaza,
}
