using System;
using System.IO;

namespace Tunor.Services;

/// <summary>
/// The executable name identifies an isolated side-by-side test build. Its settings,
/// logs, autostart task and WARP account must not collide with the installed Tunor.
/// </summary>
public static class AppIdentity
{
    public static string Name { get; } = ResolveName();
    public static bool IsIsolated => Name.Equals("TunorN", StringComparison.OrdinalIgnoreCase);

    private static string ResolveName()
    {
        var executable = Path.GetFileNameWithoutExtension(Paths.UiExe);
        return executable.Equals("TunorN", StringComparison.OrdinalIgnoreCase) ? "TunorN" : "Tunor";
    }
}
