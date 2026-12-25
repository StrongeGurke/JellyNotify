namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>
/// The standard sentences. They are stored in English; the web client translates them for the person who
/// reads them. TV and native apps get the language of the server.
/// </summary>
public static class Wording
{
    public static string Standard(string mediaType, string kind, bool inLibrary)
    {
        var noun = mediaType is "movie" or "series" or "music" or "book" ? mediaType : "title";
        return kind == Kinds.Declined ? $"Your request for this {noun} was declined."
            : inLibrary ? $"The {noun} you requested is ready to watch."
            : $"The {noun} you requested has been added.";
    }

    public static (string Header, string Text) ForApps(Notification notification, string? culture)
    {
        var german = culture?.StartsWith("de", StringComparison.OrdinalIgnoreCase) == true;
        var header = notification.Kind != Kinds.Available ? notification.Title
            : german ? $"{notification.Title} ist da" : $"{notification.Title} is available";
        var standard = notification.Text == Standard(notification.MediaType, notification.Kind, notification.ItemId is not null);
        return (header, german && standard ? German(notification) : notification.Text);
    }

    private static string German(Notification notification)
        => notification.Kind == Kinds.Declined ? "Dein Wunsch wurde abgelehnt."
            : notification.ItemId is null ? "Dein Wunsch wurde hinzugefügt."
            : "Dein Wunsch ist jetzt verfügbar.";
}
