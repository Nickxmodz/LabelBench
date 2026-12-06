using System.Text;

namespace LabelBench;

/// <summary>
/// Minimal QR code encoder (ISO/IEC 18004): byte mode, error correction L or M, versions 1-6.
/// Labels are small, so this covers up to 134 bytes, plenty for URLs, Wi-Fi strings and IDs.
/// </summary>
public static class QrCode
{
    // Per version (index 1..6): total codewords, then [L, M] as (EC codewords per block, number of blocks).
    static readonly int[] TotalCodewords = [0, 26, 44, 70, 100, 134, 172];
    static readonly (int ec, int blocks)[,] Ec =
    {
        { (0, 0), (0, 0) },
        { (7, 1), (10, 1) }, { (10, 1), (16, 1) }, { (15, 1), (26, 1) },
        { (20, 1), (18, 2) }, { (26, 1), (24, 2) }, { (18, 2), (16, 4) },
    };
    static readonly int[] AlignPos = [0, 0, 18, 22, 26, 30, 34];

    /// <summary>Encodes text as UTF-8. Returns modules[y, x] (true = dark), smallest version that fits, preferring level M.</summary>
    public static bool[,] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        foreach (int level in new[] { 1, 0 })          // 1 = M, 0 = L
            for (int v = 1; v <= 6; v++)
            {
                var (ec, blocks) = Ec[v, level];
                int dataCw = TotalCodewords[v] - ec * blocks;
                if (4 + 8 + data.Length * 8 <= dataCw * 8) return Build(v, level, ec, blocks, dataCw, data);
            }
        throw new ArgumentException($"Too much data for a label QR code ({data.Length} bytes, max 134).");
    }

    /// <summary>Modules per side the text needs (for checking it will be big enough to scan).</summary>
    public static int SizeFor(string text) => Encode(text).GetLength(0);

    static bool[,] Build(int version, int level, int ecLen, int blocks, int dataCw, byte[] data)
    {
        // Data bit stream: mode 0100, 8-bit count, bytes, terminator, pad.
        var bits = new List<bool>();
        void Put(int value, int n) { for (int i = n - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
        Put(4, 4); Put(data.Length, 8);
        foreach (var b in data) Put(b, 8);
        Put(0, Math.Min(4, dataCw * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        var cw = new List<byte>();
        for (int i = 0; i < bits.Count; i += 8) { int b = 0; for (int j = 0; j < 8; j++) b = (b << 1) | (bits[i + j] ? 1 : 0); cw.Add((byte)b); }
        for (int pad = 0; cw.Count < dataCw; pad ^= 1) cw.Add(pad == 0 ? (byte)0xEC : (byte)0x11);

        // Split into equal blocks (true for every version/level used here), add Reed-Solomon, interleave.
        int perBlock = dataCw / blocks;
        var divisor = RsDivisor(ecLen);
        var dataBlocks = new List<byte[]>(); var ecBlocks = new List<byte[]>();
        for (int b = 0; b < blocks; b++)
        {
            var d = cw.GetRange(b * perBlock, perBlock).ToArray();
            dataBlocks.Add(d); ecBlocks.Add(RsRemainder(d, divisor));
        }
        var all = new List<byte>();
        for (int i = 0; i < perBlock; i++) foreach (var d in dataBlocks) all.Add(d[i]);
        for (int i = 0; i < ecLen; i++) foreach (var e in ecBlocks) all.Add(e[i]);

        int size = version * 4 + 17;
        var m = new bool[size, size]; var fn = new bool[size, size];
        void Set(int x, int y, bool dark) { m[y, x] = dark; fn[y, x] = true; }

        // Function patterns.
        for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= size || y >= size) continue;
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(x, y, d != 2 && d != 4);
                }
        if (version > 1)
        {
            int a = AlignPos[version];
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    Set(a + dx, a + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }
        DrawFormat(m, fn, size, level, 0);   // reserve format areas (real bits drawn after masking)

        // Codewords, zigzag from the bottom-right.
        int bit = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    if (fn[y, x]) continue;
                    if (bit < all.Count * 8) m[y, x] = ((all[bit >> 3] >> (7 - (bit & 7))) & 1) != 0;
                    bit++;
                }
        }

        // Pick the mask with the lowest penalty.
        bool[,]? best = null; int bestScore = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            var t = (bool[,])m.Clone();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (!fn[y, x] && MaskBit(mask, x, y)) t[y, x] = !t[y, x];
            DrawFormat(t, fn, size, level, mask);
            int score = Penalty(t, size);
            if (score < bestScore) { bestScore = score; best = t; }
        }
        return best!;
    }

    static bool MaskBit(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    static void DrawFormat(bool[,] m, bool[,] fn, int size, int level, int mask)
    {
        int formatLevel = level == 0 ? 1 : 0;   // L = 01, M = 00
        int data = formatLevel << 3 | mask, rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int bits = (data << 10 | rem) ^ 0x5412;
        bool B(int i) => ((bits >> i) & 1) != 0;
        void Set(int x, int y, bool d) { m[y, x] = d; fn[y, x] = true; }
        for (int i = 0; i <= 5; i++) Set(8, i, B(i));
        Set(8, 7, B(6)); Set(8, 8, B(7)); Set(7, 8, B(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, B(i));
        for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, B(i));
        for (int i = 8; i < 15; i++) Set(8, size - 15 + i, B(i));
        Set(8, size - 8, true);
    }

    static int Penalty(bool[,] m, int size)
    {
        int score = 0, dark = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int a = 0; a < size; a++)
            {
                int run = 1;
                for (int b = 1; b <= size; b++)
                {
                    bool same = b < size && (pass == 0 ? m[a, b] == m[a, b - 1] : m[b, a] == m[b - 1, a]);
                    if (same) run++;
                    else { if (run >= 5) score += run - 2; run = 1; }
                }
                // Finder-like 1:1:3:1:1 patterns with light space on one side.
                for (int b = 0; b + 10 < size; b++)
                {
                    bool G(int k) => pass == 0 ? m[a, b + k] : m[b + k, a];
                    bool core = G(0) && !G(1) && G(2) && G(3) && G(4) && !G(5) && G(6);
                    if (core && !G(7) && !G(8) && !G(9) && !G(10)) score += 40;
                    bool core2 = G(4) && !G(5) && G(6) && G(7) && G(8) && !G(9) && G(10);
                    if (core2 && !G(0) && !G(1) && !G(2) && !G(3)) score += 40;
                }
            }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (m[y, x]) dark++;
                if (x + 1 < size && y + 1 < size && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
            }
        int total = size * size;
        score += Math.Abs(dark * 20 - total * 10) / total * 10;
        return score;
    }

    static byte[] RsDivisor(int degree)
    {
        var r = new byte[degree]; r[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                r[j] = Mul(r[j], root);
                if (j + 1 < degree) r[j] ^= r[j + 1];
            }
            root = Mul(root, 0x02);
        }
        return r;
    }

    static byte[] RsRemainder(byte[] data, byte[] divisor)
    {
        var r = new byte[divisor.Length];
        foreach (var b in data)
        {
            byte factor = (byte)(b ^ r[0]);
            Array.Copy(r, 1, r, 0, r.Length - 1); r[^1] = 0;
            for (int i = 0; i < r.Length; i++) r[i] ^= Mul(divisor[i], factor);
        }
        return r;
    }

    static byte Mul(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }
}
