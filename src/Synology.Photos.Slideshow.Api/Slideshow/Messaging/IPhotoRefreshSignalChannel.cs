namespace Synology.Photos.Slideshow.Api.Slideshow.Messaging;

public interface IPhotoRefreshSignalChannel
{
    ValueTask PublishAsync(string? signalRConnectionId, CancellationToken cancellationToken = default);
    ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default);
    bool TryRead(out string? signalRConnectionId);
}
