namespace Synology.Photos.Slideshow.Api.Configuration;

public record PhotoChangeOptions
{
    public int DebounceDelayInSeconds { get; init; } = 10;
}
