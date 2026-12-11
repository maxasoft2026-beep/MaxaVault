namespace MaxaVault.Core.Volume;

/// <summary>
/// Разположение на контейнер във формата на VeraCrypt (заглавна част версия 5).
/// <code>
/// 0        – 65535   : слот на нормалната заглавна част (първите 512 байта; останалото – случайни данни)
/// 65536    – 131071  : слот на скритата заглавна част (или случайни данни)
/// 131072   – N-131073: данни (криптирани)
/// N-131072 – N-65537 : резервно копие на нормалната заглавна част
/// N-65536  – N-1     : резервно копие на скритата заглавна част
/// </code>
/// </summary>
public static class VolumeLayout
{
    public const int HeaderSize = 512;
    public const int SaltSize = 64;
    public const int EncryptedOffset = 64;
    public const int EncryptedSize = HeaderSize - EncryptedOffset; // 448
    public const int MasterKeyDataOffset = 256;
    public const int MasterKeyDataSize = 256;

    public const long HeaderSlotSize = 65536;
    public const long HeaderGroupSize = 2 * HeaderSlotSize; // 131072
    public const long NormalHeaderOffset = 0;
    public const long HiddenHeaderOffset = HeaderSlotSize;
    public const long DataOffset = HeaderGroupSize;

    /// <summary>
    /// Място на вградения ключ за възстановяване вътре в слота (MaxaVault).
    /// VeraCrypt не чете тази област – за него тя е случайни данни.
    /// </summary>
    public const long RecoveryOffsetInSlot = 32768;

    public const ushort HeaderVersion = 5;
    public const ushort RequiredProgramVersion = 0x010B; // VeraCrypt 1.11+
    public const uint SectorSize = 512;

    /// <summary>Най-малкият размер на данните, който приемаме (1 MB).</summary>
    public const long MinDataSize = 1024 * 1024;

    public static long BackupHeaderOffset(long fileSize, bool hidden) =>
        fileSize - HeaderGroupSize + (hidden ? HeaderSlotSize : 0);

    public static long PrimaryHeaderOffset(bool hidden) => hidden ? HiddenHeaderOffset : NormalHeaderOffset;

    public static long NormalDataSize(long fileSize) => fileSize - 2 * HeaderGroupSize;

    /// <summary>Скритият контейнер е в края на данните на външния, точно преди резервните заглавни части.</summary>
    public static long HiddenDataStart(long fileSize, long hiddenSize) => fileSize - HeaderGroupSize - hiddenSize;
}
