namespace Synology.Photos.Slideshow.Api.Slideshow.Endpoints.Request;

public record DeletePhotosRequest
(
    IList<string> PhotoPaths,
    string? SignalRConnectionId
);
