using System.IO;
using System.Text.Json;

namespace KemtizEmulator.Models;

public sealed class AppSettings
{
    public int RamMb { get; set; } = 2048;
    public int CpuCores { get; set; } = 2;
    public string VideoAdapter { get; set; } = "virtio";
    public string AdbPath { get; set; } = "";

    public static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KemtizEmulator", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
