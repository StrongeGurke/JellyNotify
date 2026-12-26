using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.JellyNotify.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Base URL of Seerr, Overseerr or Jellyseerr. Empty disables polling.</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    public string SeerrApiKey { get; set; } = string.Empty;

    public string OmbiUrl { get; set; } = string.Empty;

    public string OmbiApiKey { get; set; } = string.Empty;

    public int PollSeconds { get; set; } = 120;

    public string WebhookToken { get; set; } = string.Empty;

    /// <summary>Hold a notification until the title shows up in the library, at most this long. 0 sends at once.</summary>
    public int WaitForLibraryMinutes { get; set; } = 60;

    public bool NotifyPartial { get; set; } = true;

    public bool NotifyDeclined { get; set; } = true;

    public bool NativeMessages { get; set; } = true;

    public bool EnableWishlist { get; set; }

    public int WishesPerUser { get; set; } = 20;

    /// <summary>Only for new installations: a saved configuration contains the value that was in use.</summary>
    public string DefaultTheme { get; set; } = "amoled";

    public string DefaultLayout { get; set; } = "island";

    public bool AllowUserAppearance { get; set; } = true;

    public bool InjectScript { get; set; } = true;

    /// <summary>One "name in the request app = Jellyfin user name" per line.</summary>
    public string UserMapping { get; set; } = string.Empty;
}
