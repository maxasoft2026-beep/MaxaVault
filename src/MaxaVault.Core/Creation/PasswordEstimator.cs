namespace MaxaVault.Core.Creation;

/// <summary>
/// Резултат от оценката: колко опита средно са нужни, оценка 0–4 и ключове за предупреждение/съвети
/// (текстовете са в програмата, на 8-те езика).
/// </summary>
public sealed record PasswordReport(double Guesses, int Score, string? WarningKey, IReadOnlyList<string> SuggestionKeys)
{
    public PasswordStrength Strength => Score switch
    {
        <= 1 => PasswordStrength.Weak,
        2 => PasswordStrength.Medium,
        3 => PasswordStrength.Strong,
        _ => PasswordStrength.VeryStrong,
    };
}

/// <summary>
/// Б9 (концепцията, 29.11.2026): реалистична оценка на паролата със zxcvbn (Dropbox, MIT; пакет zxcvbn-core) –
/// разпознава думи, имена, дати, години, повторения, клавиатурни поредици. Работи изцяло на компютъра.
/// Към английските речници на zxcvbn се добавят чести български имена, градове и думи (на кирилица и
/// на латиница). Времето за разбиване се смята от броя опити и реалното забавяне от PIM 1415.
/// ВНИМАНИЕ: zxcvbn иска паролата като текст (string) – тя остава за кратко в паметта, докато я събере
/// почистването на .NET. Цената на точната оценка; самите контейнери ползват само байтове, които се зачистват.
/// </summary>
public static class PasswordEstimator
{
    /// <summary>
    /// Опити в секунда при PIM 1415 (SHA-512, ~1,4 млн. итерации): 1 мощна видеокарта ~1000; 1000 видеокарти;
    /// държава с огромни ресурси ~ милион видеокарти. Груби числа – за ред на величината.
    /// </summary>
    public const double PerSecondOneGpu = 1000, PerSecondThousandGpus = 1e6, PerSecondState = 1e9;

    /// <summary>Средно време за разбиване в секунди.</summary>
    public static double CrackSeconds(double guesses, double perSecond) => Math.Max(0, guesses) / 2 / perSecond;

    public static PasswordReport Estimate(string password)
    {
        if (string.IsNullOrEmpty(password)) return new PasswordReport(0, 0, null, []);
        var r = Zxcvbn.Core.EvaluatePassword(password, BulgarianWords);
        return new PasswordReport(r.Guesses, r.Score, Key(r.Feedback?.Warning),
            (r.Feedback?.Suggestions ?? []).Select(Key).Where(k => k != null).Cast<string>().Distinct().ToList());
    }

    /// <summary>Английският текст на zxcvbn → ключ за превод (Zx_…); непознат → общ съвет.</summary>
    private static string? Key(string? english)
    {
        if (string.IsNullOrWhiteSpace(english)) return null;
        string e = english.ToLowerInvariant();
        return e switch
        {
            _ when e.Contains("straight rows") => "Zx_StraightRows",
            _ when e.Contains("short keyboard") => "Zx_ShortKeyboard",
            _ when e.Contains("longer keyboard") => "Zx_LongerKeyboard",
            _ when e.Contains("abcabcabc") => "Zx_RepeatsPattern",
            _ when e.Contains("repeats like") => "Zx_RepeatsChar",
            _ when e.Contains("avoid repeated") => "Zx_AvoidRepeats",
            _ when e.StartsWith("sequences") => "Zx_Sequences",
            _ when e.Contains("avoid sequences") => "Zx_AvoidSequences",
            _ when e.Contains("recent years are") => "Zx_RecentYears",
            _ when e.Contains("avoid recent years") => "Zx_AvoidRecentYears",
            _ when e.Contains("years that are associated") && !e.Contains("dates") => "Zx_AvoidYearsYou",
            _ when e.Contains("dates and years") => "Zx_AvoidDates",
            _ when e.Contains("dates are often") => "Zx_Dates",
            _ when e.Contains("top-10 ") => "Zx_Top10",
            _ when e.Contains("top-100 ") => "Zx_Top100",
            _ when e.Contains("very common password") => "Zx_VeryCommon",
            _ when e.Contains("similar to a commonly") => "Zx_SimilarCommon",
            _ when e.Contains("word by itself") => "Zx_SingleWord",
            _ when e.Contains("names and surnames by themselves") => "Zx_NamesAlone",
            _ when e.Contains("common names and surnames") => "Zx_CommonNames",
            _ when e.Contains("a few words") => "Zx_FewWords",
            _ when e.Contains("no need for symbols") => "Zx_NoNeedSymbols",
            _ when e.Contains("another word or two") => "Zx_AddWords",
            _ when e.Contains("capitalization") => "Zx_Capitalization",
            _ when e.Contains("all-uppercase") => "Zx_AllUpper",
            _ when e.Contains("reversed words") => "Zx_Reversed",
            _ when e.Contains("predictable substitutions") => "Zx_Substitutions",
            _ => "Zx_AddWords",
        };
    }

    /// <summary>Чести български имена, градове и думи – на кирилица и на латиница (zxcvbn ги познава само на английски).</summary>
    public static readonly string[] BulgarianWords = Build(
        // имена
        "иван ivan георги georgi георгий димитър dimitar dimityr петър petar petyr николай nikolay nikolai " +
        "стоян stoyan тодор todor христо hristo васил vasil васко vasko александър aleksandar alexander " +
        "мария maria елена elena йорданка yordanka иванка ivanka цветелина tsvetelina десислава desislava " +
        "гергана gergana надежда nadezhda петя petya росица rositsa галина galina виктория viktoria " +
        "кристина kristina станислав stanislav красимир krasimir любомир lyubomir огнян ognyan оги ogi " +
        "здравков zdravkov иванов ivanov петров petrov георгиев georgiev димитров dimitrov николов nikolov " +
        // градове
        "софия sofia sofiya пловдив plovdiv варна varna бургас burgas русе ruse стара загора zagora плевен pleven " +
        "сливен sliven добрич dobrich шумен shumen перник pernik хасково haskovo ямбол yambol пазарджик pazardzhik " +
        "благоевград blagoevgrad велико tarnovo търново габрово gabrovo враца vratsa видин vidin монтана montana " +
        "банско bansko боровец borovets созопол sozopol несебър nesebar дружба druzhba " +
        // думи
        "парола parola obicham обичам любов lyubov bulgaria българия бг bg мама mama тате tate баба baba " +
        "дядо dyado котка kotka куче kuche кученце slance слънце мечка mechka вълк valk лъв lav " +
        "здравей zdravei привет privet тайна taina таен taen ключ klyuch сейф seif пари pari банка banka " +
        "работа rabota къща kashta дом dom море more планина planina лято lyato зима zima пролет prolet " +
        "есен esen левски levski цска cska ботев botev лудогорец ludogorets футбол futbol " +
        "qwerty йцукен asdfgh ячшерт");

    private static string[] Build(string words) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant()).Distinct().ToArray();
}
