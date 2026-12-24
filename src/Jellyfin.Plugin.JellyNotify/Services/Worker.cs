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
            try
            {
                if (requested || DateTime.UtcNow >= nextPoll)
                {
                    await _sources.SyncAsync(stoppingToken).ConfigureAwait(false);
                    nextPoll = DateTime.UtcNow.AddSeconds(Math.Clamp(Plugin.Instance!.Configuration.PollSeconds, 30, 3600));
                }

                if (requested || DateTime.UtcNow >= nextLibraryCheck)
                {
                    _notifier.ProcessPending();
                    _notifier.ProcessWishes();
                    nextLibraryCheck = DateTime.UtcNow.AddSeconds(30);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "JellyNotify background work failed");
            }
        }
    }
}
