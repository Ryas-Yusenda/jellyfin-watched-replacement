using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.WatchedReplacement.Configuration;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public string Username { get; set; } = "";
    public string PlaceholderPath { get; set; } = "";
    public int DaysBeforeReplace { get; set; } = 30;
    public string[] IncludeTypes { get; set; } = ["Movie", "Episode"];
    public bool ExcludeFavorites { get; set; } = true;
    public bool ProtectActivePlayback { get; set; } = true;
    public bool DryRun { get; set; } = true;
    public bool EnableScheduledTask { get; set; } = false;
}
