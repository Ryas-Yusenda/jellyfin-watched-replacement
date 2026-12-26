using System.Reflection;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Jellyfin.Plugin.WatchedReplacement.Configuration;

namespace Jellyfin.Plugin.WatchedReplacement;

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public static readonly Guid PluginGuid = new("a6b4d9b7-8e2c-4d70-a5b2-9a0d0e7f6c31");

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Watched Video Replacement";

    public override Guid Id => PluginGuid;

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "watchedreplacement",
            EmbeddedResourcePath = "Jellyfin.Plugin.WatchedReplacement.Web.configPage.html"
        };
    }
}
