using System.Drawing;
using System.Drawing.Drawing2D;

namespace LabelBench;

public sealed class MainForm : Form
{
    readonly Settings _settings = Settings.Load();
    bool _loading;
    string? _file;

    // Text
    readonly TextBox _text = new() { Multiline = true, AcceptsReturn = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 14), ScrollBars = ScrollBars.Vertical };
    readonly ComboBox _font = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 175 };
    readonly NumericUpDown _size = new() { Minimum = 0, Maximum = 600, Width = 60 };
    readonly CheckBox _bold = Check("Bold"), _italic = Check("Italic"), _underline = Check("Underline"),
        _strike = Check("Strikethrough"), _outline = Check("Outline"), _invert = Check("White on black");
    readonly ComboBox _align = Combo(Enum.GetNames<TextAlign>(), 90);
    readonly ComboBox _frame = Combo(Enum.GetNames<FrameStyle>(), 115);
    // Symbols
    readonly TextBox _symbol = new() { Width = 120, Font = new Font(LabelRenderer.SymbolFont, 14) };
    // Code & picture
    readonly ComboBox _code = Combo(["None", "QR code", "Barcode (Code 128)"], 160);
    readonly TextBox _codeData = new() { Width = 360 };
    readonly TextBox _image = new() { Width = 300, ReadOnly = true };
    readonly CheckBox _dither = Check("Photo (dithered)");
    // Layout & batch
    readonly ComboBox _model = Combo(PrinterModels.All.Select(m => m.Name).ToArray(), 120);
    readonly ComboBox _tape = Combo([], 80);
    readonly NumericUpDown _length = new() { Minimum = 0, Maximum = 500, Width = 60 };
    readonly CheckBox _eachLine = Check("One label per line");
    readonly NumericUpDown _copies = new() { Minimum = 1, Maximum = 50, Value = 1, Width = 50 };
    readonly CheckBox _numbering = Check("Number labels");
    readonly NumericUpDown _numFrom = new() { Minimum = 0, Maximum = 99999, Value = 1, Width = 70 };
    readonly NumericUpDown _numCount = new() { Minimum = 1, Maximum = 100, Value = 5, Width = 55 };

    readonly PictureBox _preview = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(235, 235, 235), SizeMode = PictureBoxSizeMode.CenterImage };
    readonly Button _print = new() { Text = "Print", AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold) };
    readonly Button _printer = new() { Text = "Printer...", AutoSize = true };
    readonly Label _status = new() { AutoSize = true, Text = "Ready" };
    readonly Label _length2 = new() { AutoSize = true };
    readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 150 };

    static readonly string[] Symbols =
    [
        "★", "☆", "♥", "✓", "✔", "✗", "✘", "⚠", "⚡", "☎", "✉", "⌂", "♻", "☀", "☁", "☂", "❄", "♨",
        "☕", "✂", "✎", "⚙", "⚑", "➜", "→", "←", "↑", "↓", "⇄", "♪", "♫", "☺", "☢", "☣", "⚕", "♿",
        "🔒", "🔑", "🏠", "📞", "💡", "🔋", "🔌", "🗑", "📦", "🔥", "💧", "🍴", "📁", "📷", "🚫", "⏻",
    ];

    public MainForm(string? file = null)
    {
        Text = "LabelBench";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(700, 500);

        foreach (var f in FontFamily.Families) if (f.IsStyleAvailable(FontStyle.Regular)) _font.Items.Add(f.Name);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(Page("Text",
            Row(Lbl("Font"), _font, Lbl("Size (0 = fit)"), _size, Lbl("Align"), _align, Lbl("Frame"), _frame),
            Row(_bold, _italic, _underline, _strike, _outline, _invert)));

        var grid = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(860, 0), WrapContents = true };
        foreach (var s in Symbols)
        {
            var b = new Button { Text = s, Width = 40, Height = 36, Font = new Font(LabelRenderer.SymbolFont, 14), Margin = new Padding(1) };
            b.Click += (_, _) => _symbol.Text += s;
            grid.Controls.Add(b);
        }
        var clearSym = new Button { Text = "Clear", AutoSize = true };
        clearSym.Click += (_, _) => _symbol.Text = "";
        tabs.TabPages.Add(Page("Symbols", Row(Lbl("Before the text"), _symbol, clearSym, Lbl("Click to add:")), grid));

        var browse = new Button { Text = "Choose...", AutoSize = true };
        var clearImg = new Button { Text = "Remove", AutoSize = true };
        browse.Click += (_, _) => ChooseImage();
        clearImg.Click += (_, _) => _image.Text = "";
        tabs.TabPages.Add(Page("Code & picture",
            Row(Lbl("Code"), _code, Lbl("Data"), _codeData),
            Row(Lbl("Picture"), _image, browse, clearImg, _dither),
            Hint("QR codes are drawn after the text, pictures before it. {n} and {date} work in code data too.")));

        tabs.TabPages.Add(Page("Layout & batch",
            Row(Lbl("Printer"), _model, Lbl("Tape"), _tape, Lbl("Label length mm (0 = auto)"), _length),
            Row(_eachLine, Lbl("Copies"), _copies, _numbering, Lbl("from"), _numFrom, Lbl("count"), _numCount),
            Hint("Several labels print as one strip with cut marks (printers with an automatic cutter cut them apart).\n" +
                 "Numbering: put {n} where the number goes ({n:000} for 001, 002...), or it's added at the end. " +
                 "{date} and {time} insert today's date and time.")));

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        var newBtn = new Button { Text = "New", AutoSize = true };
        var openBtn = new Button { Text = "Open...", AutoSize = true };
        var saveBtn = new Button { Text = "Save...", AutoSize = true };
        newBtn.Click += (_, _) => { _file = null; Apply(new LabelOptions { TapeMm = CurrentTape() }); };
        openBtn.Click += (_, _) => OpenLabel();
        saveBtn.Click += (_, _) => SaveLabel();
        var aboutBtn = new Button { Text = "About", AutoSize = true };
        aboutBtn.Click += (_, _) => { using var d = new AboutDialog(Icon); d.ShowDialog(this); };
        buttons.Controls.AddRange([_print, _printer, newBtn, openBtn, saveBtn, aboutBtn, _length2, _status]);
        _length2.Padding = _status.Padding = new Padding(8, 8, 0, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(10) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_text, 0, 0);
        layout.Controls.Add(tabs, 0, 1);
        layout.Controls.Add(_preview, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        Controls.Add(layout);

        _model.SelectedItem = _settings.Model.Name;
        FillTapes();
        _model.SelectedIndexChanged += (_, _) =>
        {
            _settings.PrinterModel = _model.SelectedItem as string ?? "";
            FillTapes();
            Changed();
        };

        foreach (Control c in new Control[] { _text, _symbol, _codeData, _image })
            c.TextChanged += (_, _) => Changed();
        foreach (var c in new[] { _font, _align, _frame, _code, _tape })   // _model has its own handler
            c.SelectedIndexChanged += (_, _) => Changed();
        foreach (var c in new[] { _bold, _italic, _underline, _strike, _outline, _invert, _dither, _eachLine, _numbering })
            c.CheckedChanged += (_, _) => Changed();
        foreach (var c in new[] { _size, _length, _copies, _numFrom, _numCount })
            c.ValueChanged += (_, _) => Changed();
        _preview.Resize += (_, _) => Changed();
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); UpdatePreview(); };

        _print.Click += async (_, _) =>
        {
            await RunAsync(ct => PrintService.PrintAsync(_settings, LabelRenderer.Expand(Current()), SetStatus, ct));
            SetPrinter(_settings.Model, 0);
        };
        _printer.Click += (_, _) => { SaveSettings(); using var d = new PrinterDialog(_settings, this); d.ShowDialog(this); };

        var start = _settings.Label;
        if (file != null)
        {
            try { start = Settings.LoadLabel(file); _file = file; }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Couldn't open label"); }
        }
        Apply(start);
        Shown += (_, _) => { UpdatePreview(); _text.SelectAll(); _text.Focus(); };
        FormClosing += (_, _) => SaveSettings();
    }

    static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 6, 6, 3) };
    static ComboBox Combo(string[] items, int width)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
        c.Items.AddRange(items);
        return c;
    }
    static Label Lbl(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(6, 6, 0, 0) };
    static Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(840, 0), Padding = new Padding(4, 6, 0, 0) };
    static FlowLayoutPanel Row(params Control[] controls)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(860, 0) };
        p.Controls.AddRange(controls);
        return p;
    }
    static TabPage Page(string title, params Control[] rows)
    {
        var page = new TabPage(title) { Padding = new Padding(6) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        stack.Controls.AddRange(rows);
        page.Controls.Add(stack);
        return page;
    }

    PrinterModel Model => _settings.Model;

    int CurrentTape() => TapeFromName(_tape.SelectedItem as string);

    static int TapeFromName(string? name) => name == "3.5 mm" ? 4 : int.TryParse(name?.Split(' ')[0], out var v) ? v : 12;

    /// <summary>Lists the current model's tape widths, keeping the selected width if the model has it.</summary>
    void FillTapes()
    {
        int want = _tape.SelectedItem is string name ? TapeFromName(name) : _settings.Label.TapeMm;
        _tape.Items.Clear();
        foreach (var mm in Model.Tapes.Keys.Order()) _tape.Items.Add(PrinterModel.TapeName(mm));
        SelectTape(want);
    }

    void SelectTape(int mm)
    {
        int best = Model.Tapes.Keys.Where(k => k <= mm).DefaultIfEmpty(Model.Tapes.Keys.Min()).Max();
        _tape.SelectedItem = PrinterModel.TapeName(best);
    }

    LabelOptions Current() => new()
    {
        Text = _text.Text,
        FontFamily = _font.SelectedItem as string ?? "Segoe UI",
        FontPx = (float)_size.Value,
        Bold = _bold.Checked, Italic = _italic.Checked, Underline = _underline.Checked,
        Strikeout = _strike.Checked, Outline = _outline.Checked, Invert = _invert.Checked,
        Align = Enum.Parse<TextAlign>(_align.SelectedItem as string ?? "Center"),
        Frame = Enum.Parse<FrameStyle>(_frame.SelectedItem as string ?? "None"),
        Symbol = _symbol.Text,
        Code = (CodeKind)Math.Max(0, _code.SelectedIndex),
        CodeData = _codeData.Text,
        ImagePath = _image.Text,
        ImageDither = _dither.Checked,
        LengthMm = (double)_length.Value,
        TapeMm = CurrentTape(),
        EachLine = _eachLine.Checked,
        Copies = (int)_copies.Value,
        NumberCount = _numbering.Checked ? (int)_numCount.Value : 0,
        NumberFrom = (int)_numFrom.Value,
    };

    void Apply(LabelOptions o)
    {
        _loading = true;
        _text.Text = o.Text;
        _font.SelectedItem = _font.Items.Contains(o.FontFamily) ? o.FontFamily : "Segoe UI";
        _size.Value = (decimal)Math.Clamp(o.FontPx, 0, 600);
        _bold.Checked = o.Bold; _italic.Checked = o.Italic; _underline.Checked = o.Underline;
        _strike.Checked = o.Strikeout; _outline.Checked = o.Outline; _invert.Checked = o.Invert;
        _align.SelectedItem = o.Align.ToString();
        _frame.SelectedItem = o.Frame.ToString();
        _symbol.Text = o.Symbol;
        _code.SelectedIndex = (int)o.Code;
        _codeData.Text = o.CodeData;
        _image.Text = o.ImagePath;
        _dither.Checked = o.ImageDither;
        _length.Value = (decimal)Math.Clamp(o.LengthMm, 0, 500);
        SelectTape(o.TapeMm);
        _eachLine.Checked = o.EachLine;
        _copies.Value = Math.Clamp(o.Copies, 1, 50);
        _numbering.Checked = o.NumberCount > 0;
        _numCount.Value = Math.Clamp(o.NumberCount > 0 ? o.NumberCount : 5, 1, 100);
        _numFrom.Value = Math.Clamp(o.NumberFrom, 0, 99999);
        _loading = false;
        Changed();
    }

    void Changed()
    {
        if (_loading) return;
        _numFrom.Enabled = _numCount.Enabled = _numbering.Checked;
        _codeData.Enabled = _code.SelectedIndex > 0;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    void UpdatePreview()
    {
        if (_preview.Width < 10) return;
        Bitmap label;
        List<LabelOptions> labels;
        try
        {
            labels = LabelRenderer.Expand(Current());
            label = LabelRenderer.RenderStrip(labels, Model);
        }
        catch (Exception ex)
        {
            _length2.Text = "";
            SetStatus(ex.Message);
            return;
        }
        using (label)
        {
            int dots = label.Height;
            // Draw the strip as it will look on the tape, scaled to fit the preview area.
            float scale = Math.Min(4f, Math.Min((_preview.Width - 20f) / label.Width, (_preview.Height - 20f) / (dots + 16)));
            scale = Math.Max(scale, 0.3f);
            var img = new Bitmap(Math.Max(1, (int)(label.Width * scale) + 2), Math.Max(1, (int)((dots + 16) * scale)));
            using (var g = Graphics.FromImage(img))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(label, 1, 8 * scale, label.Width * scale, dots * scale);
                using var pen = new Pen(Color.FromArgb(180, 180, 180));
                g.DrawRectangle(pen, 0, 0, img.Width - 1, img.Height - 1);
            }
            _preview.Image?.Dispose();
            _preview.Image = img;
            string count = labels.Count > 1 ? $"{labels.Count} labels, " : "";
            int tapeDots = Model.AutoCut && labels.Count > 1
                ? labels.Sum(l => { using var one = LabelRenderer.Render(l, Model); return RasterJob.CutLabelDots(Model, one.Width); })
                : RasterJob.CutLabelDots(Model, label.Width);
            _length2.Text = $"{count}~{Model.DotsToMm(tapeDots):F0} mm of tape";
            var o = Current();
            if (o.Code == CodeKind.QR && o.CodeData.Length > 0 &&
                Model.Area(o.TapeMm).Dots / QrCode.SizeFor(labels[0].CodeData) < 2)
                SetStatus("QR code too dense to scan on this tape: shorten the data.");
            else if (_status.Text.StartsWith("Too much") || _status.Text.Contains("can't encode") || _status.Text.StartsWith("QR code")) SetStatus("Ready");
        }
    }

    void ChooseImage()
    {
        using var d = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*", InitialDirectory = _settings.LastFolder };
        if (d.ShowDialog(this) == DialogResult.OK)
        {
            _image.Text = d.FileName;
            _settings.LastFolder = Path.GetDirectoryName(d.FileName) ?? "";
        }
    }

    void OpenLabel()
    {
        using var d = new OpenFileDialog { Filter = "Labels|*.labelbench;*.ptlabel", InitialDirectory = LabelsFolder() };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { Apply(Settings.LoadLabel(d.FileName)); _file = d.FileName; SetStatus($"Opened {Path.GetFileName(d.FileName)}"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Couldn't open label"); }
    }

    void SaveLabel()
    {
        string name = _file != null ? Path.GetFileName(_file)
            : string.Concat(_text.Text.Split('\n')[0].Trim().Split(Path.GetInvalidFileNameChars())) is { Length: > 0 } n ? n + Settings.LabelExtension : "label" + Settings.LabelExtension;
        using var d = new SaveFileDialog { Filter = "Labels|*" + Settings.LabelExtension, FileName = name, InitialDirectory = _file != null ? Path.GetDirectoryName(_file) : LabelsFolder() };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Settings.SaveLabel(d.FileName, Current());
        _file = d.FileName;
        SetStatus($"Saved {Path.GetFileName(d.FileName)}");
    }

    static string LabelsFolder()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Labels");
        Directory.CreateDirectory(dir);
        return dir;
    }

    void SetStatus(string s)
    {
        if (InvokeRequired) { BeginInvoke(() => SetStatus(s)); return; }
        _status.Text = s;
    }

    async Task RunAsync(Func<CancellationToken, Task> action)
    {
        _print.Enabled = _printer.Enabled = false;
        SaveSettings();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await Task.Run(() => action(cts.Token)); }
        catch (Exception ex) { SetStatus(ex.Message); }
        finally { _print.Enabled = _printer.Enabled = true; }
    }

    void SaveSettings()
    {
        _settings.Label = Current();
        _settings.Save();
    }

    /// <summary>After talking to a printer: show its model and loaded tape.</summary>
    public void SetPrinter(PrinterModel? model, int tapeMm)
    {
        if (InvokeRequired) { BeginInvoke(() => SetPrinter(model, tapeMm)); return; }
        if (model != null && _model.SelectedItem as string != model.Name) _model.SelectedItem = model.Name;   // refills the tapes
        if (tapeMm > 0 && Model.Tapes.ContainsKey(tapeMm)) SelectTape(tapeMm);
    }
}

/// <summary>Shows printer details, picks a printer and changes its settings.</summary>
sealed class PrinterDialog : Form
{
    readonly Settings _settings;
    readonly MainForm _main;
    readonly TextBox _info = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 10), BackColor = SystemColors.Window };
    readonly ComboBox _printers = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    readonly Button _search = new() { Text = "Search", AutoSize = true };
    readonly Button _use = new() { Text = "Use this printer", AutoSize = true, Enabled = false };
    readonly ComboBox _autoOff = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly Label _autoOffLabel = new() { Text = "Auto power-off", AutoSize = true, Padding = new Padding(12, 6, 0, 0) };
    readonly Button _refresh = new() { Text = "Refresh", AutoSize = true };
    readonly Button _apply = new() { Text = "Apply", AutoSize = true };
    readonly Button _forget = new() { Text = "Forget printer", AutoSize = true };
    static readonly int[] AutoOffChoices = [5, 10, 15, 20, 30, 45, 60, 90, 120];

    public PrinterDialog(Settings settings, MainForm main)
    {
        _settings = settings; _main = main;
        Text = "Printer";
        Icon = main.Icon;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(640, 340);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        _autoOff.Items.AddRange(AutoOffChoices.Select(m => (object)$"{m} min").ToArray());
        ShowAutoOff(false);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.AddRange([_search, _printers, _use]);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        bottom.Controls.AddRange([_refresh, _autoOffLabel, _autoOff, _apply, _forget]);
        var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        pad.Controls.Add(_info);
        Controls.Add(pad);
        Controls.Add(top);
        Controls.Add(bottom);

        _refresh.Click += async (_, _) => await LoadInfo();
        _search.Click += async (_, _) => await Search();
        _printers.SelectedIndexChanged += (_, _) => _use.Enabled = _printers.SelectedItem is FoundPrinter;
        _use.Click += async (_, _) =>
        {
            if (_printers.SelectedItem is not FoundPrinter p) return;
            _settings.PrinterId = p.Id;
            _settings.Save();
            await LoadInfo();
        };
        _apply.Click += async (_, _) =>
        {
            if (_autoOff.SelectedIndex < 0) return;
            int minutes = AutoOffChoices[_autoOff.SelectedIndex];
            await Run(async ct => { await PrintService.SetAutoOffAsync(_settings, minutes, Report, ct); }, $"Auto power-off set to {minutes} min.");
            await LoadInfo();
        };
        _forget.Click += (_, _) =>
        {
            _settings.PrinterId = ""; _settings.Save();
            _info.Text = "Forgot the printer. It will be searched for on the next print, or click Search.";
        };
        Shown += async (_, _) =>
        {
            if (_settings.PrinterId.Length > 0) await LoadInfo();
            else await Search();
        };
    }

    void ShowAutoOff(bool on) => _autoOff.Visible = _autoOffLabel.Visible = _apply.Visible = on;

    async Task Search() => await Run(async ct =>
    {
        Report("Searching for printers (about 10 seconds)...");
        var found = await PrintService.FindAllAsync(unpaired: true, ct);
        Invoke(() =>
        {
            _printers.Items.Clear();
            foreach (var f in found) _printers.Items.Add(f);
            var saved = found.FirstOrDefault(f => f.Id == _settings.PrinterId);
            if (saved != null) _printers.SelectedItem = saved; else if (found.Count > 0) _printers.SelectedIndex = 0;
            _info.Text = found.Count == 0
                ? "No printers found. Turn the printer on, and close the Brother app on your phone (or turn off the phone's Bluetooth)."
                : $"Found {found.Count} printer(s). Pick one and click \"Use this printer\". Printers that aren't paired get paired automatically.";
        });
    }, null);

    async Task LoadInfo() => await Run(async ct =>
    {
        var info = await PrintService.InfoAsync(_settings, Report, ct);
        Invoke(() =>
        {
            _info.Text = info.ToString();
            _main.SetPrinter(info.Model, info.Status.TapeWidthMm);
            ShowAutoOff(info.AutoOffMinutes != null);
            if (info.AutoOffMinutes is int m && Array.IndexOf(AutoOffChoices, m) is var i and >= 0) _autoOff.SelectedIndex = i;
        });
    }, null);

    void Report(string s) { if (IsHandleCreated) BeginInvoke(() => _info.Text = s); }

    async Task Run(Func<CancellationToken, Task> action, string? done)
    {
        _refresh.Enabled = _apply.Enabled = _search.Enabled = _use.Enabled = false;
        _info.Text = "Connecting...";
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try { await Task.Run(() => action(cts.Token)); if (done != null) _info.Text = done; }
        catch (Exception ex) { _info.Text = ex.Message; }
        finally
        {
            _refresh.Enabled = _apply.Enabled = _search.Enabled = true;
            _use.Enabled = _printers.SelectedItem is FoundPrinter;
        }
    }
}
