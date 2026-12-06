namespace LabelBench;

/// <summary>Shared find → connect → check → print flow used by the window and the command line.</summary>
public static class PrintService
{
    /// <summary>Printers nearby: Bluetooth LE ones that are advertising, paired classic ones, and (optionally) unpaired ones.</summary>
    public static async Task<List<FoundPrinter>> FindAllAsync(bool unpaired, CancellationToken ct = default)
    {
        var ble = BleLink.ScanAsync(TimeSpan.FromSeconds(6), firstOnly: false, ct);
        var paired = RfcommLink.PairedAsync();
        var fresh = unpaired ? RfcommLink.DiscoverAsync(TimeSpan.FromSeconds(10), ct) : Task.FromResult(new List<FoundPrinter>());
        await Task.WhenAll(ble, paired, fresh);
        return [.. ble.Result, .. paired.Result, .. fresh.Result.Where(f => paired.Result.All(p => p.Name != f.Name))];
    }

    public static async Task<LabelPrinter> OpenAsync(Settings settings, Action<string> log, CancellationToken ct = default)
    {
        if (settings.PrinterId.Length > 0)
        {
            try { return Remember(settings, await LabelPrinter.OpenAsync(settings.PrinterId, log, ct)); }
            catch (InvalidOperationException) when (!ct.IsCancellationRequested)
            {
                // Saved printer may be gone or replaced: forget it, so the next try searches.
                settings.PrinterId = "";
                settings.Save();
                throw;
            }
        }

        log("Looking for a printer (make sure it's on)...");
        var paired = RfcommLink.PairedAsync();
        var ble = await BleLink.ScanAsync(TimeSpan.FromSeconds(10), firstOnly: true, ct);
        var candidates = ble.Concat(await paired).ToList();
        if (candidates.Count == 0)
        {
            log("Searching for Bluetooth printers that aren't paired yet...");
            candidates = await RfcommLink.DiscoverAsync(TimeSpan.FromSeconds(12), ct);
        }
        if (candidates.Count == 0)
            throw new InvalidOperationException("No P-touch printer found. Turn it on, and close the Brother app on your phone (or turn off the phone's Bluetooth).");

        // A paired printer may be switched off, so try each until one answers.
        Exception? last = null;
        foreach (var c in candidates)
        {
            log($"Trying {c.Name}...");
            try
            {
                var printer = await LabelPrinter.OpenAsync(c.Id, log, ct);
                settings.PrinterId = c.Id;
                return Remember(settings, printer);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { last = ex; }
        }
        throw last!;
    }

    static LabelPrinter Remember(Settings settings, LabelPrinter printer)
    {
        if (printer.Model != null) settings.PrinterModel = printer.Model.Name;
        settings.Save();
        return printer;
    }

    public sealed record PrinterInfo(string Name, string ModelName, PrinterModel? Model, PrinterStatus Status, int? AutoOffMinutes, int? AutoOffAcMinutes)
    {
        public override string ToString() => string.Join(Environment.NewLine, new[]
        {
            $"Printer:        {ModelName} ({Name})" + (Model is { Tested: false } ? "  - not yet tested with this app" : ""),
            $"State:          {(Status.HasError ? string.Join(", ", Status.Errors) : "ready")}",
            $"Batteries:      {(Status.BatteryLow ? "LOW - replace soon" : "OK")}",
            Status.TapeWidthMm == 0 ? "Tape:           none detected"
                : $"Tape:           {PrinterModel.TapeName(Status.TapeWidthMm)} {Status.MediaName}" +
                  (Status.TapeColorCode == 0 ? "" : $", {Status.TapeColor} with {Status.TextColor} print"),   // Btag tapes report no colours (bytes 24/25 are 0)
            Model == null ? "Support:        this model isn't supported yet" : $"Cutter:         {(Model.AutoCut ? Model.HalfCut ? "automatic (half cut too)" : "automatic" : "manual")}",
            AutoOffMinutes == null ? "" : $"Auto power-off: {AutoOffMinutes} min on battery, {Min(AutoOffAcMinutes)} on AC power",
        }.Where(l => l.Length > 0));

        static string Min(int? m) => m is null ? "unknown" : $"{m} min";
    }

    public static async Task<PrinterInfo> InfoAsync(Settings settings, Action<string> log, CancellationToken ct = default)
    {
        await using var printer = await OpenAsync(settings, log, ct);
        var status = await printer.GetStatusAsync(ct);
        int? battery = null, ac = null;
        if (printer.SupportsAutoOff)
            try { battery = await printer.GetAutoOffMinutesAsync(true, ct); ac = await printer.GetAutoOffMinutesAsync(false, ct); } catch (IOException) { }
        return new PrinterInfo(printer.Name, printer.ModelName, printer.Model, status, battery, ac);
    }

    public static async Task SetAutoOffAsync(Settings settings, int minutes, Action<string> log, CancellationToken ct = default)
    {
        await using var printer = await OpenAsync(settings, log, ct);
        if (!printer.SupportsAutoOff) throw new InvalidOperationException($"Changing auto power-off isn't supported on the {printer.ModelName} yet.");
        // Same time on battery and AC power.
        await printer.SetAutoOffMinutesAsync(true, minutes, ct);
        await printer.SetAutoOffMinutesAsync(false, minutes, ct);
        var now = await printer.GetAutoOffMinutesAsync(true, ct);
        if (now != minutes) throw new IOException($"The printer didn't accept that setting (it reports {now?.ToString() ?? "nothing"}).");
    }

    public static async Task PrintAsync(Settings settings, IReadOnlyList<LabelOptions> labels, Action<string> log, CancellationToken ct = default)
    {
        await using var printer = await OpenAsync(settings, log, ct);
        var status = await printer.GetStatusAsync(ct);
        var model = printer.Model ?? throw new InvalidOperationException($"This printer ({status.ModelName}) isn't supported yet.");
        if (status.HasError) throw new InvalidOperationException($"Printer not ready: {string.Join(", ", status.Errors)}");
        if (status.TapeWidthMm == 0) throw new InvalidOperationException("No tape detected.");
        if (!model.Tapes.ContainsKey(status.TapeWidthMm))
            throw new InvalidOperationException($"The loaded {PrinterModel.TapeName(status.TapeWidthMm)} {status.MediaName} isn't supported on the {model.Name}.");
        int tape = labels[0].TapeMm;
        if (status.TapeWidthMm != tape)
        {
            log($"Loaded tape is {PrinterModel.TapeName(status.TapeWidthMm)}; rendering for that width.");
            tape = status.TapeWidthMm;
            labels = labels.Select(l => l with { TapeMm = tape }).ToList();
        }

        // With an automatic cutter every label is its own page and gets cut off; otherwise they print as one strip.
        var images = model.AutoCut ? labels.Select(l => LabelRenderer.Render(l, model)).ToList() : [LabelRenderer.RenderStrip(labels, model)];
        try
        {
            var pages = images.Select(img => (IReadOnlyList<byte[]>)RasterJob.ToLines(img, model, tape)).ToList();
            await printer.PrintAsync(RasterJob.Build(pages, model, tape), pages.Count, ct);
        }
        finally { foreach (var img in images) img.Dispose(); }
    }
}
