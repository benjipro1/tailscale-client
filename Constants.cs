using System;
using System.IO;

namespace TailscaleClient;

public static class Constants
{
    public const string AppDisplayName = "Tailscale";

    // Updates are published as GitHub releases of this fork.
    public const string UpdateRepositoryUrl = "https://github.com/benjipro1/tailscale-client";

    public readonly static string AppIconLightAbsolutePath = Path.Combine(AppContext.BaseDirectory, "Assets/Icons/AppIconBase-Light.ico");

    public readonly static string AppIconDarkAbsolutePath = Path.Combine(AppContext.BaseDirectory, "Assets/Icons/AppIconBase-Dark.ico");
}
