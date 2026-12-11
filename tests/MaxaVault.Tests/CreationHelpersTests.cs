using MaxaVault.Core.Creation;

namespace MaxaVault.Tests;

public class CreationHelpersTests
{
    [Fact]
    public void NaturalSize_IsNotRound_AndClose()
    {
        long gb = 1L << 30;
        for (int i = 0; i < 200; i++)
        {
            long s = CreationHelpers.NaturalSize(gb);
            Assert.NotEqual(0, s % (1024 * 1024));
            Assert.Equal(0, s % 4096);
            Assert.InRange(s, gb * 96 / 100, gb * 104 / 100);
        }
    }

    [Fact]
    public void MaxHidden_LeavesRoomForDecoy()
    {
        long f = 100L << 20;
        Assert.True(CreationHelpers.MaxHiddenSize(f) < f * 71 / 100);
        Assert.Equal(0, CreationHelpers.MaxHiddenSize(f) % 4096);
    }

    [Theory]
    [InlineData("", PasswordStrength.Empty)]
    [InlineData("123456", PasswordStrength.Weak)]
    [InlineData("aaaaaaaaaaaaaaaa", PasswordStrength.Weak)]
    [InlineData("Kotka-Pie-Mlqko7", PasswordStrength.VeryStrong)] // Б9: по zxcvbn (беше Strong по старата формула)
    [InlineData("sofia1990", PasswordStrength.Weak)]               // български град + година
    [InlineData("Котката-Мърка-Спи-На-Терасата-2026!", PasswordStrength.VeryStrong)]
    public void PasswordStrength_Levels(string pw, PasswordStrength expected) =>
        Assert.Equal(expected, CreationHelpers.Evaluate(pw));

    [Fact]
    public void PasswordStats_KindsAndCrackTime()
    {
        var s = CreationHelpers.Analyze("Kotka-Pie-Mlqko7");
        Assert.Equal(16, s.Length);
        Assert.True(s.Lower && s.Upper && s.Digits && s.Symbols);
        Assert.False(s.Other);
        Assert.True(CreationHelpers.Analyze("Котка").Other);
        Assert.Equal(PasswordStrength.VeryStrong, s.Strength);

        // По-дълга парола → много по-дълго разбиване; видеокартата – по-бърза от компютъра.
        double weak = CreationHelpers.CrackSeconds(CreationHelpers.Analyze("abc").Bits, CreationHelpers.GuessesPerSecondPc);
        double strong = CreationHelpers.CrackSeconds(s.Bits, CreationHelpers.GuessesPerSecondPc);
        Assert.True(weak < 60 * 60 * 24);
        Assert.True(strong > weak * 1e6);
        Assert.True(CreationHelpers.CrackSeconds(s.Bits, CreationHelpers.GuessesPerSecondGpu) < strong);
    }

    [Fact]
    public void Suggestions_ExistForEveryKind()
    {
        foreach (ContainerKind k in Enum.GetValues<ContainerKind>())
            Assert.NotEmpty(CreationHelpers.SuggestNames(k));
        Assert.EndsWith(".pak", CreationHelpers.SuggestNames(ContainerKind.GameData)[0]);
    }
}
