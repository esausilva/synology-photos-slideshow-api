namespace Synology.Photos.Slideshow.Api.Slideshow.Services;

public interface IFileProcessor
{
    Task CleanDownloadDirectory(CancellationToken cancellationToken);
    Task ProcessZipFile(CancellationToken cancellationToken);
    Task<IReadOnlySet<string>> DeletePhotos(IList<string> photosToDelete, CancellationToken cancellationToken);
    Task<string?> ToggleFavorite(string photoName, bool isFavorite, CancellationToken cancellationToken);
}
