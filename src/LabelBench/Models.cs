namespace LabelBench;

/// <summary>Printable dots across a tape and where they start on the print head.</summary>
public readonly record struct TapeArea(int Dots, int Offset);

/// <summary>
/// A P-touch model: how it is identified, its print head and the printable area of each tape width.
/// Numbers come from the printers' own model definitions (head pins, resolution, printable dots and pin offset per
/// tape). Tape widths are in mm; 3.5 mm tape is stored as 4, which is what the printers report in their status.
/// </summary>
public sealed record PrinterModel(
    string Name,
    byte Series, byte Code,          // status block bytes 3 and 4
    int HeadPins, int Dpi,
    int MarginDots,                  // Brother's default feed margin (ESC i d)
    bool AutoCut, bool HalfCut,
    bool Tested,                     // verified on a real printer
    IReadOnlyDictionary<int, TapeArea> Tapes)
{
    /// <summary>Raster line width the protocol uses: at least 128 dots; a 64-pin head sits in the middle of it.</summary>
    public int LineDots => Math.Max(128, HeadPins);
    public int LineBytes => LineDots / 8;
    public int HeadOffset => (LineDots - HeadPins) / 2;
    public int MaxTapeMm => Tapes.Keys.Max();
    public bool IsN25 => Series == 0x41 && Code == 0x30;

    public TapeArea Area(int tapeMm) =>
        Tapes.TryGetValue(tapeMm, out var a) ? a : Tapes[Tapes.Keys.Where(k => k <= tapeMm).DefaultIfEmpty(Tapes.Keys.Min()).Max()];

    public int MmToDots(double mm) => (int)Math.Round(mm * Dpi / 25.4);
    public double DotsToMm(int dots) => dots * 25.4 / Dpi;

    public static string TapeName(int mm) => mm == 4 ? "3.5 mm" : $"{mm} mm";
    public override string ToString() => Name;
}

public static class PrinterModels
{
    static Dictionary<int, TapeArea> T(params (int mm, int dots, int offset)[] t) => t.ToDictionary(x => x.mm, x => new TapeArea(x.dots, x.offset));

    // Printable area per tape, by head size.
    static readonly Dictionary<int, TapeArea> Head64 = T((6, 32, 16), (9, 50, 7), (12, 64, 0));
    static readonly Dictionary<int, TapeArea> Head128x12 = T((4, 18, 55), (6, 32, 48), (9, 50, 39), (12, 64, 32));
    static readonly Dictionary<int, TapeArea> Head128x18 = T((4, 24, 52), (6, 32, 48), (9, 50, 39), (12, 70, 29), (18, 112, 8));
    static readonly Dictionary<int, TapeArea> Head128x24 = T((4, 24, 52), (6, 32, 48), (9, 50, 39), (12, 70, 29), (18, 112, 8), (24, 128, 0));
    static readonly Dictionary<int, TapeArea> Head560x36 = T((4, 48, 248), (6, 64, 240), (9, 106, 219), (12, 150, 197), (18, 234, 155), (24, 320, 112), (36, 454, 45));

    public static readonly PrinterModel[] All =
    [
        //  name           series code  pins dpi margin auto  half   tested
        new("PT-N25BT",    0x41, 0x30,  64, 180, 28, false, false, true,  Head64),
        new("PT-P300BT",   0x30, 0x72, 128, 180, 17, false, false, false, Head128x12),
        new("PT-P320BT",   0x30, 0x83, 128, 180, 17, false, false, false, Head128x12),
        new("PT-P710BT",   0x30, 0x76, 128, 180, 14, true,  false, false, Head128x24),
        new("PT-P715eBT",  0x30, 0x77, 128, 180, 14, true,  false, false, Head128x24),
        new("PT-P910BT",   0x30, 0x78, 560, 360, 14, true,  true,  false, Head560x36),
        new("PT-E310BT",   0x30, 0x7D, 128, 180, 14, false, false, false, Head128x18),
        new("PT-E560BT",   0x30, 0x7F, 128, 180, 14, true,  true,  false, Head128x24),
        new("PT-E720BT",   0x30, 0x81, 128, 180, 14, true,  false, false, Head128x24),
        new("PT-E920BT",   0x30, 0x82, 560, 360, 14, true,  true,  false, Head560x36),
        new("PT-D460BT",   0x30, 0x7B, 128, 180, 14, false, false, false, Head128x18),
        new("PT-D610BT",   0x30, 0x7C, 128, 180, 14, true,  false, false, Head128x24),
    ];

    public static PrinterModel Default => All[0];

    public static PrinterModel? FromStatus(byte series, byte code) => All.FirstOrDefault(m => m.Series == series && m.Code == code);

    public static PrinterModel ByName(string? name) =>
        All.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Default;

    /// <summary>Guesses the model from a Bluetooth name such as "PT-P710BT1234".</summary>
    public static PrinterModel? FromDeviceName(string? name) =>
        name is null ? null : All.OrderByDescending(m => m.Name.Length).FirstOrDefault(m => name.StartsWith(m.Name, StringComparison.OrdinalIgnoreCase));
}
