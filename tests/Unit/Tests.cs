using System.Text.Json;
using Jellyfin.Plugin.JellyNotify.Configuration;
using Jellyfin.Plugin.JellyNotify.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Unit;

public class Tests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void SeerrDefaultWebhook()
    {
        var request = Assert.Single(Parsers.SeerrWebhook(Json("""
            {"notification_type":"MEDIA_AVAILABLE","subject":"Dune (2021)",
             "media":{"media_type":"movie","tmdbId":"438631","tvdbId":"","status":"AVAILABLE"},
             "request":{"request_id":"7","requestedBy_username":"alice"}}
            """), true));
        Assert.Equal(("Dune", 2021, "movie", "438631", "seerr:7"), (request.Title, request.Year, request.MediaType, request.Tmdb, request.Key));
        Assert.Null(request.Tvdb);
        Assert.Equal(["alice"], request.UserNames);
    }

    [Fact]
    public void SeerrIgnoresOtherEventsAndUnresolvedVariables()
    {
        Assert.Empty(Parsers.SeerrWebhook(Json("""{"notification_type":"MEDIA_PENDING"}"""), true));
        var request = Assert.Single(Parsers.SeerrWebhook(Json("""
            {"notification_type":"MEDIA_DECLINED","subject":"X","media":{"media_type":"tv","jellyfinMediaId":"{{media_jellyfinMediaId}}"}}
            """), true));
        Assert.Equal(Kinds.Declined, request.Kind);
        Assert.Null(request.JellyfinItemId);
    }

    [Fact]
    public void SeerrRequestList()
    {
        var page = Json("""
            {"results":[
              {"id":1,"status":2,"is4k":false,"media":{"status":3,"mediaType":"movie","tmdbId":1},"requestedBy":{}},
              {"id":2,"status":2,"is4k":false,"media":{"status":5,"mediaType":"movie","tmdbId":2},"requestedBy":{"jellyfinUserId":"abc","displayName":"Al"}},
              {"id":3,"status":3,"is4k":false,"media":{"status":1,"mediaType":"tv","tmdbId":3},"requestedBy":{}},
              {"id":4,"status":2,"is4k":false,"media":{"status":4,"mediaType":"tv","tmdbId":4},"requestedBy":{}},
              {"id":5,"status":2,"is4k":true,"media":{"status":5,"status4k":3,"mediaType":"movie","tmdbId":5},"requestedBy":{}}
            ]}
            """);
        Assert.Equal(["seerr:2", "seerr:3", "seerr:4"], Parsers.SeerrRequests(page, true).Select(e => e.Key));
        Assert.Equal(["seerr:2", "seerr:3"], Parsers.SeerrRequests(page, false).Select(e => e.Key));
    }

    [Fact]
    public void DeletedTitlesAreNotReady()
    {
        var page = Json("""{"results":[{"id":1,"status":5,"media":{"status":7,"mediaType":"movie","tmdbId":1},"requestedBy":{}}]}""");
        Assert.Empty(Parsers.SeerrRequests(page, true));
    }

    [Fact]
    public void ZeroIsNotAnId()
    {
        static RequestEvent Sonarr(string title) => Assert.Single(Parsers.ArrWebhook(Json(
            $$$"""{"eventType":"Download","series":{"title":"{{{title}}}","tmdbId":0,"tvdbId":0,"tags":["1-alice"]}}""")));
        Assert.Null(Sonarr("Dark").Tmdb);
        Assert.NotEqual(Sonarr("Dark").Key, Sonarr("Lost").Key);
    }

    [Fact]
    public void OmbiWebhookAndLists()
    {
        var hook = Assert.Single(Parsers.OmbiWebhook(Json("""
            {"notificationType":"RequestAvailable","type":"TV Show","title":"Dark","requestId":"4","userName":"bob","requestedUser":"alice"}
            """), true));
        Assert.Equal(("series", "alice"), (hook.MediaType, hook.UserNames[0]));
        Assert.Empty(Parsers.OmbiWebhook(Json("""{"notificationType":"NewRequest"}"""), true));

        var movie = Assert.Single(Parsers.OmbiMovies(Json("""
            [{"id":9,"available":true,"title":"Heat","theMovieDbId":949,"requestedUser":{"userName":"bob","alias":""}},
             {"id":10,"available":false,"title":"Open","requestedUser":null}]
            """)));
        Assert.Equal(("ombi:movie:9", "949", "bob"), (movie.Key, movie.Tmdb, movie.UserNames[0]));

        var show = Assert.Single(Parsers.OmbiShows(Json("""
            [{"title":"Dark","tvDbId":334824,"childRequests":[{"id":3,"available":true,"requestedUser":{"userName":"alice"}},{"id":4,"available":false}]}]
            """)));
        Assert.Equal(("ombi:series:3", "334824"), (show.Key, show.Tvdb));
    }

    [Fact]
    public void ArrWebhooksUseRequestTags()
    {
        var movie = Assert.Single(Parsers.ArrWebhook(Json("""
            {"eventType":"Download","isUpgrade":false,"movie":{"title":"Heat","year":1995,"tmdbId":949,"tags":["3-alice"]}}
            """)));
        Assert.Equal(("alice", "movie", "949"), (movie.UserNames[0], movie.MediaType, movie.Tmdb));
        Assert.Empty(Parsers.ArrWebhook(Json("""{"eventType":"Download","isUpgrade":true,"movie":{"tags":["3-alice"]}}""")));
        Assert.Empty(Parsers.ArrWebhook(Json("""{"eventType":"Test"}""")));
        Assert.Equal("bob", Parsers.TagName("12 - bob"));
        Assert.Equal("kids", Parsers.TagName("kids"));
    }

    [Fact]
    public void GenericWebhookNeedsTitleAndUser()
    {
        Assert.Empty(Parsers.Generic(Json("""{"title":"Dune"}""")));
        var request = Assert.Single(Parsers.Generic(Json("""{"user":"alice","title":"Dune","type":"movie","tmdbId":438631}""")));
        Assert.StartsWith("generic:", request.Key);
    }

    [Fact]
    public void UsersMatchByIdNameAndMapping()
    {
        KnownUser[] users = [new(Guid.NewGuid(), "Alice"), new(Guid.NewGuid(), "bob")];
        Assert.Equal(users[1].Id, UserDirectory.Match(users, users[1].Id.ToString("N"), [], ""));
        Assert.Equal(users[0].Id, UserDirectory.Match(users, null, ["alice"], ""));
        Assert.Equal(users[1].Id, UserDirectory.Match(users, "nonsense", ["Robert"], "robert = BOB\nbad line"));
        Assert.Null(UserDirectory.Match(users, null, ["eve"], ""));
    }

    [Fact]
    public void TitlesAreNormalized()
    {
        Assert.Equal("amelie2", Text.Normalize("Amélie: 2!"));
        Assert.Equal(("Heat", 1995), Text.SplitYear("Heat (1995)"));
        Assert.Equal(("(500) Days", null), Text.SplitYear("(500) Days"));
    }

    [Fact]
    public void ScriptIsInjectedOnce()
    {
        var once = ScriptInjectionStartupFilter.Inject("<html><body></body></html>", "1");
        Assert.Contains("JellyNotify/client.js?v=1", once);
        Assert.Equal(once, ScriptInjectionStartupFilter.Inject(once, "1"));
        Assert.True(ScriptInjectionStartupFilter.IsIndex(new PathString("/base/web/index.html")));
        Assert.False(ScriptInjectionStartupFilter.IsIndex(new PathString("/web/main.js")));
    }

    [Fact]
    public async Task WaitingPagesHearOnlyAboutTheirOwnUser()
    {
        var live = new LiveUpdates();
        var (alice, bob) = (Guid.NewGuid(), Guid.NewGuid());
        var start = live.Revision(alice);
        var patience = TimeSpan.FromSeconds(20);
        Assert.NotEqual(1, await live.WaitAsync(alice, 1, patience, default));
        var waiting = live.WaitAsync(alice, start, patience, default);
        live.Touch(bob);
        await Task.Delay(50);
        Assert.False(waiting.IsCompleted);
        live.Touch(alice);
        Assert.Equal(start + 1, await waiting);
        Assert.Equal(start + 1, await live.WaitAsync(alice, start + 1, TimeSpan.FromMilliseconds(20), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => live.WaitAsync(alice, start + 1, patience, new CancellationToken(true)));

        Parallel.For(0, 1000, _ => live.Touch(bob));
        Assert.Equal(start + 1001, live.Revision(bob));
    }

    [Fact]
    public void HandledRequestsAreKnownAndLimited()
    {
        var state = new State { Seen = ["a", "b"] };
        state.Remember("b");
        state.Remember("c");
        Assert.Equal(["a", "b", "c"], state.Seen);
        state.TrimSeen(2);
        Assert.False(state.Knows("a"));
        Assert.True(state.Knows("c"));
    }

    [Fact]
    public void AppsGetTheLanguageOfTheServer()
    {
        var note = new Notification { Title = "Heat", MediaType = "movie", ItemId = Guid.NewGuid(), Text = Wording.Standard("movie", Kinds.Available, true) };
        Assert.Equal(("Heat is available", "The movie you requested is ready to watch."), Wording.ForApps(note, "en-US"));
        Assert.Equal(("Heat ist da", "Dein Wunsch ist jetzt verfügbar."), Wording.ForApps(note, "de"));
        note.Text = "Own text";
        Assert.Equal("Own text", Wording.ForApps(note, "de").Text);
    }

    [Fact]
    public void StoreSurvivesRestartAndBadFiles()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "state.json");
        new Store(path).Write(s => s.Seen.Add("a"));
        Assert.Equal("a", new Store(path).Read(s => s.Seen[0]));
        File.WriteAllText(path, "{broken");
        Assert.Empty(new Store(path).Read(s => s.Seen));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "state.json.broken-*"));
    }

    [Theory]
    [InlineData("", "amoled", "island")]
    [InlineData("<DefaultTheme>midnight</DefaultTheme><DefaultLayout>spotlight</DefaultLayout>", "midnight", "spotlight")]
    [InlineData("<DefaultTheme>neon</DefaultTheme>", "neon", "island")]
    public void AnUpdateKeepsTheSavedLook(string saved, string theme, string layout)
    {
        // Jellyfin stores the configuration with this serializer.
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        var config = (PluginConfiguration)serializer.Deserialize(new StringReader($"<PluginConfiguration>{saved}</PluginConfiguration>"))!;
        Assert.Equal((theme, layout), (config.DefaultTheme, config.DefaultLayout));
    }

    [Fact]
    public void PreferencesOfEarlierVersionsAreKept()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "state.json");
        File.WriteAllText(path, """{"Preferences":{"a":{"Theme":"midnight","Layout":"spotlight","Accent":"#123456","Popups":false},"b":{"Popups":true}}}""");
        var saved = new Store(path).Read(s => s.Preferences);
        Assert.Equal(("midnight", "spotlight", "#123456", false), (saved["a"].Theme, saved["a"].Layout, saved["a"].Accent, saved["a"].Popups));
        Assert.Equal((null, null), (saved["b"].Theme, saved["b"].Layout));
    }
}
