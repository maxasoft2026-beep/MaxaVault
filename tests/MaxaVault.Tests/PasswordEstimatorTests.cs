using MaxaVault.Core.Creation;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>Б9: оценката със zxcvbn (+ български думи) и времето за разбиване.</summary>
public class PasswordEstimatorTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData("123456")]
    [InlineData("password")]
    [InlineData("qwerty123")]
    [InlineData("sofia1990")]
    [InlineData("ivan2026")]
    [InlineData("Котка2024")]
    [InlineData("Kotka-Pie-Mlqko7")]
    [InlineData("correct horse battery staple")]
    [InlineData("Котката-Мърка-Спи-На-Терасата-2026!")]
    [InlineData("vT9#qL2!mZ8@wX4$")]
    public void Show(string pw)
    {
        var r = PasswordEstimator.Estimate(pw);
        log.WriteLine($"{pw,-40} score={r.Score} guesses=1e{Math.Log10(Math.Max(1, r.Guesses)):0.0} " +
            $"warn={r.WarningKey} sugg={string.Join(",", r.SuggestionKeys)} " +
            $"1gpu={PasswordEstimator.CrackSeconds(r.Guesses, PasswordEstimator.PerSecondOneGpu):0.##e0}s");
        Assert.InRange(r.Score, 0, 4);
    }

    [Fact]
    public void CommonAndBulgarian_AreWeak_PhrasesAreStrong()
    {
        var top = PasswordEstimator.Estimate("123456");
        Assert.Equal(PasswordStrength.Weak, top.Strength);
        Assert.Equal("Zx_Top10", top.WarningKey);

        // Български град/име + година – разпознава се (без речника би било по-силно).
        Assert.True(PasswordEstimator.Estimate("sofia1990").Guesses < 1e6);
        Assert.True(PasswordEstimator.Estimate("софия1990").Guesses < 1e6);

        var phrase = PasswordEstimator.Estimate("Котката-Мърка-Спи-На-Терасата-2026!");
        Assert.Equal(PasswordStrength.VeryStrong, phrase.Strength);
        Assert.Equal(PasswordStrength.Empty, CreationHelpers.Evaluate(""));
    }

    [Fact]
    public void CrackTimes_GrowWithGuesses_ShrinkWithPower()
    {
        double g = 1e14;
        double one = PasswordEstimator.CrackSeconds(g, PasswordEstimator.PerSecondOneGpu);
        double farm = PasswordEstimator.CrackSeconds(g, PasswordEstimator.PerSecondThousandGpus);
        double state = PasswordEstimator.CrackSeconds(g, PasswordEstimator.PerSecondState);
        Assert.True(one > farm && farm > state);
        Assert.Equal(1000, one / farm, 3);
        Assert.True(PasswordEstimator.CrackSeconds(g * 10, PasswordEstimator.PerSecondOneGpu) > one);
    }
}
