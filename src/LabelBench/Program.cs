using System.Globalization;
using System.Runtime.InteropServices;

namespace LabelBench;

static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0 || Settings.IsLabelFile(args[0]) && File.Exists(args[0]))
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm(args.FirstOrDefault()));
            return 0;
        }

        // Command-line mode. Writes to the console the exe was started from.
        AttachConsole(-1);
        Console.WriteLine();
        try { return RunCli(args).GetAwaiter().GetResult(); }
        catch (Exception ex) { Console.Error.WriteLine($"Error: {ex.Message}"); return 1; }
    }

    static async Task<int> RunCli(string[] args)
    {
        var settings = Settings.Load();
        string? Opt(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
        bool Has(string name) => args.Contains(name);
        int Int(string name, int def) => int.TryParse(Opt(name), out var v) ? v : def;
        void Log(string s) => Console.WriteLine(s);

        // A label from the command line: start from a saved label file (--label) or defaults, then apply options.
        LabelOptions BuildLabel()
        {
            var l = Opt("--label") is string file ? Settings.LoadLabel(file) : new LabelOptions { FontFamily = settings.Label.FontFamily, TapeMm = settings.Label.TapeMm };
            if (args.Length >= 2 && !args[1].StartsWith("--")) l = l with { Text = args[1].Replace("\\n", "\n") };
            return l with
            {
                FontFamily = Opt("--font") ?? l.FontFamily,
                FontPx = float.TryParse(Opt("--size"), CultureInfo.InvariantCulture, out var px) ? px : l.FontPx,
                Bold = !Has("--regular") && l.Bold,
                Italic = l.Italic || Has("--italic"),
                Underline = l.Underline || Has("--underline"),
                Strikeout = l.Strikeout || Has("--strike"),
                Outline = l.Outline || Has("--outline"),
                Invert = l.Invert || Has("--invert"),
                Align = Enum.TryParse<TextAlign>(Opt("--align"), true, out var a) ? a : l.Align,
                Frame = Enum.TryParse<FrameStyle>(Opt("--frame"), true, out var f) ? f : l.Frame,
                Symbol = Opt("--symbol") ?? l.Symbol,
                Code = Opt("--qr") != null ? CodeKind.QR : Opt("--barcode") != null ? CodeKind.Code128 : l.Code,
                CodeData = Opt("--qr") ?? Opt("--barcode") ?? l.CodeData,
                ImagePath = Opt("--image") is string img ? Path.GetFullPath(img) : l.ImagePath,
                ImageDither = !Has("--sharp") && l.ImageDither,
                LengthMm = double.TryParse(Opt("--length"), CultureInfo.InvariantCulture, out var len) ? len : l.LengthMm,
                TapeMm = Int("--tape", l.TapeMm),
                EachLine = l.EachLine || Has("--each-line"),
                Copies = Int("--copies", l.Copies),
                NumberFrom = Int("--number-from", l.NumberFrom),
                NumberCount = Int("--number", l.NumberCount),
            };
        }

        if (Opt("--image") is string imgFile && !File.Exists(imgFile)) throw new FileNotFoundException($"Picture not found: {imgFile}");

        switch (args[0].ToLowerInvariant())
        {
            case "status":
            case "info":
                Console.WriteLine(await PrintService.InfoAsync(settings, Log));
                return 0;

            case "autooff" when args.Length >= 2 && int.TryParse(args[1], out var minutes) && minutes is >= 1 and <= 255:
                await PrintService.SetAutoOffAsync(settings, minutes, Log);
                Console.WriteLine($"Printer will turn off after {minutes} min idle.");
                return 0;

            case "print":
                await PrintService.PrintAsync(settings, LabelRenderer.Expand(BuildLabel()), Log);
                return 0;

            case "preview":
            {
                var model = Opt("--model") is string mn ? PrinterModels.ByName(mn) : settings.Model;
                var labels = LabelRenderer.Expand(BuildLabel());
                using var img = LabelRenderer.RenderStrip(labels, model);
                string file = Opt("--out") ?? "label.png";
                img.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"{model.Name}: {labels.Count} label(s), {model.DotsToMm(img.Width):F1} mm of print; saved {Path.GetFullPath(file)}");
                return 0;
            }

            case "save" when Opt("--out") is string outFile:
                Settings.SaveLabel(outFile, BuildLabel());
                Console.WriteLine($"Saved {Path.GetFullPath(outFile)}");
                return 0;

            case "raw" when args.Length >= 2:   // diagnostics: send hex bytes, print what comes back
            {
                var bytes = Convert.FromHexString(string.Concat(args.Skip(1)).Replace(" ", ""));
                await using var printer = await PrintService.OpenAsync(settings, Log);
                foreach (var r in await printer.QueryAsync(bytes, 3000)) Console.WriteLine(BitConverter.ToString(r));
                return 0;
            }

            case "scan":   // lists printers without connecting (doesn't reset a printer's idle timer)
            {
                Console.WriteLine("Searching (about 10 seconds)...");
                var found = await PrintService.FindAllAsync(unpaired: !Has("--paired"));
                foreach (var f in found) Console.WriteLine($"  {f}{(f.Id == settings.PrinterId ? "  <- saved" : "")}");
                if (found.Count == 0) Console.WriteLine("No printers found. Bluetooth LE printers that are off or connected to a phone don't show up.");
                return found.Count == 0 ? 2 : 0;
            }

            case "use" when args.Length >= 2:   // pick a printer by (part of) its name, from "scan"
            {
                var found = await PrintService.FindAllAsync(unpaired: true);
                var pick = found.FirstOrDefault(f => f.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase))
                           ?? throw new InvalidOperationException($"No printer named like \"{args[1]}\" found.");
                settings.PrinterId = pick.Id;
                await using (var printer = await PrintService.OpenAsync(settings, Log))
                    Console.WriteLine($"Using {printer.ModelName} ({printer.Name}).");
                return 0;
            }

            case "version" or "--version" or "-v":
                Console.WriteLine($"{AppInfo.Title}  {AppInfo.Website}");
                return 0;

            case "models":
                foreach (var m in PrinterModels.All)
                    Console.WriteLine($"  {m.Name,-11} {string.Join("/", m.Tapes.Keys.Select(PrinterModel.TapeName)),-32} {(m.AutoCut ? "auto cut" : "manual cut"),-11} {(m.Tested ? "tested" : "untested")}");
                return 0;

            case "forget":
                settings.PrinterId = "";
                settings.Save();
                Console.WriteLine("Forgot the saved printer; it will be searched for next time.");
                return 0;

            default:
                Console.WriteLine($$"""
                    {{AppInfo.Title}} - print labels on Brother P-touch Bluetooth printers (not affiliated with Brother)

                      LabelBench                            open the label window
                      LabelBench file.labelbench            open a saved label in the window
                      LabelBench print "text" [options]     print (use \n for a new line)
                      LabelBench preview "text" [options] --out file.png
                      LabelBench save "text" [options] --out file.labelbench
                      LabelBench info                       printer, batteries, tape and settings
                      LabelBench autooff N                  PT-N25BT: turn off after N minutes idle (1-255)
                      LabelBench scan [--paired]            list printers nearby
                      LabelBench use NAME                   use the printer whose name contains NAME
                      LabelBench forget                     forget the saved printer
                      LabelBench models                     supported models

                    Options
                      --label file.labelbench  start from a saved label
                      --font "Name"  --size N (dots; default fits the tape)  --regular  --italic
                      --underline  --strike  --outline  --invert  --align left|center|right
                      --frame none|box|rounded|double|brackets
                      --symbol "★"           symbol before the text
                      --image file.png [--sharp]       picture before the text (--sharp: no dithering, for logos)
                      --qr "data" | --barcode "data"   QR code or Code 128 after the text
                      --length MM            fixed label length
                      --tape 6|9|12|18|24|36  (the loaded tape is used when printing)
                      --model PT-P710BT      preview for a model other than the saved printer's
                      --each-line            every line is its own label, all in one strip
                      --copies N             repeat each label N times
                      --number N [--number-from S]     N labels numbered S, S+1... ({n} or {n:000} in the
                                             text places the number; {date} and {time} insert today's date/time)
                    """);
                return args[0] is "help" or "--help" or "-h" or "/?" ? 0 : 1;
        }
    }
}
