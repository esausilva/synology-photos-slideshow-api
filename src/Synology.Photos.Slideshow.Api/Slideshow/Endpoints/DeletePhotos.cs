using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Synology.Photos.Slideshow.Api.Constants;
using Synology.Photos.Slideshow.Api.Extensions;
using Synology.Photos.Slideshow.Api.Slideshow.Endpoints.Request;
using Synology.Photos.Slideshow.Api.Slideshow.Messaging;
using Synology.Photos.Slideshow.Api.Slideshow.Services;

namespace Synology.Photos.Slideshow.Api.Slideshow.Endpoints;

public static class DeletePhotos
{
    public static async Task<IResult> PostAsync([FromBody] DeletePhotosRequest request,
        IPhotosService photosService, 
        IFileProcessor fileProcessor,
        IPhotoRefreshSignalChannel signalChannel,
        IValidator<DeletePhotosRequest> validator,
        CancellationToken cancellationToken)
    {
        var validationResult = await validator.ValidateAsync(request, cancellationToken);

        if (!validationResult.IsValid)
            return Results.ValidationProblem(validationResult.BuildValidationErrors());

        var slides = await photosService.GetSlides(includeThumbnails: true, cancellationToken);
        var slideUrls = slides.Select(slide => slide.RelativeUrl).ToHashSet(StringComparer.Ordinal);
        var photosToDelete = request.PhotoPaths
            .Where(path => slideUrls.Contains($"{SlideshowConstants.BaseRoute}/{path}"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (photosToDelete.Count == 0)
            return Results.NotFound();

        var deletedPhotos = await fileProcessor.DeletePhotos(photosToDelete, cancellationToken);
        if (deletedPhotos.Count == 0)
            return Results.NotFound();

        await signalChannel.PublishAsync(request.SignalRConnectionId);

        var unmatchedPhotos = request.PhotoPaths.Where(path => !deletedPhotos.Contains(path)).ToList();
        return Results.Ok(new { unmatchedPhotos });
    }
}
