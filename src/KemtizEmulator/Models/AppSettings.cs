using System.IO;
using System.Text.Json;

namespace KemtizEmulator.Models;

public sealed class AppSettings
{
    public int RamMb { get; set; } = 2048;
    public int CpuCores { get; set; } = 2;
    public string GpuMode { get; set; } = "host";

    public static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KemtizEmulator", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new();
                loaded.RamMb = Math.Clamp(loaded.RamMb, 1536, 2048);
                loaded.CpuCores = 2;
                if (string.IsNullOrWhiteSpace(loaded.GpuMode) || loaded.GpuMode == "auto")
                    loaded.GpuMode = "host";
                return loaded;
            }
        }
        catch { }

        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(
            this, new JsonSerializerOptions { WriteIndented = true }));
    }
}