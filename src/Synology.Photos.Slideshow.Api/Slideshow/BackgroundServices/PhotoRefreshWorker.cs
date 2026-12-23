using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Synology.Photos.Slideshow.Api.Configuration;
using Synology.Photos.Slideshow.Api.Slideshow.Hubs;
using Synology.Photos.Slideshow.Api.Slideshow.Messaging;

namespace Synology.Photos.Slideshow.Api.Slideshow.BackgroundServices;

public sealed partial class PhotoRefreshWorker : BackgroundService
{
    private readonly IPhotoRefreshSignalChannel _signalChannel;
    private readonly IOptionsMonitor<PhotoChangeOptions> _photoChangeOptions;
    private readonly IHubContext<SlideshowHub, ISlideshowHub> _hubContext;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PhotoRefreshWorker> _logger;

    public PhotoRefreshWorker(
        IPhotoRefreshSignalChannel signalChannel,
        IOptionsMonitor<PhotoChangeOptions> photoChangeOptions,
        IHubContext<SlideshowHub, ISlideshowHub> hubContext,
        TimeProvider timeProvider,
        ILogger<PhotoRefreshWorker> logger)
    {
        _signalChannel = signalChannel;
        _photoChangeOptions = photoChangeOptions;
        _hubContext = hubContext;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Notifies clients after a quiet period following deletions and favorite toggles.
    /// Each new signal restarts the debounce delay.
    /// </summary>
    /// <param name="stoppingToken">Triggered when the application host is performing a graceful shutdown.</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PhotoRefreshWorker started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 1. Wait for a signal that photos changed
                if (!await _signalChannel.WaitToReadAsync(stoppingToken))
                    break;

                var senderConnectionIds = new HashSet<string?>();
                DrainSignals(senderConnectionIds);

                // 2. Debounce: Wait for a period of silence
                var debounceDelay = TimeSpan.FromSeconds(_photoChangeOptions.CurrentValue.DebounceDelayInSeconds);
                LogChangeDetectedWaitingDelaySecondsForSilence(debounceDelay.TotalSeconds);

                while (!stoppingToken.IsCancellationRequested)
                {
                    using var delayCts = new CancellationTokenSource(debounceDelay, _timeProvider);
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, delayCts.Token);

                    try
                    {
                        // If another signal arrives during the delay, we reset the timer
                        if (!await _signalChannel.WaitToReadAsync(timeoutCts.Token))
                            break;

                        DrainSignals(senderConnectionIds);
                        _logger.LogDebug("New refresh signal detected during debounce. Resetting timer.");
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Timeout reached, we have silence
                        break;
                    }
                }

                if (stoppingToken.IsCancellationRequested)
                    break;

                // 3. Notify clients
                _logger.LogInformation("Debounce timer expired. Triggering gallery and slideshow refresh.");
                await NotifyClients(senderConnectionIds);
            }
            catch (OperationCanceledException)
            {
                // Stopping token triggered
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in PhotoRefreshWorker");
            }
        }

        _logger.LogInformation("PhotoRefreshWorker stopped");
    }

    private void DrainSignals(HashSet<string?> senderConnectionIds)
    {
        while (_signalChannel.TryRead(out var connectionId))
        {
            senderConnectionIds.Add(string.IsNullOrWhiteSpace(connectionId) ? null : connectionId);
        }
    }

    /// <summary>
    /// Excludes the requester when every change in the batch came from the same known connection.
    /// </summary>
    private async Task NotifyClients(HashSet<string?> senderConnectionIds)
    {
        var clients = senderConnectionIds.Count == 1 && senderConnectionIds.Single() is { } connectionId
            ? _hubContext.Clients.AllExcept(connectionId)
            : _hubContext.Clients.All;

        await clients.RefreshSlideshow();
        await clients.RefreshGallery();
    }

    [LoggerMessage(LogLevel.Debug, "Refresh signal detected. Waiting {Delay} seconds for silence...")]
    partial void LogChangeDetectedWaitingDelaySecondsForSilence(double delay);
}
