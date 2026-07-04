using System.Reflection;

namespace NasFanController;

/// <summary>
/// Exposes the application version (from the assembly, i.e. the csproj &lt;Version&gt;)
/// for display in the UI. Single source of truth — bump &lt;Version&gt; in the csproj and
/// the title updates automatically.
/// </summary>
public static class VersionInfo
{
    /// <summary>Short "vMAJOR.MINOR" string, e.g. "v1.2".</summary>
    public static string Short { get; } = Build();

    private static string Build()
    {
        var v = typeof(VersionInfo).Assembly.GetName().Version;
        return v is null ? "v?" : $"v{v.Major}.{v.Minor}";
    }
}
