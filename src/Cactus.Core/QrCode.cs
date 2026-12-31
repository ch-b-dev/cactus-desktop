using System.Text;

namespace Cactus.Core;

/// <summary>A picture of black and white squares with a text, which a phone reads with its camera (ISO/IEC 18004).</summary>
public sealed class QrCode
{
    /// <summary>More than this gives squares that are too small for a camera.</summary>
    public const int MaxBytes = 1000;

    // For the versions 1 to 40, first with the low and then with the medium error correction
    private static readonly byte[][] CheckBytes =
    [
        [7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28]
    ];

    private static readonly byte[][] BlockCounts =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49]
    ];

    // How the format of the picture names these two levels
    private static readonly int[] LevelNames = [1, 0];

    private readonly bool[,] dark;
    private readonly bool[,] isFixed;
    private readonly int version;
    private readonly int level;

    /// <summary>Squares per side, without the white edge that belongs around it.</summary>
    public int Size { get; }

    public bool this[int x, int y] => dark[x, y];

    /// <summary>Null when the text is too long.</summary>
    public static QrCode? Create(string text) => Create(text, MaxBytes);

    internal static QrCode? Create(string text, int maxBytes)
    {
        var data = Encoding.UTF8.GetBytes(text);
        if (data.Length > maxBytes) return null;
        // The better correction, as long as the squares stay big
        foreach (var (level, most) in new[] { (1, 10), (0, 40) })
        {
            for (var version = 1; version <= most; version++)
            {
                if (data.Length * 8 + 4 + LengthBits(version) <= DataBytes(version, level) * 8) return new QrCode(data, version, level);
            }
        }
        return null;
    }

    private QrCode(byte[] data, int version, int level)
    {
        (this.version, this.level) = (version, level);
        Size = version * 4 + 17;
        dark = new bool[Size, Size];
        isFixed = new bool[Size, Size];
        DrawFixed();
        DrawData(AddChecks(Pack(data)));

        var best = 0;
        var least = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(mask);
            DrawFormat(mask);
            if (Penalty() is var penalty && penalty < least) (least, best) = (penalty, mask);
            // The second time takes it away
            ApplyMask(mask);
        }
        ApplyMask(best);
        DrawFormat(best);
    }

    private static int LengthBits(int version) => version < 10 ? 8 : 16;

    private static int DataBytes(int version, int level) => AllBits(version) / 8 - CheckBytes[level][version - 1] * BlockCounts[level][version - 1];

    /// <summary>The squares that are left for data and checks.</summary>
    private static int AllBits(int version)
    {
        var bits = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            var count = version / 7 + 2;
            bits -= (25 * count - 10) * count - 55;
            if (version >= 7) bits -= 36;
        }
        return bits;
    }

    private byte[] Pack(byte[] data)
    {
        var all = new byte[DataBytes(version, level)];
        var at = 0;
        Add(0b0100, 4);
        Add(data.Length, LengthBits(version));
        foreach (var value in data) Add(value, 8);
        // The end mark is zeros, which are there already
        at = (Math.Min(at + 4, all.Length * 8) + 7) / 8;
        for (var fill = 0xEC; at < all.Length; fill ^= 0xEC ^ 0x11) all[at++] = (byte)fill;
        return all;

        void Add(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--, at++) all[at / 8] |= (byte)((value >> i & 1) << (7 - at % 8));
        }
    }

    /// <summary>Splits the data into blocks, adds the checks to each, and mixes the blocks.</summary>
    private byte[] AddChecks(byte[] data)
    {
        var count = BlockCounts[level][version - 1];
        var checkLength = CheckBytes[level][version - 1];
        var total = AllBits(version) / 8;
        var shortBlocks = count - total % count;
        var shortLength = total / count - checkLength;
        var divisor = Divisor(checkLength);
        var blocks = new List<(byte[] Data, byte[] Checks)>();
        for (int i = 0, from = 0; i < count; i++)
        {
            var block = data[from..(from += shortLength + (i < shortBlocks ? 0 : 1))];
            blocks.Add((block, Remainder(block, divisor)));
        }
        var result = new List<byte>(total);
        for (var i = 0; i <= shortLength; i++)
        {
            foreach (var block in blocks) if (i < block.Data.Length) result.Add(block.Data[i]);
        }
        for (var i = 0; i < checkLength; i++)
        {
            foreach (var block in blocks) result.Add(block.Checks[i]);
        }
        return [.. result];
    }

    private static byte[] Divisor(int degree)
    {
        var result = new byte[degree];
        result[^1] = 1;
        byte root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree) result[j] ^= result[j + 1];
            }
            root = Multiply(root, 2);
        }
        return result;
    }

    private static byte[] Remainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var value in data)
        {
            var factor = (byte)(value ^ result[0]);
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return result;
    }

    /// <summary>In the field of 256 numbers that the checks use.</summary>
    private static byte Multiply(byte x, byte y)
    {
        var result = 0;
        for (var i = 7; i >= 0; i--)
        {
            result = result << 1 ^ (result >> 7) * 0x11D;
            result ^= (y >> i & 1) * x;
        }
        return (byte)result;
    }

    private void Fix(int x, int y, bool isDark)
    {
        dark[x, y] = isDark;
        isFixed[x, y] = true;
    }

    private void DrawFixed()
    {
        for (var i = 0; i < Size; i++)
        {
            Fix(6, i, i % 2 == 0);
            Fix(i, 6, i % 2 == 0);
        }
        // The big squares in three corners
        foreach (var (centerX, centerY) in new[] { (3, 3), (Size - 4, 3), (3, Size - 4) })
        {
            for (var y = Math.Max(0, centerY - 4); y <= Math.Min(Size - 1, centerY + 4); y++)
            {
                for (var x = Math.Max(0, centerX - 4); x <= Math.Min(Size - 1, centerX + 4); x++)
                {
                    Fix(x, y, Math.Max(Math.Abs(x - centerX), Math.Abs(y - centerY)) is not (2 or 4));
                }
            }
        }
        // The small ones between them
        var places = SmallSquares();
        for (var i = 0; i < places.Length; i++)
        {
            for (var j = 0; j < places.Length; j++)
            {
                if ((i, j) == (0, 0) || (i, j) == (0, places.Length - 1) || (i, j) == (places.Length - 1, 0)) continue;
                for (var y = -2; y <= 2; y++)
                {
                    for (var x = -2; x <= 2; x++) Fix(places[i] + x, places[j] + y, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
                }
            }
        }
        DrawFormat(0);
        if (version < 7) return;
        var rest = version;
        for (var i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
        var bits = version << 12 | rest;
        for (var i = 0; i < 18; i++)
        {
            var (a, b) = (Size - 11 + i % 3, i / 3);
            Fix(a, b, (bits >> i & 1) != 0);
            Fix(b, a, (bits >> i & 1) != 0);
        }
    }

    private int[] SmallSquares()
    {
        if (version == 1) return [];
        var count = version / 7 + 2;
        var step = (version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
        var places = new int[count];
        places[0] = 6;
        for (int i = count - 1, at = Size - 7; i > 0; i--, at -= step) places[i] = at;
        return places;
    }

    private void DrawFormat(int mask)
    {
        var data = LevelNames[level] << 3 | mask;
        var rest = data;
        for (var i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
        var bits = (data << 10 | rest) ^ 0x5412;
        bool Bit(int i) => (bits >> i & 1) != 0;

        for (var i = 0; i <= 5; i++) Fix(8, i, Bit(i));
        Fix(8, 7, Bit(6));
        Fix(8, 8, Bit(7));
        Fix(7, 8, Bit(8));
        for (var i = 9; i < 15; i++) Fix(14 - i, 8, Bit(i));

        for (var i = 0; i < 8; i++) Fix(Size - 1 - i, 8, Bit(i));
        for (var i = 8; i < 15; i++) Fix(8, Size - 15 + i, Bit(i));
        Fix(8, Size - 8, true);
    }

    /// <summary>In columns of two, from the right, up and down in turn.</summary>
    private void DrawData(byte[] data)
    {
        var at = 0;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var i = 0; i < Size; i++)
            {
                var y = (right + 1 & 2) == 0 ? Size - 1 - i : i;
                for (var x = right; x >= right - 1; x--)
                {
                    if (isFixed[x, y] || at >= data.Length * 8) continue;
                    dark[x, y] = (data[at / 8] >> (7 - at % 8) & 1) != 0;
                    at++;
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
                if (isFixed[x, y]) continue;
                dark[x, y] ^= mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0
                };
            }
        }
    }

    /// <summary>High for pictures that are hard to read: long lines, big areas, and what looks like a corner square.</summary>
    private int Penalty()
    {
        var result = 0;
        var count = 0;
        for (var a = 0; a < Size; a++)
        {
            result += Line(i => dark[i, a]) + Line(i => dark[a, i]);
            for (var b = 0; b < Size; b++)
            {
                if (dark[a, b]) count++;
                if (a > 0 && b > 0 && dark[a, b] == dark[a - 1, b] && dark[a, b] == dark[a, b - 1] && dark[a, b] == dark[a - 1, b - 1]) result += 3;
            }
        }
        var all = Size * Size;
        return result + (Math.Abs(count * 20 - all * 10) + all - 1) / all * 10 - 10;

        int Line(Func<int, bool> at)
        {
            var points = 0;
            var length = 0;
            var last = 0;
            for (var i = 0; i < Size; i++)
            {
                length = i > 0 && at(i) == at(i - 1) ? length + 1 : 1;
                if (length == 5) points += 3;
                else if (length > 5) points++;
                last = (last << 1 | (at(i) ? 1 : 0)) & 0x7FF;
                if (i >= 10 && last is 0b10111010000 or 0b00001011101) points += 40;
            }
            return points;
        }
    }
}
