using System;
using System.Globalization;
using System.Text;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// QR code of an invite link, so a friend can scan it with their phone. Byte mode, error correction level M,
/// versions 1 to 10 (up to 213 bytes: an invite link is about 80). Follows ISO/IEC 18004 the way Project Nayuki's
/// QR Code generator does (MIT), reduced to what Bloom needs: the plugin ships as a single DLL.
/// </summary>
public sealed class QrCode
{
    /// <summary>Largest version drawn (57×57 modules).</summary>
    public const int MaxVersion = 10;

    // Level M, versions 1 to 10 (index 0 unused): error correction codewords per block, and number of blocks.
    private static readonly int[] EccPerBlock = [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    private static readonly int[] BlockCount = [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5];

    private readonly bool[,] _modules;
    private readonly bool[,] _isFunction;

    private QrCode(int version, byte[] codewords)
    {
        Version = version;
        Size = (version * 4) + 17;
        _modules = new bool[Size, Size];
        _isFunction = new bool[Size, Size];

        DrawFunctionPatterns();
        DrawCodewords(AddEccAndInterleave(codewords));

        var best = 0;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(mask);
            DrawFormatBits(mask);
            var penalty = PenaltyScore();
            if (penalty < bestPenalty)
            {
                best = mask;
                bestPenalty = penalty;
            }

            ApplyMask(mask); // XOR again: undoes it.
        }

        Mask = best;
        ApplyMask(best);
        DrawFormatBits(best);
    }

    /// <summary>Gets the version (1 to <see cref="MaxVersion"/>).</summary>
    public int Version { get; }

    /// <summary>Gets the width and height in modules, without the quiet zone.</summary>
    public int Size { get; }

    /// <summary>Gets the mask pattern used (0 to 7).</summary>
    public int Mask { get; }

    /// <summary>
    /// Whether a module is dark.
    /// </summary>
    /// <param name="x">Column, from the left.</param>
    /// <param name="y">Row, from the top.</param>
    /// <returns>True for a dark module.</returns>
    public bool this[int x, int y] => _modules[y, x];

    /// <summary>
    /// Encodes a text (UTF-8).
    /// </summary>
    /// <param name="text">Text.</param>
    /// <returns>The QR code, or null if the text is too long.</returns>
    public static QrCode? Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        for (var version = 1; version <= MaxVersion; version++)
        {
            var capacityBits = DataCodewords(version) * 8;
            var countBits = version <= 9 ? 8 : 16;
            if (4 + countBits + (data.Length * 8) > capacityBits)
            {
                continue;
            }

            var bits = new BitBuffer(capacityBits);
            bits.Append(0b0100, 4); // Byte mode.
            bits.Append(data.Length, countBits);
            foreach (var b in data)
            {
                bits.Append(b, 8);
            }

            bits.Append(0, Math.Min(4, capacityBits - bits.Length)); // Terminator.
            bits.Append(0, (8 - (bits.Length % 8)) % 8);
            for (var pad = 0xEC; bits.Length < capacityBits; pad ^= 0xEC ^ 0x11)
            {
                bits.Append(pad, 8);
            }

            return new QrCode(version, bits.ToBytes());
        }

        return null;
    }

    /// <summary>
    /// Draws the code as SVG: dark modules on a white square, with the standard 4-module quiet zone.
    /// </summary>
    /// <returns>The SVG markup.</returns>
    public string ToSvg()
    {
        const int Border = 4;
        var path = new StringBuilder();
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                if (_modules[y, x])
                {
                    path.Append(CultureInfo.InvariantCulture, $"M{x + Border},{y + Border}h1v1h-1z");
                }
            }
        }

        var full = Size + (Border * 2);
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {full} {full}\" shape-rendering=\"crispEdges\" role=\"img\">"
            + $"<rect width=\"{full}\" height=\"{full}\" fill=\"#fff\"/><path d=\"{path}\" fill=\"#000\"/></svg>";
    }

    private static int RawDataModules(int version)
    {
        var result = (((16 * version) + 128) * version) + 64;
        if (version >= 2)
        {
            var align = (version / 7) + 2;
            result -= (((25 * align) - 10) * align) - 55;
            if (version >= 7)
            {
                result -= 36;
            }
        }

        return result;
    }

    private static int DataCodewords(int version) => (RawDataModules(version) / 8) - (EccPerBlock[version] * BlockCount[version]);

    private static bool Bit(long value, int index) => ((value >> index) & 1) != 0;

    private static int Multiply(int x, int y)
    {
        // Russian peasant multiplication in GF(2^8) modulo x^8 + x^4 + x^3 + x^2 + 1.
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return z;
    }

    private static byte[] ReedSolomonDivisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = (byte)Multiply(result[j], root);
                if (j + 1 < degree)
                {
                    result[j] ^= result[j + 1];
                }
            }

            root = Multiply(root, 0x02);
        }

        return result;
    }

    private static byte[] ReedSolomonRemainder(ReadOnlySpan<byte> data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++)
            {
                result[i] ^= (byte)Multiply(divisor[i], factor);
            }
        }

        return result;
    }

    private byte[] AddEccAndInterleave(byte[] data)
    {
        var blocks = BlockCount[Version];
        var eccLength = EccPerBlock[Version];
        var raw = RawDataModules(Version) / 8;
        var shortBlocks = blocks - (raw % blocks);
        var shortLength = raw / blocks;
        var divisor = ReedSolomonDivisor(eccLength);

        // Each block: its data, a gap in short blocks (so all have the same length), then its error correction.
        var all = new byte[blocks][];
        for (int i = 0, k = 0; i < blocks; i++)
        {
            var length = shortLength - eccLength + (i < shortBlocks ? 0 : 1);
            var block = new byte[shortLength + 1];
            Array.Copy(data, k, block, 0, length);
            ReedSolomonRemainder(data.AsSpan(k, length), divisor).CopyTo(block, block.Length - eccLength);
            k += length;
            all[i] = block;
        }

        var result = new byte[raw];
        for (int i = 0, k = 0; i <= shortLength; i++)
        {
            for (var j = 0; j < blocks; j++)
            {
                if (i != shortLength - eccLength || j >= shortBlocks)
                {
                    result[k++] = all[j][i];
                }
            }
        }

        return result;
    }

    private void SetFunction(int x, int y, bool dark)
    {
        _modules[y, x] = dark;
        _isFunction[y, x] = true;
    }

    private void DrawFunctionPatterns()
    {
        for (var i = 0; i < Size; i++)
        {
            SetFunction(6, i, i % 2 == 0);
            SetFunction(i, 6, i % 2 == 0);
        }

        DrawFinder(3, 3);
        DrawFinder(Size - 4, 3);
        DrawFinder(3, Size - 4);

        var positions = AlignmentPositions();
        var n = positions.Length;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                // Not over the finder patterns.
                if (!((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)))
                {
                    DrawAlignment(positions[i], positions[j]);
                }
            }
        }

        DrawFormatBits(0); // Reserves the area; drawn for real once the mask is chosen.
        DrawVersion();
    }

    private void DrawFinder(int x, int y)
    {
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                int xx = x + dx, yy = y + dy;
                if (xx >= 0 && xx < Size && yy >= 0 && yy < Size)
                {
                    SetFunction(xx, yy, distance != 2 && distance != 4);
                }
            }
        }
    }

    private void DrawAlignment(int x, int y)
    {
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                SetFunction(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        }
    }

    private int[] AlignmentPositions()
    {
        if (Version == 1)
        {
            return [];
        }

        var count = (Version / 7) + 2;
        var step = (((Version * 8) + (count * 3) + 5) / ((count * 4) - 4)) * 2;
        var result = new int[count];
        result[0] = 6;
        for (int i = count - 1, position = Size - 7; i >= 1; i--, position -= step)
        {
            result[i] = position;
        }

        return result;
    }

    private void DrawFormatBits(int mask)
    {
        var data = mask; // Level M is 00.
        var rem = data;
        for (var i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        }

        var bits = ((data << 10) | rem) ^ 0x5412;

        for (var i = 0; i <= 5; i++)
        {
            SetFunction(8, i, Bit(bits, i));
        }

        SetFunction(8, 7, Bit(bits, 6));
        SetFunction(8, 8, Bit(bits, 7));
        SetFunction(7, 8, Bit(bits, 8));
        for (var i = 9; i < 15; i++)
        {
            SetFunction(14 - i, 8, Bit(bits, i));
        }

        for (var i = 0; i < 8; i++)
        {
            SetFunction(Size - 1 - i, 8, Bit(bits, i));
        }

        for (var i = 8; i < 15; i++)
        {
            SetFunction(8, Size - 15 + i, Bit(bits, i));
        }

        SetFunction(8, Size - 8, true); // Always dark.
    }

    private void DrawVersion()
    {
        if (Version < 7)
        {
            return;
        }

        var rem = Version;
        for (var i = 0; i < 12; i++)
        {
            rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        }

        long bits = ((long)Version << 12) | (long)rem;
        for (var i = 0; i < 18; i++)
        {
            var dark = Bit(bits, i);
            int a = Size - 11 + (i % 3), b = i / 3;
            SetFunction(a, b, dark);
            SetFunction(b, a, dark);
        }
    }

    private void DrawCodewords(byte[] data)
    {
        var i = 0;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5; // Skips the vertical timing pattern.
            }

            for (var vert = 0; vert < Size; vert++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? Size - 1 - vert : vert;
                    if (!_isFunction[y, x] && i < data.Length * 8)
                    {
                        _modules[y, x] = Bit(data[i >> 3], 7 - (i & 7));
                        i++;
                    }
                }
            }
        }
    }

    private void ApplyMask(int mask)
    {
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => ((x * y) % 2) + ((x * y) % 3) == 0,
                    6 => (((x * y) % 2) + ((x * y) % 3)) % 2 == 0,
                    _ => (((x + y) % 2) + ((x * y) % 3)) % 2 == 0
                };
                _modules[y, x] ^= invert && !_isFunction[y, x];
            }
        }
    }

    private bool DarkOrLight(int x, int y) => x >= 0 && x < Size && y >= 0 && y < Size && _modules[y, x];

    private int PenaltyScore()
    {
        var result = 0;

        // Runs of five or more modules of the same colour, in rows and columns.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var a = 0; a < Size; a++)
            {
                var run = 1;
                for (var b = 1; b < Size; b++)
                {
                    var same = pass == 0 ? _modules[a, b] == _modules[a, b - 1] : _modules[b, a] == _modules[b - 1, a];
                    if (same)
                    {
                        run++;
                        continue;
                    }

                    result += run >= 5 ? run - 2 : 0;
                    run = 1;
                }

                result += run >= 5 ? run - 2 : 0;
            }
        }

        // 2×2 blocks of one colour.
        for (var y = 0; y < Size - 1; y++)
        {
            for (var x = 0; x < Size - 1; x++)
            {
                var c = _modules[y, x];
                if (c == _modules[y, x + 1] && c == _modules[y + 1, x] && c == _modules[y + 1, x + 1])
                {
                    result += 3;
                }
            }
        }

        // Patterns that look like a finder (1:1:3:1:1 with four light modules on one side), outside counts as light.
        ReadOnlySpan<bool> left = [false, false, false, false, true, false, true, true, true, false, true];
        ReadOnlySpan<bool> right = [true, false, true, true, true, false, true, false, false, false, false];
        for (var pass = 0; pass < 2; pass++)
        {
            for (var a = 0; a < Size; a++)
            {
                for (var b = -10; b < Size; b++)
                {
                    bool matchLeft = true, matchRight = true;
                    for (var k = 0; k < 11 && (matchLeft || matchRight); k++)
                    {
                        var dark = pass == 0 ? DarkOrLight(b + k, a) : DarkOrLight(a, b + k);
                        matchLeft &= dark == left[k];
                        matchRight &= dark == right[k];
                    }

                    result += (matchLeft ? 40 : 0) + (matchRight ? 40 : 0);
                }
            }
        }

        // Balance of dark and light modules.
        var darkCount = 0;
        foreach (var module in _modules)
        {
            darkCount += module ? 1 : 0;
        }

        var total = Size * Size;
        var k10 = ((Math.Abs((darkCount * 20) - (total * 10)) + total - 1) / total) - 1;
        return result + (k10 * 10);
    }

    private sealed class BitBuffer
    {
        private readonly bool[] _bits;

        public BitBuffer(int capacity) => _bits = new bool[capacity];

        public int Length { get; private set; }

        public void Append(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                _bits[Length++] = ((value >> i) & 1) != 0;
            }
        }

        public byte[] ToBytes()
        {
            var result = new byte[Length / 8];
            for (var i = 0; i < Length; i++)
            {
                if (_bits[i])
                {
                    result[i >> 3] |= (byte)(0x80 >> (i & 7));
                }
            }

            return result;
        }
    }
}
