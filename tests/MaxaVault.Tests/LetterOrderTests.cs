using MaxaVault.Core.Driver;

namespace MaxaVault.Tests;

/// <summary>Буквите на контейнерите (решение на Оги, 30.11.2026): първо O…Z, после N…D; A, B, C – никога.</summary>
public class LetterOrderTests
{
    [Fact]
    public void StartsAtO_ThenUp_ThenDownFromN()
    {
        var l = VeraCryptDriver.OrderFreeLetters([]);
        Assert.Equal("OPQRSTUVWXYZNMLKJIHGFED", new string(l.ToArray()));
    }

    [Fact]
    public void SkipsUsedLetters()
    {
        var l = VeraCryptDriver.OrderFreeLetters(['C', 'D', 'o', 'P', 'Z']);
        // O, P, Z, D са заети (o – и с малка буква): Q R S T U V W X Y, после N M L K J I H G F E.
        Assert.Equal("QRSTUVWXYNMLKJIHGFE", new string(l.ToArray()));
    }

    [Fact]
    public void NeverABC()
    {
        var l = VeraCryptDriver.OrderFreeLetters([]);
        Assert.DoesNotContain('A', l);
        Assert.DoesNotContain('B', l);
        Assert.DoesNotContain('C', l);
    }
}
