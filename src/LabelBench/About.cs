using System.Diagnostics;
using System.Drawing;
using System.Reflection;

namespace LabelBench;

public static class AppInfo
{
    public const string Website = "https://nickxmodz.github.io/LabelBench/";
    public const string Repository = "https://github.com/Nickxmodz/LabelBench";
    public const string Issues = Repository + "/issues/new/choose";
    public const string License = Repository + "/blob/master/LICENSE.md";

    /// <summary>The version, e.g. "0.1.0-beta" (without the build's commit id).</summary>
    public static string Version { get; } =
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];

    public static string Title => $"LabelBench {Version}";

    public static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

/// <summary>Version, links and the legal notes.</summary>
sealed class AboutDialog : Form
{
    public AboutDialog(Icon? icon)
    {
        Text = "About LabelBench";
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(0, 0, 18, 14);   // right and bottom; the content's position gives the left and top
        Icon = icon;

        var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Location = new Point(18, 14) };
        var head = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        if (icon != null) head.Controls.Add(new PictureBox { Image = new Icon(icon, 48, 48).ToBitmap(), Size = new Size(48, 48), Margin = new Padding(0, 0, 12, 0) });
        var names = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        names.Controls.Add(new Label { Text = "LabelBench", AutoSize = true, Font = new Font("Segoe UI", 16, FontStyle.Bold) });
        names.Controls.Add(new Label { Text = $"Version {AppInfo.Version}", AutoSize = true, ForeColor = Color.DimGray });
        head.Controls.Add(names);
        stack.Controls.Add(head);

        stack.Controls.Add(new Label { Text = "Label printing for Brother P-touch Bluetooth printers.", AutoSize = true });
        stack.Controls.Add(Link("Website", AppInfo.Website));
        stack.Controls.Add(Link("Report a problem or a printer that works", AppInfo.Issues));
        stack.Controls.Add(Link("License: PolyForm Noncommercial 1.0.0 (free for noncommercial use)", AppInfo.License));
        stack.Controls.Add(new Label
        {
            Text = "© 2026 Nickxmodz\n\nLabelBench is an independent project, not made, endorsed or supported by\n" +
                   "Brother Industries, Ltd. Brother and P-touch are trademarks of Brother Industries, Ltd.",
            AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 12, 3, 3),
        });
        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right, Margin = new Padding(3, 14, 3, 3) };
        stack.Controls.Add(ok);
        AcceptButton = CancelButton = ok;
        Controls.Add(stack);
    }

    static LinkLabel Link(string text, string url)
    {
        var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 0) };
        l.LinkClicked += (_, _) => AppInfo.Open(url);
        return l;
    }
}
