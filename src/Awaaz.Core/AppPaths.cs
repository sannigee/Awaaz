namespace Awaaz.Core;

/// <summary>Where the app keeps its data on this device.</summary>
public sealed class AppPaths(string root)
{
    public string Root { get; } = root;

    public string Models => Path.Combine(Root, "models");

    public string Settings => Path.Combine(Root, "settings.json");

    public string Notes => Path.Combine(Root, "notes");

    /// <summary>Per-session audio and timing, for finding recognition problems.</summary>
    public string Diagnostics => Path.Combine(Root, "diagnostics");
}
