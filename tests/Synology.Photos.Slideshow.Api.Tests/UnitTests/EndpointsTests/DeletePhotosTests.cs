using Microsoft.AspNetCore.Http;
using NSubstitute;
using Synology.Photos.Slideshow.Api.Slideshow.Endpoints;
using Synology.Photos.Slideshow.Api.Slideshow.Endpoints.Request;
using Synology.Photos.Slideshow.Api.Slideshow.Endpoints.Request.Validators;
using Synology.Photos.Slideshow.Api.Slideshow.Endpoints.Response;
using Synology.Photos.Slideshow.Api.Slideshow.Messaging;
using Synology.Photos.Slideshow.Api.Slideshow.Services;

namespace Synology.Photos.Slideshow.Api.Tests.UnitTests.EndpointsTests;

public class DeletePhotosTests
{
    [Test]
    public async Task Assert_PostAsync_Queues_A_Refresh_For_A_Successful_Delete()
    {
        var photosService = Substitute.For<IPhotosService>();
        var fileProcessor = Substitute.For<IFileProcessor>();
        var channel = new PhotoRefreshSignalChannel();
        var request = new DeletePhotosRequest(["photo.webp"], "connection-1");
        IReadOnlyList<SlideResponse> slides = [new("/slideshow/photo.webp", "", "", "")];
        photosService.GetSlides(true, CancellationToken.None).Returns(Task.FromResult(slides));

        var result = await DeletePhotos.PostAsync(
            request, photosService, fileProcessor, channel, new DeletePhotosRequestValidator(), CancellationToken.None);

        await Assert.That((result as IStatusCodeHttpResult)?.StatusCode).IsEqualTo(StatusCodes.Status200OK);
        await fileProcessor.Received(1).DeletePhotos(
            Arg.Is<IList<string>>(photos => photos.SequenceEqual(request.PhotoNames)), CancellationToken.None);
        await Assert.That(channel.TryRead(out var connectionId)).IsTrue();
        await Assert.That(connectionId).IsEqualTo(request.SignalRConnectionId);
        await Assert.That(channel.TryRead(out _)).IsFalse();
    }
}
