using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LabelBench;

[JsonConverter(typeof(JsonStringEnumConverter))] public enum TextAlign { Left, Center, Right }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum FrameStyle { None, Box, Rounded, Double, Brackets }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum CodeKind { None, QR, Code128 }

/// <summary>A label design. Saved as JSON (.labelbench files and the last design in settings).</summary>
public sealed record LabelOptions
{
    public string Text { get; init; } = "Hello";
    public string FontFamily { get; init; } = "Segoe UI";
    public float FontPx { get; init; }              // 0 = fit the tape
    public bool Bold { get; init; } = true;
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikeout { get; init; }
    public bool Outline { get; init; }              // hollow letters
    public bool Invert { get; init; }               // white on black
    public TextAlign Align { get; init; } = TextAlign.Center;
    public FrameStyle Frame { get; init; }
    public string Symbol { get; init; } = "";       // symbol(s) drawn before the text
    public CodeKind Code { get; init; }
    public string CodeData { get; init; } = "";
    public string ImagePath { get; init; } = "";    // picture drawn before the text
    public bool ImageDither { get; init; } = true;  // dither photos; off = sharp threshold for logos
    public double LengthMm { get; init; }           // 0 = as short as the content allows
    public int TapeMm { get; init; } = 12;

    // Batch options
    public bool EachLine { get; init; }             // every text line is its own label
    public int Copies { get; init; } = 1;
    public int NumberCount { get; init; }           // 0 = no numbering; otherwise labels numbered NumberFrom..
    public int NumberFrom { get; init; } = 1;
}

/// <summary>Renders label designs to images: X along the tape, height = printable dots. Dark pixels print.</summary>
public static class LabelRenderer
{
    public const string SymbolFont = "Segoe UI Symbol";
    /// <summary>Renders one label for a printer model: height = the model's printable dots for the tape.</summary>
    public static Bitmap Render(LabelOptions o, PrinterModel m)
    {
        int dots = m.Area(o.TapeMm).Dots;
        int gap = m.MmToDots(1.5);   // between picture, symbol, text and code
        int frameW = o.Frame switch { FrameStyle.None => 0, FrameStyle.Double => 4, _ => 2 };
        int inset = o.Frame == FrameStyle.None ? 0 : frameW + 2;
        int inner = dots - 2 * inset;

        var parts = new List<Bitmap>();
        try
        {
            if (o.ImagePath.Length > 0 && File.Exists(o.ImagePath)) parts.Add(RenderImage(o.ImagePath, inner, o.ImageDither));
            bool hasSymbol = o.Symbol.Trim().Length > 0;
            TextPart? text = o.Text.Trim().Length > 0 || parts.Count == 0 && !hasSymbol && o.Code == CodeKind.None
                ? RenderText(o.Text, o.FontFamily, Style(o), o.FontPx, inner, o.Align, o.Outline) : null;
            if (hasSymbol) parts.Add(RenderSymbols(o.Symbol.Trim(), inner, text));
            if (text != null) parts.Add(text.Image);
            if (o.Code != CodeKind.None && o.CodeData.Length > 0) parts.Add(RenderCode(o.Code, o.CodeData, inner));

            int pad = o.Frame != FrameStyle.None ? inset + 3 : o.Invert ? m.MmToDots(1.5) : 1;
            int content = parts.Sum(p => p.Width) + gap * (parts.Count - 1);
            int width = content + 2 * pad;
            if (o.LengthMm > 0) width = Math.Max(width, m.MmToDots(o.LengthMm) - RasterJob.EndsDots(m));

            var bmp = new Bitmap(width, dots);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            int x = o.Align switch
            {
                TextAlign.Left => pad,
                TextAlign.Right => width - pad - content,
                _ => (width - content) / 2,
            };
            foreach (var p in parts)
            {
                g.DrawImageUnscaled(p, x, inset + (inner - p.Height) / 2);
                x += p.Width + gap;
            }
            DrawFrame(g, o.Frame, width, dots, frameW);
            if (o.Invert) InvertImage(bmp);
            return bmp;
        }
        finally { foreach (var p in parts) p.Dispose(); }
    }

    static FontStyle Style(LabelOptions o) =>
        (o.Bold ? FontStyle.Bold : 0) | (o.Italic ? FontStyle.Italic : 0) |
        (o.Underline ? FontStyle.Underline : 0) | (o.Strikeout ? FontStyle.Strikeout : 0);

    /// <summary>Rendered text and where its capital letters sit (top of the first line to the baseline of the last).</summary>
    sealed record TextPart(Bitmap Image, float CapTop, float CapBottom, bool SingleLine);

    static TextPart RenderText(string text, string family, FontStyle style, float px, int height, TextAlign align, bool outline)
    {
        text = text.Replace("\r\n", "\n");
        if (!IsStyleAvailable(family, style)) style &= ~(FontStyle.Bold | FontStyle.Italic);
        if (px <= 0) px = FitFontPx(text, family, style, height * 0.92f);
        using var font = new Font(family, px, style, GraphicsUnit.Pixel);
        var size = Measure(text, font);
        var lines = text.Split('\n');
        float lineH = size.Height / lines.Length;
        float top = (height - size.Height) / 2;
        var (capTopInLine, baselineInLine) = CapMetrics(font);
        float capH = baselineInLine - capTopInLine;
        float CapTop(int line) => top + line * lineH + capTopInLine;
        float Baseline(int line) => top + line * lineH + baselineInLine;

        Bitmap bmp;
        if (!lines.Any(l => SplitEmoji(l).Any(r => r.Emoji)))
        {
            // Plain text: one DrawString for the whole block (unchanged from earlier versions).
            int width = Math.Max(1, (int)Math.Ceiling(size.Width) + 2);
            bmp = new Bitmap(width, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            using var fmt = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = align switch { TextAlign.Left => StringAlignment.Near, TextAlign.Right => StringAlignment.Far, _ => StringAlignment.Center },
            };
            fmt.FormatFlags = (fmt.FormatFlags & ~StringFormatFlags.LineLimit) | StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
            var rect = new RectangleF(1, top, width - 2, size.Height + px);
            if (outline)
            {
                using var path = new GraphicsPath();
                path.AddString(text, font.FontFamily, (int)style, font.Size, rect, fmt);
                using var pen = new Pen(Color.Black, Math.Max(1f, px / 24f));
                g.DrawPath(pen, path);
            }
            else g.DrawString(text, font, Brushes.Black, rect, fmt);
        }
        else
        {
            // Text with emoji: laid out run by run; each emoji is a solid shape about as tall as the capitals.
            int emojiH = Math.Max(4, (int)Math.Round(capH * 1.1));
            int gap = (int)Math.Round(px * 0.06);
            using var fmt = new StringFormat(StringFormat.GenericTypographic);
            fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
            using var measure = new Bitmap(1, 1);
            using var mg = Graphics.FromImage(measure);
            var layout = lines.Select(l => SplitEmoji(l).Select(r => r.Emoji
                ? (Text: r.Text, Image: RenderGlyphs(r.Text, emojiH), Width: 0f)
                : (Text: r.Text, Image: (Bitmap?)null, Width: mg.MeasureString(r.Text, font, int.MaxValue, fmt).Width)).ToList()).ToList();
            for (int i = 0; i < layout.Count; i++)
                for (int k = 0; k < layout[i].Count; k++)
                    if (layout[i][k].Image is Bitmap im) layout[i][k] = layout[i][k] with { Width = im.Width + 2 * gap };
            var widths = layout.Select(l => l.Sum(r => r.Width)).ToList();
            int width = Math.Max(1, (int)Math.Ceiling(widths.DefaultIfEmpty(0).Max()) + 2);
            bmp = new Bitmap(width, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            using var pen = new Pen(Color.Black, Math.Max(1f, px / 24f));
            for (int i = 0; i < layout.Count; i++)
            {
                float x = align switch { TextAlign.Left => 1, TextAlign.Right => width - 1 - widths[i], _ => (width - widths[i]) / 2 };
                float lineTop = top + i * lineH;
                foreach (var run in layout[i])
                {
                    if (run.Image is Bitmap im)
                    {
                        g.DrawImageUnscaled(im, (int)Math.Round(x + gap), (int)Math.Round((CapTop(i) + Baseline(i)) / 2 - im.Height / 2f));
                        im.Dispose();
                    }
                    else if (outline)
                    {
                        using var path = new GraphicsPath();
                        path.AddString(run.Text, font.FontFamily, (int)style, font.Size, new PointF(x, lineTop), fmt);
                        g.DrawPath(pen, path);
                    }
                    else g.DrawString(run.Text, font, Brushes.Black, x, lineTop, fmt);
                    x += run.Width;
                }
            }
        }
        return new TextPart(bmp, CapTop(0), Baseline(lines.Length - 1), lines.Length == 1);
    }

    /// <summary>Top of a capital H and its baseline, measured from the top of a line drawn with this font.</summary>
    static (float CapTop, float Baseline) CapMetrics(Font font)
    {
        int size = (int)Math.Ceiling(font.GetHeight()) + 4;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            g.DrawString("H", font, Brushes.Black, 1, 0, StringFormat.GenericTypographic);
        }
        int y0 = -1, y1 = -1;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (bmp.GetPixel(x, y).R < 128) { if (y0 < 0) y0 = y; y1 = y; break; }
        if (y0 < 0) return (font.Size * 0.2f, font.Size * 0.9f);   // font without an H: a reasonable guess
        return (y0, y1 + 1);
    }

    /// <summary>Splits a line into runs of ordinary text and emoji/pictographs (with their joiners and variation selectors).</summary>
    static List<(string Text, bool Emoji)> SplitEmoji(string line)
    {
        static bool IsPictograph(System.Text.Rune r) => r.Value is >= 0x1F000 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF or >= 0x2B00 and <= 0x2BFF or >= 0x2300 and <= 0x23FF;
        static bool IsJoiner(System.Text.Rune r) => r.Value is 0xFE0E or 0xFE0F or 0x200D or >= 0x1F3FB and <= 0x1F3FF or 0x20E3;
        var runs = new List<(string, bool)>();
        var cur = new System.Text.StringBuilder();
        bool curEmoji = false, joinNext = false;
        foreach (var rune in line.EnumerateRunes())
        {
            bool emoji = IsPictograph(rune) || curEmoji && (IsJoiner(rune) || joinNext);
            if (cur.Length > 0 && emoji != curEmoji) { runs.Add((cur.ToString(), curEmoji)); cur.Clear(); }
            curEmoji = emoji;
            joinNext = rune.Value == 0x200D;
            cur.Append(rune.ToString());
        }
        if (cur.Length > 0) runs.Add((cur.ToString(), curEmoji));
        return runs;
    }

    /// <summary>
    /// The symbol part before the text: about as tall as the capital letters (a little more for one line) and centred
    /// on them; without text, 90% of the tape height.
    /// </summary>
    static Bitmap RenderSymbols(string symbols, int height, TextPart? text)
    {
        int target = (int)(height * 0.9);
        float centre = height / 2f;
        if (text != null)
        {
            float caps = text.CapBottom - text.CapTop;
            target = Math.Min(target, (int)Math.Round(caps * (text.SingleLine ? 1.15 : 1)));
            centre = (text.CapTop + text.CapBottom) / 2;
        }
        using var glyphs = RenderGlyphs(symbols, Math.Max(4, target));
        var bmp = new Bitmap(glyphs.Width, height);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.DrawImageUnscaled(glyphs, 0, (int)Math.Round(centre - glyphs.Height / 2f));
        return bmp;
    }

    /// <summary>
    /// Draws symbols with GDI, which (unlike GDI+) handles emoji beyond U+FFFF and falls back to Segoe UI Emoji,
    /// drawing it as a single-colour outline. Cropped to the ink and scaled to fit the height.
    /// </summary>
    static Bitmap RenderGlyphs(string symbols, int target)
    {
        const int big = 160;
        using var font = new Font(SymbolFont, big * 0.7f, GraphicsUnit.Pixel);
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        var size = TextRenderer.MeasureText(symbols, font, Size.Empty, flags);
        using var canvas = new Bitmap(Math.Max(1, size.Width + 20), big + 40);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.White);
            TextRenderer.DrawText(g, symbols, font, new Point(10, 20), Color.Black, Color.White, flags);
        }
        // Crop to the ink.
        int x0 = canvas.Width, y0 = canvas.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < canvas.Height; y++)
            for (int x = 0; x < canvas.Width; x++)
            {
                var c = canvas.GetPixel(x, y);
                if (c.R + c.G + c.B < 384) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            }
        if (x1 < 0) return new Bitmap(1, target);
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        double k = (double)target / h;
        var bmp = new Bitmap(Math.Max(1, (int)Math.Round(w * k)), target);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(canvas, new Rectangle(0, 0, bmp.Width, target), new Rectangle(x0, y0, w, h), GraphicsUnit.Pixel);
        }
        // GDI's ClearType and the scaling leave coloured and grey edges; make it pure black and white, with the same
        // cut-off the print job uses, so the preview shows exactly what prints.
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                bmp.SetPixel(x, y, (c.R + c.G + c.B) / 3 < 128 ? Color.Black : Color.White);
            }
        return bmp;
    }

    static bool IsStyleAvailable(string family, FontStyle style)
    {
        try { using var f = new FontFamily(family); return f.IsStyleAvailable(style & (FontStyle.Bold | FontStyle.Italic)); }
        catch (ArgumentException) { return false; }
    }

    static Bitmap RenderCode(CodeKind kind, string data, int height)
    {
        if (kind == CodeKind.QR)
        {
            var q = QrCode.Encode(data);
            int n = q.GetLength(0), scale = Math.Max(1, height / n), quiet = 2 * scale;
            var bmp = new Bitmap(n * scale + 2 * quiet, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            int top = (height - n * scale) / 2;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    if (q[y, x]) g.FillRectangle(Brushes.Black, quiet + x * scale, top + y * scale, scale, scale);
            return bmp;
        }
        else
        {
            var bars = Code128.Encode(data);
            const int module = 2, quiet = 10 * module;
            var bmp = new Bitmap(bars.Length * module + 2 * quiet, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            for (int i = 0; i < bars.Length; i++)
                if (bars[i]) g.FillRectangle(Brushes.Black, quiet + i * module, 0, module, height);
            return bmp;
        }
    }

    /// <summary>Scales a picture to the label height and converts it to black and white.</summary>
    static Bitmap RenderImage(string path, int height, bool dither)
    {
        using var src = new Bitmap(path);
        int width = Math.Max(1, (int)Math.Round(src.Width * (double)height / src.Height));
        using var scaled = new Bitmap(width, height);
        using (var g = Graphics.FromImage(scaled))
        {
            g.Clear(Color.White);   // transparent areas print as blank
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, width, height);
        }
        var lum = new float[width, height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var c = scaled.GetPixel(x, y);
                lum[x, y] = 0.299f * c.R + 0.587f * c.G + 0.114f * c.B;
            }
        var bmp = new Bitmap(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float old = lum[x, y], v = old < 128 ? 0 : 255, err = old - v;
                bmp.SetPixel(x, y, v == 0 ? Color.Black : Color.White);
                if (!dither) continue;
                // Floyd-Steinberg error diffusion.
                if (x + 1 < width) lum[x + 1, y] += err * 7 / 16;
                if (y + 1 < height)
                {
                    if (x > 0) lum[x - 1, y + 1] += err * 3 / 16;
                    lum[x, y + 1] += err * 5 / 16;
                    if (x + 1 < width) lum[x + 1, y + 1] += err * 1 / 16;
                }
            }
        return bmp;
    }

    static void DrawFrame(Graphics g, FrameStyle frame, int width, int height, int w)
    {
        if (frame == FrameStyle.None) return;
        g.SmoothingMode = SmoothingMode.None;
        var b = Brushes.Black;
        switch (frame)
        {
            case FrameStyle.Box:
                g.FillRectangle(b, 0, 0, width, w); g.FillRectangle(b, 0, height - w, width, w);
                g.FillRectangle(b, 0, 0, w, height); g.FillRectangle(b, width - w, 0, w, height);
                break;
            case FrameStyle.Double:
                foreach (int o in new[] { 0, 2 })
                {
                    g.FillRectangle(b, o, o, width - 2 * o, 1); g.FillRectangle(b, o, height - 1 - o, width - 2 * o, 1);
                    g.FillRectangle(b, o, o, 1, height - 2 * o); g.FillRectangle(b, width - 1 - o, o, 1, height - 2 * o);
                }
                break;
            case FrameStyle.Rounded:
            {
                int r = height / 3;
                using var path = new GraphicsPath();
                path.AddArc(w / 2f, w / 2f, r * 2, r * 2, 180, 90);
                path.AddArc(width - w / 2f - r * 2 - 1, w / 2f, r * 2, r * 2, 270, 90);
                path.AddArc(width - w / 2f - r * 2 - 1, height - w / 2f - r * 2 - 1, r * 2, r * 2, 0, 90);
                path.AddArc(w / 2f, height - w / 2f - r * 2 - 1, r * 2, r * 2, 90, 90);
                path.CloseFigure();
                using var pen = new Pen(Color.Black, w);
                g.DrawPath(pen, path);
                break;
            }
            case FrameStyle.Brackets:
            {
                int arm = Math.Min(width / 4, height / 3);
                foreach (int x in new[] { 0, width - w }) g.FillRectangle(b, x, 0, w, height);
                foreach (int y in new[] { 0, height - w })
                {
                    g.FillRectangle(b, 0, y, arm, w);
                    g.FillRectangle(b, width - arm, y, arm, w);
                }
                break;
            }
        }
    }

    static void InvertImage(Bitmap bmp)
    {
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                bool dark = (c.R + c.G + c.B) / 3 < 128;
                bmp.SetPixel(x, y, dark ? Color.White : Color.Black);
            }
    }

    /// <summary>
    /// Renders several labels as one strip, separated by dashed cut marks, so only the first label pays the
    /// printer's blank lead-in. Cut between labels with scissors.
    /// </summary>
    public static Bitmap RenderStrip(IReadOnlyList<LabelOptions> labels, PrinterModel m)
    {
        if (labels.Count == 1) return Render(labels[0], m);
        var parts = labels.Select(l => Render(l, m)).ToList();
        int gap = m.MmToDots(2);   // blank on each side of a cut mark
        int dots = parts[0].Height;
        int width = parts.Sum(p => p.Width) + (parts.Count - 1) * (gap * 2 + 1);
        var strip = new Bitmap(width, dots);
        using var g = Graphics.FromImage(strip);
        g.Clear(Color.White);
        int x = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            g.DrawImageUnscaled(parts[i], x, 0);
            x += parts[i].Width;
            if (i < parts.Count - 1)
            {
                x += gap;
                for (int y = 0; y < dots; y += 6) g.FillRectangle(Brushes.Black, x, y, 1, 3);   // dashed cut mark
                x += 1 + gap;
            }
            parts[i].Dispose();
        }
        return strip;
    }

    /// <summary>
    /// Expands a design into the labels to print: one per line if requested, numbered if requested, each repeated
    /// for copies. Fills in {n} (or {n:000} for leading zeros), {date}, {date:format} and {time}.
    /// </summary>
    public static List<LabelOptions> Expand(LabelOptions o)
    {
        var texts = o.EachLine
            ? o.Text.Replace("\r\n", "\n").Split('\n').Where(t => t.Trim().Length > 0).ToList()
            : [o.Text];
        if (texts.Count == 0) texts.Add(" ");
        var labels = new List<LabelOptions>();
        foreach (var t in texts)
        {
            if (o.NumberCount > 0)
            {
                bool hasPlaceholder = NumberToken.IsMatch(t) || NumberToken.IsMatch(o.CodeData);
                for (int k = 0; k < o.NumberCount; k++)
                {
                    int n = o.NumberFrom + k;
                    labels.Add(o with
                    {
                        Text = Fill(hasPlaceholder ? t : $"{t} {{n}}", n),
                        CodeData = Fill(o.CodeData, n),
                    });
                }
            }
            else labels.Add(o with { Text = Fill(t, null), CodeData = Fill(o.CodeData, null) });
        }
        return labels.SelectMany(l => Enumerable.Repeat(l, Math.Max(1, o.Copies))).ToList();
    }

    static readonly Regex NumberToken = new(@"\{n(?::(0+))?\}");
    static readonly Regex DateToken = new(@"\{(date|time)(?::([^}]+))?\}");

    static string Fill(string s, int? n)
    {
        if (n is int v) s = NumberToken.Replace(s, m => v.ToString(new string('0', Math.Max(1, m.Groups[1].Length))));
        return DateToken.Replace(s, m =>
        {
            var now = DateTime.Now;
            string fmt = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value == "date" ? "d" : "t";
            try { return now.ToString(fmt); } catch (FormatException) { return m.Value; }
        });
    }

    static SizeF Measure(string text, Font font)
    {
        using var tmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(tmp);
        using var fmt = new StringFormat(StringFormat.GenericTypographic);
        var s = g.MeasureString(text, font, int.MaxValue, fmt);
        return new SizeF(s.Width, font.GetHeight(g) * Math.Max(1, text.Split('\n').Length));
    }

    static float FitFontPx(string text, string family, FontStyle style, float maxHeight)
    {
        float lo = 4, hi = Math.Max(200, maxHeight * 2);   // 36 mm tape at 360 dpi is 454 dots high
        for (int i = 0; i < 20; i++)
        {
            float mid = (lo + hi) / 2;
            using var f = new Font(family, mid, style, GraphicsUnit.Pixel);
            if (Measure(text, f).Height <= maxHeight) lo = mid; else hi = mid;
        }
        return lo;
    }
}
