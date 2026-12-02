using Xunit;

namespace Cloudless.Tests;

public sealed class InputDisplayManagerTests
{
    [Fact]
    public void FormatKeyChordOrdersAndDeduplicatesModifiersAndKeys()
    {
        int[] keys = { 0x42, 0xA1, 0xA2, 0x41, 0x42 };

        Assert.Equal("Ctrl + Shift + A + B", InputDisplayManager.FormatKeyChord(keys));
    }

    [Fact]
    public void FormatKeyChordReturnsEmptyForNoPressedKeys()
    {
        Assert.Equal(string.Empty, InputDisplayManager.FormatKeyChord(Array.Empty<int>()));
    }

    [Theory]
    [InlineData(0x70, "F1")]
    [InlineData(0x69, "Num 9")]
    [InlineData(0x25, "\u2190")]
    [InlineData(0x20, "Space")]
    [InlineData(0x5C, "Win")]
    public void GetKeyLabelFormatsCommonVirtualKeys(int virtualKey, string expectedLabel)
    {
        Assert.Equal(expectedLabel, InputDisplayManager.GetKeyLabel(virtualKey));
    }
}
