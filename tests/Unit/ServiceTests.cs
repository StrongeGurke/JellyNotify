using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.JellyNotify;
using Jellyfin.Plugin.JellyNotify.Api;
using Jellyfin.Plugin.JellyNotify.Configuration;
using Jellyfin.Plugin.JellyNotify.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Unit;

/// <summary>The services together, with a pretended Jellyfin and pretended request apps.</summary>
public sealed class ServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly User _alice = NewUser("alice");
    private readonly List<BaseItem> _library = [];
    private readonly HashSet<Guid> _hidden = [];
    private readonly Dictionary<string, string> _answers = [];
    private readonly ServiceProvider _services;

    public ServiceTests()
    {
        var paths = Fake<IApplicationPaths>((method, _) => method.ReturnType == typeof(string) ? _folder : null);
        _ = new Plugin(paths, Fake<IXmlSerializer>((_, _) => new PluginConfiguration()));
        Config.NativeMessages = false;
        Config.EnableWishlist = true;
        Config.WebhookToken = "token";

        _services = new ServiceCollection()
            .AddSingleton(new Store(Path.Combine(_folder, "state.json")))
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<LiveUpdates>().AddSingleton<UserDirectory>().AddSingleton<MediaFinder>()
            .AddSingleton<RequestSources>().AddSingleton<Notifier>().AddSingleton<Worker>()
            .AddTransient<UserController>().AddTransient<AdminController>()
            .AddSingleton(Fake<IHostApplicationLifetime>((_, _) => null))
            .AddSingleton(Fake<ISessionManager>((_, _) => null))
            .AddSingleton(Fake<IServerConfigurationManager>((_, _) => null))
            .AddSingleton(Fake<IHttpClientFactory>((_, _) => new HttpClient(new Handler(_answers))))
            .AddSingleton(Fake<IUserManager>((method, args) => method.Name switch
            {
                "GetUsers" or "get_Users" => new[] { _alice },
                "GetUserById" => (Guid)args[0]! == _alice.Id ? _alice : null,
                _ => null,
            }))
            .AddSingleton(Fake<ILibraryManager>((method, args) => method.Name switch
            {
                "GetItemList" => Search((InternalItemsQuery)args[0]!),
                "GetItemById" => _library.FirstOrDefault(i => i.Id == (Guid)args[0]! && (args.Length == 1 || args[1] is null || !_hidden.Contains(i.Id))),
                _ => null,
            }))
            .BuildServiceProvider();
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    private Store Store => _services.GetRequiredService<Store>();

    private Notifier Notifier => _services.GetRequiredService<Notifier>();

    private List<Notification> Notes => Store.Read(s => s.Notifications.ToList());

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void WithoutAChoiceTheLookIsAmoledAndIsland()
    {
        Assert.Equal(("amoled", "island", null, null, null, true), Look());
        Assert.Contains(Config.DefaultTheme, UserController.Themes);
        Assert.Contains(Config.DefaultLayout, UserController.Layouts);
    }

    [Fact]
    public void ChoicesOfUsersAndAdministratorsWinOverTheDefaults()
    {
        Config.DefaultTheme = "forest";
        Config.DefaultLayout = "sheet";
        Assert.Equal(("forest", "sheet", null, null, null, true), Look());

        AsAlice().SavePreferences(new PreferencesRequest("midnight", "spotlight", "#ff0000", true));
        Assert.Equal(("midnight", "spotlight", "midnight", "spotlight", "#ff0000", true), Look());

        // Only one of them picked: the other one follows the default.
        AsAlice().SavePreferences(new PreferencesRequest("neon", null, null, true));
        Assert.Equal(("neon", "sheet", "neon", null, null, true), Look());
    }

    [Fact]
    public void TurningPopupsOffDoesNotFreezeTheDefaults()
    {
        AsAlice().SavePreferences(new PreferencesRequest(null, null, null, false));
        Config.DefaultTheme = "aurora";
        Assert.Equal(("aurora", "island", null, null, null, false), Look());
    }

    [Fact]
    public void ALookSetByTheAdministratorKeepsTheChoiceOfTheUserForLater()
    {
        AsAlice().SavePreferences(new PreferencesRequest("cinema", "toast", "#00ff00", true));
        Config.AllowUserAppearance = false;
        Assert.Equal(("amoled", "island", null, null, null, true), Look());

        // The page of a version before this one sends the look it shows.
        AsAlice().SavePreferences(new PreferencesRequest("amoled", "island", null, false));
        Config.AllowUserAppearance = true;
        Assert.Equal(("cinema", "toast", "cinema", "toast", "#00ff00", false), Look());
    }

    [Fact]
    public async Task ATitleSeerrCannotLookUpDoesNotHoldUpTheOthers()
    {
        await ConnectSeerr();
        Add(new Movie(), "Heat", 1995, "949");
        _answers["/api/v1/request"] = Requests(Movie(1, 404404), Movie(2, 949));
        _answers["/api/v1/movie/949"] = """{"title":"Heat","releaseDate":"1995-12-15"}""";

        await Sync();
        Assert.Equal(["Heat"], Notes.Select(n => n.Title));

        // It is told in the end, even if the name never turns up.
        Config.WaitForLibraryMinutes = 0;
        await Sync();
        await Sync();
        Assert.Equal(2, Notes.Count);
        await Sync();
        Assert.Equal(2, Notes.Count);
    }

    [Fact]
    public async Task TheLibraryKnowsTheNameWhenSeerrDoesNot()
    {
        await ConnectSeerr();
        Add(new Movie(), "Heat", 1995, "949");
        _answers["/api/v1/request"] = Requests(Movie(1, 949));
        await Sync();
        await Sync();
        await Sync();
        Assert.Equal("Heat", Assert.Single(Notes).Title);
    }

    [Fact]
    public async Task ANewSeasonIsNotReadyJustBecauseAnOlderOneIs()
    {
        await ConnectSeerr();
        Add(new Series(), "Dark", 2017, "70523");
        _answers["/api/v1/request"] = Requests(Season(1, 70523, 2));
        _answers["/api/v1/tv/70523"] = Show("Dark", (1, 5), (2, 3));
        await Sync();
        Assert.Empty(Notes);

        _answers["/api/v1/tv/70523"] = Show("Dark", (1, 5), (2, 4));
        await Sync();
        Assert.Equal("Dark", Assert.Single(Notes).Title);
    }

    [Fact]
    public async Task ASeasonStillMissingWhenConnectingIsAnnouncedLater()
    {
        Add(new Series(), "Dark", 2017, "70523");
        Config.SeerrUrl = "http://seerr";
        _answers["/api/v1/request"] = Requests(Season(1, 70523, 2), Season(2, 70523, 1));
        _answers["/api/v1/tv/70523"] = Show("Dark", (1, 5), (2, 3));
        await Sync();
        _answers["/api/v1/tv/70523"] = Show("Dark", (1, 5), (2, 5));
        await Sync();
        Assert.Single(Notes);
        Assert.True(Store.Read(s => s.Knows("*|seerr:2|available")));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"results":7}""")]
    public async Task AWrongSeerrAddressIsReportedAndOmbiStillWorks(string answer)
    {
        Config.SeerrUrl = "http://seerr";
        Config.OmbiUrl = "http://ombi";
        _answers["/api/v1/request"] = answer;
        _answers["/api/v1/Request/movie"] = _answers["/api/v1/Request/tv"] = "[]";
        await Sync();
        var status = _services.GetRequiredService<RequestSources>().Status;
        Assert.False(status["seerr"].Ok);
        Assert.True(status["ombi"].Ok);
    }

    [Fact]
    public async Task AWrongOmbiAnswerDoesNotCountAsHistory()
    {
        Config.OmbiUrl = "http://ombi";
        _answers["/api/v1/Request/movie"] = _answers["/api/v1/Request/tv"] = "{}";
        await Sync();
        Assert.False(_services.GetRequiredService<RequestSources>().Status["ombi"].Ok);
        Assert.Empty(Store.Read(s => s.Baselines));
    }

    [Fact]
    public async Task TheConnectionTestExplainsStrangeAnswers()
    {
        _answers["/api/v1/request"] = """{"pageInfo":{}}""";
        var sources = _services.GetRequiredService<RequestSources>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => sources.TestAsync("seerr", "http://seerr", "", default));
    }

    [Fact]
    public async Task WaitingTitlesArriveEvenWhenPollingBreaks()
    {
        Assert.Equal("waiting", Notifier.Ingest(Request("Heat", "949")));
        Add(new Movie(), "Heat", 1995, "949");
        Config.SeerrUrl = "http://seerr";
        _answers["/api/v1/request"] = "crash";
        var worker = _services.GetRequiredService<Worker>();
        worker.SyncSoon();
        await worker.StartAsync(default);
        for (var i = 0; i < 50 && Notes.Count == 0; i++)
        {
            await Task.Delay(100);
        }

        await worker.StopAsync(default);
        Assert.Single(Notes);
    }

    [Fact]
    public void ARemakeWithAnotherIdIsNotTheRequestedTitle()
    {
        Add(new Movie(), "Pinocchio", 2022, "532639");
        Assert.Equal("waiting", Notifier.Ingest(Request("Pinocchio", "555604") with { Year = 2022 }));
        Assert.Equal("queued", Notifier.Ingest(Request("Pinocchio", null) with { Year = 2022 }));
    }

    [Fact]
    public void HiddenTitlesAreNotRevealedByTheWishlist()
    {
        Hide(Add(new Movie(), "Secret", 2020, "1"));
        var answer = JsonSerializer.Serialize(((OkObjectResult)Wish("Secret").Result!).Value);
        Assert.Contains("\"ok\":true", answer);
        Assert.DoesNotContain("itemId", answer);
        Notifier.ProcessWishes();
        Assert.Empty(Notes);
        Assert.Equal("open", Store.Read(s => s.Wishes[0].Status));
    }

    [Fact]
    public void ARequestForAHiddenTitleIsAnnouncedWithoutADeadLink()
    {
        Hide(Add(new Movie(), "Secret", 2020, "1"));
        Assert.Equal("queued", Notifier.Ingest(Request("Secret", "1")));
        Assert.Null(Assert.Single(Notes).ItemId);
    }

    [Fact]
    public void OldDeclinedRequestsStayQuietWhenTheSettingIsTurnedOn()
    {
        var declined = Request("Heat", "949") with { Kind = Kinds.Declined };
        Config.NotifyDeclined = false;
        Assert.Equal("disabled", Notifier.Ingest(declined));
        Config.NotifyDeclined = true;
        Assert.Equal("duplicate", Notifier.Ingest(declined));
    }

    [Fact]
    public void AMappedRequesterIsNoLongerReportedAsUnknown()
    {
        Assert.Equal("unknown-user", Notifier.Ingest(Request("Heat", "949") with { UserNames = ["Al"] }));
        Assert.Equal(["Al"], Notifier.Unmatched);
        Config.UserMapping = "Al = alice";
        Assert.Empty(Notifier.Unmatched);
    }

    [Fact]
    public void AnOpenPageHearsWhenTheAdminDeletesAWish()
    {
        Wish("Heat");
        var live = _services.GetRequiredService<LiveUpdates>();
        var before = live.Revision(_alice.Id);
        _services.GetRequiredService<AdminController>().SetWish(Store.Read(s => s.Wishes[0].Id), new WishStatusRequest("delete"));
        Assert.Empty(Store.Read(s => s.Wishes));
        Assert.NotEqual(before, live.Revision(_alice.Id));
    }

    [Fact]
    public void ALongTitleMayEndInAnEmoji()
        => Assert.IsType<OkObjectResult>(Wish(new string('a', 149) + "\U0001F600").Result);

    private static User NewUser(string name)
    {
        var user = new User(name, "auth", "reset") { Id = Guid.NewGuid() };
        user.AddDefaultPermissions();
        user.AddDefaultPreferences();
        return user;
    }

    private static T Fake<T>(Func<MethodInfo, object?[], object?> answer)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, Proxy>();
        ((Proxy)(object)proxy).Answer = answer;
        return proxy;
    }

    private static RequestEvent Request(string title, string? tmdb)
        => new() { Source = "test", Key = "test:" + title + tmdb, Title = title, MediaType = "movie", Tmdb = tmdb, UserNames = ["alice"] };

    private static string Requests(params string[] requests) => """{"results":[""" + string.Join(',', requests) + "]}";

    private static string Movie(int id, int tmdb)
        => $$$"""{"id":{{{id}}},"status":2,"media":{"status":5,"mediaType":"movie","tmdbId":{{{tmdb}}}},"requestedBy":{"username":"alice"}}""";

    private static string Season(int id, int tmdb, int season)
        => $$$"""{"id":{{{id}}},"status":2,"media":{"status":4,"mediaType":"tv","tmdbId":{{{tmdb}}}},"seasons":[{"seasonNumber":{{{season}}},"status":2}],"requestedBy":{"username":"alice"}}""";

    private static string Show(string name, params (int Number, int Status)[] seasons)
        => $$$"""{"name":"{{{name}}}","mediaInfo":{"seasons":[{{{string.Join(',', seasons.Select(s => $$"""{"seasonNumber":{{s.Number}},"status":{{s.Status}}}"""))}}}]}}""";

    private async Task ConnectSeerr()
    {
        Config.SeerrUrl = "http://seerr";
        _answers["/api/v1/request"] = Requests();
        await Sync();
    }

    private Task Sync() => _services.GetRequiredService<RequestSources>().SyncAsync(default);

    private BaseItem Add(BaseItem item, string name, int year, string tmdb)
    {
        item.Id = Guid.NewGuid();
        item.Name = name;
        item.ProductionYear = year;
        item.ProviderIds = new Dictionary<string, string> { ["Tmdb"] = tmdb };
        _library.Add(item);
        return item;
    }

    private void Hide(BaseItem item) => _hidden.Add(item.Id);

    private IReadOnlyList<BaseItem> Search(InternalItemsQuery query) => _library
        .Where(i => query.IncludeItemTypes.Contains(i.GetBaseItemKind()))
        .Where(i => query.User is null || !_hidden.Contains(i.Id))
        .Where(i => query.SearchTerm is null || i.Name.Contains(query.SearchTerm, StringComparison.OrdinalIgnoreCase))
        .Where(i => query.HasAnyProviderId is not { Count: > 0 } ids || ids.Any(p => i.ProviderIds.GetValueOrDefault(p.Key) == p.Value))
        .ToList();

    private UserController AsAlice()
    {
        var controller = _services.GetRequiredService<UserController>();
        var identity = new ClaimsIdentity([new Claim("Jellyfin-UserId", _alice.Id.ToString("N"))]);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
        return controller;
    }

    private ActionResult<object> Wish(string title) => AsAlice().AddWish(new WishRequest(title, "movie", null, null));

    /// <summary>What the web page gets: theme, popup style, and the parts of it that the user picked.</summary>
    private (string? Theme, string? Layout, string? OwnTheme, string? OwnLayout, string? Accent, bool Popups) Look()
    {
        var look = JsonSerializer.SerializeToElement(AsAlice().Me().Value).GetProperty("appearance");
        return (look.GetProperty("theme").GetString(), look.GetProperty("layout").GetString(), look.GetProperty("ownTheme").GetString(),
            look.GetProperty("ownLayout").GetString(), look.GetProperty("accent").GetString(), look.GetProperty("popups").GetBoolean());
    }

    public class Proxy : DispatchProxy
    {
        public Func<MethodInfo, object?[], object?> Answer { get; set; } = (_, _) => null;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Answer(targetMethod!, args ?? []);
    }

    private sealed class Handler(Dictionary<string, string> answers) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = answers.GetValueOrDefault(request.RequestUri!.AbsolutePath);
            return answer == "crash"
                ? throw new NotSupportedException("unexpected")
                : Task.FromResult(new HttpResponseMessage(answer is null ? HttpStatusCode.InternalServerError : HttpStatusCode.OK) { Content = new StringContent(answer ?? "{}") });
        }
    }
}
