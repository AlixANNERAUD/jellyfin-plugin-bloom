using System;
using Jellyfin.Plugin.Bloom.Services;
using Xunit;

namespace Jellyfin.Plugin.Bloom.Tests;

// The codes were also decoded with an independent reader (jsQR) for every version, at the length limits.
public class QrCodeTests
{
    [Theory]
    [InlineData(14, 1)]
    [InlineData(15, 2)]
    [InlineData(84, 5)]
    [InlineData(85, 6)]
    [InlineData(180, 9)]
    [InlineData(181, 10)]
    [InlineData(213, 10)]
    public void PicksTheSmallestVersionThatFits(int length, int version)
    {
        var qr = QrCode.Encode(new string('x', length));
        Assert.NotNull(qr);
        Assert.Equal(version, qr.Version);
        Assert.Equal((version * 4) + 17, qr.Size);
    }

    [Fact]
    public void TooLongTextsGetNoCode() => Assert.Null(QrCode.Encode(new string('x', 214)));

    [Theory]
    [InlineData("https://films.alice.fr/Bloom/Join/q3ZtV8kPx2Lw9RmT4yHb6NcJ1sFgDa5EuWiKo7QvXzY")]
    [InlineData("http://192.168.1.10:8096/jellyfin/Bloom/Join/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void FinderPatternsAndFormatAreInPlace(string link)
    {
        var qr = QrCode.Encode(link)!;
        var n = qr.Size;

        // The three finder patterns: dark ring, light ring, dark 3×3 core.
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) })
        {
            for (var dy = -3; dy <= 3; dy++)
            {
                for (var dx = -3; dx <= 3; dx++)
                {
                    var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Assert.Equal(ring != 2, qr[cx + dx, cy + dy]);
                }
            }
        }

        // The format information next to the top-left finder: level M, the mask used, and a valid BCH code.
        var bits = 0;
        for (var i = 0; i <= 5; i++)
        {
            bits |= (qr[8, i] ? 1 : 0) << i;
        }

        bits |= (qr[8, 7] ? 1 : 0) << 6;
        bits |= (qr[8, 8] ? 1 : 0) << 7;
        bits |= (qr[7, 8] ? 1 : 0) << 8;
        for (var i = 9; i < 15; i++)
        {
            bits |= (qr[14 - i, 8] ? 1 : 0) << i;
        }

        var format = bits ^ 0x5412;
        Assert.Equal(0, format >> 13); // Level M.
        Assert.Equal(qr.Mask, (format >> 10) & 7);
        var rem = format >> 10;
        for (var i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        }

        Assert.Equal(format & 0x3FF, rem & 0x3FF);
        Assert.True(qr[8, n - 8]); // The dark module.
    }

    [Fact]
    public void SvgHasTheQuietZone()
    {
        var qr = QrCode.Encode("https://alice.example/Bloom/Join/x")!;
        var svg = qr.ToSvg();
        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Contains($"viewBox=\"0 0 {qr.Size + 8} {qr.Size + 8}\"", svg, StringComparison.Ordinal);
        Assert.Contains("M4,4h1v1h-1z", svg, StringComparison.Ordinal); // Top-left corner of the first finder.
    }
}
