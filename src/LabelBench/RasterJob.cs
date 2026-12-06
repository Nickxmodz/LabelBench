using System.Drawing;

namespace LabelBench;

/// <summary>
/// Builds a Brother P-touch raster print job. A raster line is <see cref="PrinterModel.LineBytes"/> bytes (128 dots,
/// or 560 on the 36 mm models); a tape's printable dots start at HeadOffset + the tape's pin offset.
/// </summary>
public static class RasterJob
{
    // PT-N25BT tape layout, measured on a real printer with a zero printer margin (ESC i d 0):
    public const int LeadInDots = 90;          // blank before the content: tape left between cutter and head (~12.7 mm)
    public const int CutAtContentEndDots = 56; // trailing blank lines that put the cut exactly at the content's end
    public const int MinJobDots = 250;         // shorter jobs get padded by the printer at the START (~35 mm)

    static int ExtraPad(int contentDots) => Math.Max(0, (MinJobDots - contentDots - CutAtContentEndDots - LeadInDots + 1) / 2);

    /// <summary>Blank the printer adds around the content: measured on the PT-N25BT, Brother's margin elsewhere.</summary>
    public static int EndsDots(PrinterModel m) => m.IsN25 ? 2 * LeadInDots : 2 * m.MarginDots;

    /// <summary>Approximate length of the finished (cut) label in dots.</summary>
    public static int CutLabelDots(PrinterModel m, int contentDots) =>
        m.IsN25 ? contentDots + 2 * (LeadInDots + ExtraPad(contentDots)) : contentDots + EndsDots(m);

    /// <summary>
    /// Converts a label image into raster lines. The image's X axis runs along the tape; its height must equal
    /// the printable dots for the tape. Dark pixels print.
    /// </summary>
    public static List<byte[]> ToLines(Bitmap image, PrinterModel m, int tapeMm)
    {
        var area = m.Area(tapeMm);
        if (image.Height != area.Dots) throw new ArgumentException($"Image height must be {area.Dots} for {PrinterModel.TapeName(tapeMm)} tape");
        // PT-N25BT: centre the content. The start always has LeadInDots of blank, so leave the same after the
        // content; short labels get extra blank split over both ends, so the printer never pads only the start.
        int extra = m.IsN25 ? ExtraPad(image.Width) : 0;
        var lines = new List<byte[]>();
        for (int i = 0; i < extra; i++) lines.Add(new byte[m.LineBytes]);
        for (int x = 0; x < image.Width; x++)
        {
            var line = new byte[m.LineBytes];
            for (int y = 0; y < area.Dots; y++)
            {
                var c = image.GetPixel(x, y);
                if (c.A > 127 && (c.R + c.G + c.B) / 3 < 128)
                {
                    int pin = m.HeadOffset + area.Offset + y;
                    line[pin / 8] |= (byte)(0x80 >> (pin % 8));
                }
            }
            lines.Add(line);
        }
        if (m.IsN25)
            for (int i = 0; i < CutAtContentEndDots + LeadInDots + extra; i++) lines.Add(new byte[m.LineBytes]);
        return lines;
    }

    /// <summary>
    /// A print job of one or more pages. On models with an automatic cutter each page is cut off;
    /// on the others the pages come out as one strip.
    /// </summary>
    public static byte[] Build(IReadOnlyList<IReadOnlyList<byte[]>> pages, PrinterModel m, int tapeMm)
    {
        var job = new List<byte>();
        job.AddRange(new byte[m.HeadPins > 128 ? 400 : 100]);   // invalidate
        job.AddRange([0x1B, 0x40]);                       // ESC @  initialize
        job.AddRange([0x1B, 0x69, 0x61, 0x01]);           // ESC i a 01  raster mode
        job.AddRange([0x1B, 0x69, 0x21, 0x00]);           // ESC i ! 00  automatic status notifications ON (the PT-N25BT reports a transfer error without it)
        int margin = m.IsN25 ? 0 : m.MarginDots;          // PT-N25BT: 0 works and wastes least (Brother uses 28)
        for (int p = 0; p < pages.Count; p++)
        {
            var lines = pages[p];
            int n = lines.Count;
            byte page = (byte)(pages.Count == 1 || p == 0 ? 0 : p == pages.Count - 1 ? 2 : 1);
            job.AddRange([0x1B, 0x69, 0x7A, 0x84, 0x00, (byte)tapeMm, 0x00,   // ESC i z  print info: width valid + recover
                          (byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24), page, 0x00]);
            job.AddRange([0x1B, 0x69, 0x4B, 0x08]);           // ESC i K  no chain printing: feed and cut after the last label
            job.AddRange([0x1B, 0x69, 0x4D, (byte)(m.AutoCut ? 0x40 : 0x00)]);   // ESC i M  auto cut on/off
            if (m.AutoCut) job.AddRange([0x1B, 0x69, 0x41, 0x01]);             // ESC i A 1  cut after every label
            job.AddRange([0x1B, 0x69, 0x64, (byte)margin, (byte)(margin >> 8)]);   // ESC i d  margin
            job.AddRange([0x4D, 0x02]);                       // M 02  TIFF (PackBits) compression
            foreach (var line in lines)
            {
                var packed = PackBits(line);
                job.AddRange([0x47, (byte)packed.Count, (byte)(packed.Count >> 8)]);  // G n1 n2 data
                job.AddRange(packed);
            }
            job.Add(p == pages.Count - 1 ? (byte)0x1A : (byte)0x0C);   // last page: print with feed; others: print
        }
        return job.ToArray();
    }

    static List<byte> PackBits(byte[] d)
    {
        var o = new List<byte>(d.Length + 2);
        int i = 0;
        while (i < d.Length)
        {
            int run = 1;
            while (i + run < d.Length && run < 128 && d[i + run] == d[i]) run++;
            if (run >= 2) { o.Add((byte)(257 - run)); o.Add(d[i]); i += run; continue; }
            int start = i++;
            while (i < d.Length && i - start < 128 && !(i + 1 < d.Length && d[i] == d[i + 1])) i++;
            o.Add((byte)(i - start - 1));
            for (int k = start; k < i; k++) o.Add(d[k]);
        }
        return o;
    }
}
