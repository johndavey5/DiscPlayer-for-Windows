using System.Text.Json;

namespace DiscPlayer;

internal sealed class Settings
{
    public DeintMode Deinterlace { get; set; } = DeintMode.QtgmcStyle;
    public FieldOrder FieldOrder { get; set; } = FieldOrder.Auto;
    public bool ForceDeinterlace { get; set; } = false;
    public int QtgmcPreset { get; set; } = 1;
    public int Volume { get; set; } = 100;
    public bool AutoPlay { get; set; } = true;

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiscPlayer");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
