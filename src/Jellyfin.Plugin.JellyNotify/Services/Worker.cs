using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Regular work: waiting titles, wishes and polling.</summary>
public sealed class Worker : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(10);

    private readonly Notifier _notifier;
    private readonly RequestSources _sources;
    private readonly ILogger<Worker> _logger;
    private readonly SemaphoreSlim _wake = new(0, 1);

    public Worker(Notifier notifier, RequestSources sources, ILogger<Worker> logger)
    {
        _notifier = notifier;
        _sources = sources;
        _logger = logger;
    }

    public void SyncSoon()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already requested.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextPoll = DateTime.UtcNow.AddSeconds(20);
        var nextLibraryCheck = DateTime.UtcNow.AddSeconds(30);
        while (!stoppingToken.IsCancellationRequested)
        {
            var requested = await _wake.WaitAsync(Tick, stoppingToken).ConfigureAwait(false);
            if (requested || DateTime.UtcNow >= nextPoll)
            {
                await RunAsync(() => _sources.SyncAsync(stoppingToken), stoppingToken).ConfigureAwait(false);
                nextPoll = DateTime.UtcNow.AddSeconds(Math.Clamp(Plugin.Instance!.Configuration.PollSeconds, 30, 3600));
            }

            if (requested || DateTime.UtcNow >= nextLibraryCheck)
            {
                await RunAsync(_notifier.ProcessPending, stoppingToken).ConfigureAwait(false);
                await RunAsync(_notifier.ProcessWishes, stoppingToken).ConfigureAwait(false);
                nextLibraryCheck = DateTime.UtcNow.AddSeconds(30);
            }
        }
    }

    private Task RunAsync(Action work, CancellationToken stoppingToken) => RunAsync(
        () =>
        {
            work();
            return Task.CompletedTask;
        },
        stoppingToken);

    /// <summary>A failure must not keep the other work from being done.</summary>
    private async Task RunAsync(Func<Task> work, CancellationToken stoppingToken)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "JellyNotify background work failed");
        }
    }
}
