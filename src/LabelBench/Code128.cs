namespace LabelBench;

/// <summary>Code 128 barcode encoder (code set B for text, code set C for even-length digit strings).</summary>
public static class Code128
{
    // Bar/space widths for symbol values 0..105; each sums to 11 modules.
    static readonly string[] Patterns =
    [
        "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
        "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
        "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
        "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
        "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
        "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
        "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
        "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
        "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
        "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
        "114131","311141","411131","211412","211214","211232",
    ];
    const string Stop = "2331112";

    /// <summary>Returns the bar pattern as modules (true = bar), without quiet zones.</summary>
    public static bool[] Encode(string text)
    {
        if (text.Length == 0) throw new ArgumentException("Barcode data is empty.");
        var values = new List<int>();
        if (text.Length % 2 == 0 && text.Length >= 4 && text.All(char.IsAsciiDigit))
        {
            values.Add(105);   // start C: pairs of digits
            for (int i = 0; i < text.Length; i += 2) values.Add(int.Parse(text.AsSpan(i, 2)));
        }
        else
        {
            values.Add(104);   // start B: printable ASCII
            foreach (char c in text)
            {
                if (c < 32 || c > 126) throw new ArgumentException($"Code 128 can't encode '{c}'. Use plain letters, digits and symbols, or a QR code.");
                values.Add(c - 32);
            }
        }
        int check = values[0];
        for (int i = 1; i < values.Count; i++) check += i * values[i];
        values.Add(check % 103);

        var modules = new List<bool>();
        foreach (var p in values.Select(v => Patterns[v]).Append(Stop))
            for (int i = 0; i < p.Length; i++)
                modules.AddRange(Enumerable.Repeat(i % 2 == 0, p[i] - '0'));
        return modules.ToArray();
    }
}
