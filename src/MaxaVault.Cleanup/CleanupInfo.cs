namespace MaxaVault.Cleanup;

/// <summary>
/// Почистване на следите в Windows, свързани с контейнера („Последни“, Jump Lists, регистър,
/// shellbags, Prefetch, миниатюри, индекс, кошче). Кодът е общ с бъдещата отделна програма
/// за почистване. Попълва се в стъпка 6 (v0.7).
/// </summary>
public static class CleanupInfo
{
    public const string ModuleName = "MaxaVault.Cleanup";
}
