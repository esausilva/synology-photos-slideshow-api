using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Synology.Photos.Slideshow.Api.Configuration;
using Synology.Photos.Slideshow.Api.Slideshow.BackgroundServices;
using Synology.Photos.Slideshow.Api.Slideshow.Hubs;
using Synology.Photos.Slideshow.Api.Slideshow.Messaging;
using Synology.Photos.Slideshow.Api.Tests.Extensions;

namespace Synology.Photos.Slideshow.Api.Tests.UnitTests.BackgroundServicesTests;

public class PhotoRefreshWorkerTests
{
    [Test]
    [Arguments("requester", true)]
    [Arguments("other-client", false)]
    [Arguments(null, false)]
    public async Task Assert_Worker_Resets_The_Delay_And_Batches_Refreshes(string? secondSender, bool excludeRequester)
    {
        var channel = new ObservedRefreshChannel();
        var clock = new FakeTimeProvider();
        var options = new OptionsMonitorStub<FavoritesWatcherOptions>(new() { DebounceDelayInSeconds = 5 });
        var hubContext = Substitute.For<IHubContext<SlideshowHub, ISlideshowHub>>();
        var allClients = Substitute.For<ISlideshowHub>();
        var otherClients = Substitute.For<ISlideshowHub>();
        hubContext.Clients.All.Returns(allClients);
        hubContext.Clients.AllExcept(Arg.Is<IReadOnlyList<string>>(ids => ids.SequenceEqual(new[] { "requester" })))
            .Returns(otherClients);

        using var worker = new PhotoRefreshWorker(
            channel, options, hubContext, clock, NullLogger<PhotoRefreshWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);

        try
        {
            await channel.WaitForReadAsync();
            await channel.PublishAsync("requester");
            await channel.WaitForReadAsync();

            clock.Advance(TimeSpan.FromSeconds(3));
            await channel.PublishAsync(secondSender);
            var restartedTimer = await channel.WaitForReadAsync();

            clock.Advance(TimeSpan.FromSeconds(2));
            await Assert.That(restartedTimer.IsCancellationRequested).IsFalse();
            await allClients.DidNotReceive().RefreshSlideshow();
            await otherClients.DidNotReceive().RefreshSlideshow();

            clock.Advance(TimeSpan.FromSeconds(3));
            await channel.WaitForReadAsync();

            var recipients = excludeRequester ? otherClients : allClients;
            var excluded = excludeRequester ? allClients : otherClients;
            await recipients.Received(1).RefreshSlideshow();
            await recipients.Received(1).RefreshGallery();
            await excluded.DidNotReceive().RefreshSlideshow();
            await excluded.DidNotReceive().RefreshGallery();
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private sealed class ObservedRefreshChannel : IPhotoRefreshSignalChannel
    {
        private readonly PhotoRefreshSignalChannel _signals = new();
        private readonly Channel<CancellationToken> _reads = Channel.CreateUnbounded<CancellationToken>();

        public ValueTask PublishAsync(string? connectionId, CancellationToken cancellationToken = default) =>
            _signals.PublishAsync(connectionId, cancellationToken);

        public ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
        {
            var pendingRead = _signals.WaitToReadAsync(cancellationToken);
            _reads.Writer.TryWrite(cancellationToken);
            return pendingRead;
        }

        public bool TryRead(out string? connectionId) => _signals.TryRead(out connectionId);

        public Task<CancellationToken> WaitForReadAsync() =>
            _reads.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }
}
