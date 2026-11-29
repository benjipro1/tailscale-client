using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace TailscaleClient.Core;

// Settings that belong to this app rather than to tailscaled.
// The app is unpackaged, so ApplicationData isn't available: use a JSON file instead.
public class AppSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TailscaleClient",
        "settings.json");

    public static AppSettings Current { get; } = Load();

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ElementTheme Theme { get; set; } = ElementTheme.Default;

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this));
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }
    }

    public void ApplyTheme(Window window)
    {
        if (window.Content is FrameworkElement root)
        {
            root.RequestedTheme = Theme;
        }

        // The caption buttons are drawn by the system and don't follow the XAML theme.
        window.AppWindow.TitleBar.PreferredTheme = Theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }
}
