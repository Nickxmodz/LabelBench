namespace LabelBench;

/// <summary>A connected P-touch printer: status, settings and printing, over any <see cref="PrinterLink"/>.</summary>
public sealed class LabelPrinter : IAsyncDisposable
{
    readonly PrinterLink _link;
    readonly Action<string> _log;

    public string Name => _link.Name;
    /// <summary>The model, known after the first status reply (null if it isn't one this app knows).</summary>
    public PrinterModel? Model { get; private set; }
    public string ModelName { get; private set; } = "";

    LabelPrinter(PrinterLink link, Action<string> log) { _link = link; _log = log; }

    public static async Task<LabelPrinter> OpenAsync(string id, Action<string> log, CancellationToken ct = default)
    {
        var printer = new LabelPrinter(await PrinterLink.OpenAsync(id, log, ct), log);
        try { await printer.GetStatusAsync(ct); }
        catch { await printer.DisposeAsync(); throw; }
        return printer;
    }

    async Task<PrinterStatus> NextStatusAsync(int timeoutMs, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try { return await _link.Statuses.Reader.ReadAsync(timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Printer did not report status"); }
    }

    public async Task<PrinterStatus> GetStatusAsync(CancellationToken ct = default)
    {
        while (_link.Statuses.Reader.TryRead(out _)) { }
        await _link.WriteAsync([0x1B, 0x69, 0x53], ct);   // ESC i S
        var s = await NextStatusAsync(5000, ct);
        Model = PrinterModels.FromStatus(s.SeriesCode, s.ModelCode);
        ModelName = s.ModelName;
        return s;
    }

    /// <summary>Sends a command and collects whatever the printer answers within the timeout.</summary>
    public async Task<List<byte[]>> QueryAsync(byte[] command, int timeoutMs = 2000, CancellationToken ct = default)
    {
        while (_link.Replies.Reader.TryRead(out _)) { }
        while (_link.Statuses.Reader.TryRead(out _)) { }
        await _link.WriteAsync(command, ct);
        var got = new List<byte[]>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            while (true)
            {
                var r = _link.Replies.Reader.ReadAsync(timeout.Token).AsTask();
                var s = _link.Statuses.Reader.ReadAsync(timeout.Token).AsTask();
                var done = await Task.WhenAny(r, s);
                got.Add(done == r ? await r : (await s).Raw);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return got;
    }

    // Auto power-off:
    //   read  ESC i U A 01 p      reply: one byte
    //   set   ESC i U A 00 p n
    // p = 00 on AC power, 01 on battery; n is in minutes on the PT-N25BT (measured: n = 1 turned it off after
    // about a minute). Factory values: AC 20, battery 10.
    // Only verified on the PT-N25BT; other models are not offered this setting.
    public bool SupportsAutoOff => Model?.IsN25 == true;

    public async Task<int?> GetAutoOffMinutesAsync(bool battery, CancellationToken ct = default)
    {
        foreach (var r in await QueryAsync([0x1B, 0x69, 0x55, 0x41, 0x01, (byte)(battery ? 1 : 0)], 2000, ct))
            if (r.Length == 1) return r[0];
        return null;
    }

    public Task SetAutoOffMinutesAsync(bool battery, int minutes, CancellationToken ct = default) =>
        _link.WriteAsync([0x1B, 0x69, 0x55, 0x41, 0x00, (byte)(battery ? 1 : 0), (byte)Math.Clamp(minutes, 1, 255)], ct);

    /// <summary>Prints a job and waits for the printer to report each page printed.</summary>
    public async Task PrintAsync(byte[] job, int pages = 1, CancellationToken ct = default)
    {
        while (_link.Statuses.Reader.TryRead(out _)) { }
        _log("Sending label...");
        await _link.WriteAsync(job, ct);
        int done = 0;
        while (true)
        {
            PrinterStatus s;
            try { s = await NextStatusAsync(done == 0 ? 60000 : 30000, ct); }
            catch (IOException) when (done > 0) { _log("Done."); return; }   // some models may report only the last page

            if (s.HasError || s.IsErrorReport) throw new IOException($"Printer error: {string.Join(", ", s.Errors.DefaultIfEmpty("unknown"))}");
            if (s.StatusType == 0x06 && s.PhaseType == 0x01) _log(pages > 1 ? $"Printing {done + 1} of {pages}..." : "Printing...");
            if (s.IsPrintCompleted && ++done >= pages)
            {
                _log(Model?.AutoCut == true ? "Done." : "Done. Cut the label.");
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Leave the printer in a clean state, like Brother's tools do.
            using var cts = new CancellationTokenSource(2000);
            await _link.WriteAsync([.. new byte[64], 0x1B, 0x40], cts.Token);
        }
        catch { }
        await _link.DisposeAsync();
    }
}
