namespace LabelBench;

/// <summary>The 32-byte status block Brother P-touch printers return for ESC i S and send as notifications.</summary>
public sealed class PrinterStatus
{
    public byte[] Raw { get; }
    public PrinterStatus(byte[] raw)
    {
        if (!IsStatus(raw)) throw new ArgumentException("Not a P-touch status block");
        Raw = raw;
    }

    public static bool IsStatus(byte[] b) => b.Length >= 32 && b[0] == 0x80 && b[1] == 0x20;

    public byte SeriesCode => Raw[3];
    public byte ModelCode => Raw[4];
    public byte Error1 => Raw[8];
    public byte Error2 => Raw[9];
    public int TapeWidthMm => Raw[10];
    public byte MediaType => Raw[11];
    public byte StatusType => Raw[18];   // 0 reply, 1 printing completed, 2 error, 4 turned off, 5 notification, 6 phase change
    public byte PhaseType => Raw[19];    // 0 receiving/editing, 1 printing

    public byte TapeColorCode => Raw[24];
    public byte TextColorCode => Raw[25];
    public bool BatteryLow => (Error1 & 0x08) != 0;
    public PrinterModel? Model => PrinterModels.FromStatus(SeriesCode, ModelCode);
    public string ModelName => Model?.Name ?? $"unknown P-touch (model code {SeriesCode:X2} {ModelCode:X2})";
    /// <summary>Tape width in mm as the app uses it (3.5 mm tape is reported, and stored, as 4).</summary>

    public string MediaName => MediaType switch
    {
        0x00 => "none", 0x01 => "laminated tape", 0x03 => "non-laminated tape", 0x04 => "fabric tape",
        0x11 => "heat-shrink tube", 0x13 => "fle tape", 0x14 => "flexible ID tape", 0x15 => "satin tape",
        0xFF => "incompatible tape", _ => $"tape type {MediaType:X2}",
    };

    public string TapeColor => Raw[24] switch
    {
        0x00 => "none", 0x01 => "white", 0x02 => "other", 0x03 => "clear", 0x04 => "red", 0x05 => "blue",
        0x06 => "yellow", 0x07 => "green", 0x08 => "black", 0x09 => "clear (white text)", 0x20 => "matte white",
        0x21 => "matte clear", 0x22 => "matte silver", 0x23 => "satin gold", 0x24 => "satin silver",
        0x30 => "blue (D)", 0x31 => "red (D)", 0x40 => "fluorescent orange", 0x41 => "fluorescent yellow",
        0x50 => "berry pink", 0x51 => "light gray", 0x52 => "lime green", 0x60 => "yellow", 0x61 => "pink",
        0x62 => "blue", 0x70 => "white heat-shrink", 0x90 => "white flex", 0x91 => "yellow flex",
        0xF0 => "cleaning tape", 0xF1 => "stencil", 0xFF => "incompatible", var c => $"color code {c:X2}",
    };

    public string TextColor => Raw[25] switch
    {
        0x00 => "none", 0x01 => "white", 0x02 => "other", 0x04 => "red", 0x05 => "blue", 0x08 => "black",
        0x0A => "gold", 0x62 => "blue", 0xF0 => "cleaning", 0xF1 => "stencil", 0xFF => "incompatible",
        var c => $"color code {c:X2}",
    };

    public bool HasError => Error1 != 0 || Error2 != 0;
    public bool IsPrintCompleted => StatusType == 0x01;
    public bool IsErrorReport => StatusType == 0x02;

    static readonly (int bit, string text)[] Err1 =
    [
        (0x01, "No tape"), (0x02, "End of tape"), (0x04, "Cutter jam"), (0x08, "Weak batteries"),
        (0x10, "Printer in use"), (0x20, "Printer turned off"), (0x40, "High-voltage adapter"), (0x80, "Fan error"),
    ];
    static readonly (int bit, string text)[] Err2 =
    [
        (0x01, "Replace tape"), (0x02, "Expansion buffer full"), (0x04, "Transfer error"), (0x08, "Buffer full"),
        (0x10, "Cover open"), (0x20, "Overheating"), (0x40, "Black mark not detected"), (0x80, "System error"),
    ];

    public IEnumerable<string> Errors =>
        Err1.Where(e => (Error1 & e.bit) != 0).Select(e => e.text)
            .Concat(Err2.Where(e => (Error2 & e.bit) != 0).Select(e => e.text));

    public override string ToString() =>
        HasError ? $"{TapeWidthMm} mm tape, error: {string.Join(", ", Errors)}"
                 : TapeWidthMm == 0 ? "Ready, no tape detected" : $"Ready, {PrinterModel.TapeName(TapeWidthMm)} tape";
}
