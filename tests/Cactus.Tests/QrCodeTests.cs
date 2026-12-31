using Cactus.Core;
using ZXing;
using ZXing.Common;

namespace Cactus.Tests;

public sealed class QrCodeTests
{
    /// <summary>Another program has to read it.</summary>
    private static string? Read(QrCode code)
    {
        const int scale = 4;
        const int edge = 4;
        var size = (code.Size + 2 * edge) * scale;
        var pixels = new byte[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var (a, b) = (x / scale - edge, y / scale - edge);
                var isDark = a >= 0 && b >= 0 && a < code.Size && b < code.Size && code[a, b];
                pixels[y * size + x] = isDark ? (byte)0 : (byte)255;
            }
        }
        var reader = new BarcodeReaderGeneric { Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE], CharacterSet = "UTF-8", PureBarcode = true } };
        return reader.Decode(new RGBLuminanceSource(pixels, size, size, RGBLuminanceSource.BitmapFormat.Gray8))?.Text;
    }

    [Theory]
    [InlineData("https://example.org/")]
    [InlineData("https://example.org/a?b=c&d=%20#part")]
    [InlineData("https://de.wikipedia.org/wiki/Käse/日本語")]
    public void AnAddressCanBeRead(string url) => Assert.Equal(url, Read(QrCode.Create(url)!));

    [Fact]
    public void EverySizeCanBeRead()
    {
        var sizes = new HashSet<int>();
        for (var length = 1; length <= 2953; length += length < 220 ? 7 : 61)
        {
            var text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i * 7 % 26)));
            var code = QrCode.Create(text, 2953)!;
            sizes.Add(code.Size);
            Assert.True(text == Read(code), $"{length} letters");
        }
        Assert.True(sizes.Count >= 38, $"{sizes.Count} sizes");
    }

    [Fact]
    public void LongTextsAreRefused()
    {
        Assert.NotNull(QrCode.Create(new string('a', QrCode.MaxBytes)));
        Assert.Null(QrCode.Create(new string('a', QrCode.MaxBytes + 1)));
    }
}
