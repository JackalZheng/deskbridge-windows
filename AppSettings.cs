using System;
using System.IO;
using System.Text.Json;

namespace MuseDesktop;

/// <summary>
/// Small user settings kept next to the other data (settings.json in the
/// DeskBridge data folder). Holds no secrets. Window position lives in
/// window.json and the bridge token in bridge-token.txt, both unchanged.
/// </summary>
internal sealed class AppSettings
{
    /// <summary>True once the setup window has been shown, so it does not reappear at every launch.</summary>
    public bool SetupWizardShown { get; set; }

    /// <summary>True once the 'hidden to the tray' balloon tip has been shown, so it is only shown once.</summary>
    public bool CloseToTrayTipShown { get; set; }

    private static string PathFor(string dataDir) => Path.Combine(dataDir, "settings.json");

    public static AppSettings Load(string dataDir)
    {
        try
        {
            var path = PathFor(dataDir);
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            }
        }
        catch
        {
            // Unreadable settings: start from defaults.
        }
        return new AppSettings();
    }

    public void Save(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(PathFor(dataDir), JsonSerializer.Serialize(this));
        }
        catch
        {
            // A setting that does not stick is not worth interrupting the user.
        }
    }
}
