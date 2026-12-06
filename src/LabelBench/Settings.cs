using System.Text.Json;

namespace LabelBench;

/// <summary>Remembers the printer and the last label design in %APPDATA%\LabelBench\settings.json.</summary>
public sealed class Settings
{
    /// <summary>The saved printer: "ble:&lt;address&gt;" or "bt:&lt;Windows device id&gt;"; empty = search.</summary>
    public string PrinterId { get; set; } = "";
    /// <summary>Model of the last printer used, so the preview matches it before connecting.</summary>
    public string PrinterModel { get; set; } = "";
    /// <summary>Older versions saved only a Bluetooth LE address; read it so the printer isn't searched for again.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ulong PrinterAddress { get => 0; set { if (value != 0 && PrinterId.Length == 0) PrinterId = $"ble:{value:X12}"; } }

    [System.Text.Json.Serialization.JsonIgnore] public PrinterModel Model => PrinterModels.ByName(PrinterModel);
    public LabelOptions Label { get; set; } = new();
    public string LastFolder { get; set; } = "";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    static string Folder(string app) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), app);
    static string PathName => Path.Combine(Folder("LabelBench"), "settings.json");
    static string OldPathName => Path.Combine(Folder("PTouch"), "settings.json");   // before the rename

    public const string LabelExtension = ".labelbench";
    public static bool IsLabelFile(string path) =>
        path.EndsWith(LabelExtension, StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ptlabel", StringComparison.OrdinalIgnoreCase);

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File.Exists(PathName) ? PathName : OldPathName), Json) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>Saved label files (.labelbench; older ones .ptlabel) are a label design as JSON.</summary>
    public static void SaveLabel(string file, LabelOptions label) => File.WriteAllText(file, JsonSerializer.Serialize(label, Json));
    public static LabelOptions LoadLabel(string file) =>
        JsonSerializer.Deserialize<LabelOptions>(File.ReadAllText(file), Json) ?? throw new InvalidDataException("Not a label file");
}
