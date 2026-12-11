using System.Reflection;

namespace MaxaVault.Core;

/// <summary>Обща информация за програмата (име, версия).</summary>
public static class AppInfo
{
    public const string Name = "MaxaVault";

    /// <summary>Подпис на програмата – в „Относно“ и в лентата на състоянието.</summary>
    public const string Signature = "by MaxaSoft";

    /// <summary>
    /// Страница за дарения на сайта Maxa Soft (отваря се в браузъра; програмата сама не се свързва с интернет).
    /// ВРЕМЕННО (28.11.2026): началната страница на сайта, докато страницата за дарения не е готова –
    /// тогава се сменя само този ред (напр. „https://maxasoft.app/donate“).
    /// </summary>
    public static readonly string? DonationUrl = "https://maxasoft.app/";

    /// <summary>Версията идва от Directory.Build.props.</summary>
    public static Version Version =>
        typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";

    /// <summary>Бележка за лиценза на двигателя (задължителна при разпространение).</summary>
    public const string EngineNotice =
        "MaxaVault uses the VeraCrypt engine (driver " + Driver.DriverService.DriverVersionText + "). " +
        "VeraCrypt is licensed under the Apache License 2.0 " +
        "and the TrueCrypt License 3.0. MaxaVault is not affiliated with or endorsed by IDRIX or the VeraCrypt project. " +
        "Movie containers use FFmpeg (https://ffmpeg.org), licensed under the LGPL v2.1 or later; " +
        "the FFmpeg build and its source are listed in the licenses folder. " +
        "Password strength estimation uses zxcvbn (© 2012 Dropbox, Inc.; © 2020 Tony Richards; MIT License).";
}
