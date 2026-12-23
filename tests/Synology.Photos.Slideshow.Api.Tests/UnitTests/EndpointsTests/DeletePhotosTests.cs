using System.Text.Json;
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
        var request = new DeletePhotosRequest(["favorites/photo.webp"], "connection-1");
        IReadOnlyList<SlideResponse> slides =
        [
            new("/slideshow/photo.webp", "", "", ""),
            new("/slideshow/favorites/photo.webp", "", "", "")
        ];
        photosService.GetSlides(true, CancellationToken.None).Returns(Task.FromResult(slides));
        fileProcessor.DeletePhotos(Arg.Any<IList<string>>(), CancellationToken.None)
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "favorites/photo.webp" }));

        var result = await DeletePhotos.PostAsync(
            request, photosService, fileProcessor, channel, new DeletePhotosRequestValidator(), CancellationToken.None);

        await Assert.That((result as IStatusCodeHttpResult)?.StatusCode).IsEqualTo(StatusCodes.Status200OK);
        await fileProcessor.Received(1).DeletePhotos(
            Arg.Is<IList<string>>(photos => photos.SequenceEqual(request.PhotoPaths)), CancellationToken.None);
        await Assert.That(channel.TryRead(out var connectionId)).IsTrue();
        await Assert.That(connectionId).IsEqualTo(request.SignalRConnectionId);
        await Assert.That(channel.TryRead(out _)).IsFalse();
    }

    [Test]
    [Arguments("test.webp", "/slideshow/prefix-test.webp")]
    [Arguments("test.webp", "/slideshow/favorites/test.webp")]
    [Arguments("favorites/Test.webp", "/slideshow/favorites/test.webp")]
    public async Task Assert_PostAsync_Requires_An_Exact_Relative_Path(string requestedPath, string slideUrl)
    {
        var photosService = Substitute.For<IPhotosService>();
        var fileProcessor = Substitute.For<IFileProcessor>();
        var channel = new PhotoRefreshSignalChannel();
        var request = new DeletePhotosRequest([requestedPath], "connection-1");
        IReadOnlyList<SlideResponse> slides = [new(slideUrl, "", "", "")];
        photosService.GetSlides(true, CancellationToken.None).Returns(Task.FromResult(slides));

        var result = await DeletePhotos.PostAsync(
            request, photosService, fileProcessor, channel, new DeletePhotosRequestValidator(), CancellationToken.None);

        await Assert.That((result as IStatusCodeHttpResult)?.StatusCode).IsEqualTo(StatusCodes.Status404NotFound);
        await fileProcessor.DidNotReceive().DeletePhotos(Arg.Any<IList<string>>(), CancellationToken.None);
        await Assert.That(channel.TryRead(out _)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Assert_PostAsync_Uses_The_Actual_Deleted_Photos(bool deletedOnePhoto)
    {
        var photosService = Substitute.For<IPhotosService>();
        var fileProcessor = Substitute.For<IFileProcessor>();
        var channel = new PhotoRefreshSignalChannel();
        var request = new DeletePhotosRequest(["photo.webp", "favorites/photo.webp"], "connection-1");
        IReadOnlyList<SlideResponse> slides =
        [
            new("/slideshow/photo.webp", "", "", ""),
            new("/slideshow/favorites/photo.webp", "", "", "")
        ];
        photosService.GetSlides(true, CancellationToken.None).Returns(Task.FromResult(slides));
        fileProcessor.DeletePhotos(Arg.Any<IList<string>>(), CancellationToken.None)
            .Returns(Task.FromResult<IReadOnlySet<string>>(deletedOnePhoto ? new HashSet<string> { "photo.webp" } : []));

        var result = await DeletePhotos.PostAsync(
            request, photosService, fileProcessor, channel, new DeletePhotosRequestValidator(), CancellationToken.None);

        var expectedStatus = deletedOnePhoto ? StatusCodes.Status200OK : StatusCodes.Status404NotFound;
        await Assert.That((result as IStatusCodeHttpResult)?.StatusCode).IsEqualTo(expectedStatus);
        await Assert.That(channel.TryRead(out _)).IsEqualTo(deletedOnePhoto);
        await Assert.That(channel.TryRead(out _)).IsFalse();

        if (deletedOnePhoto)
        {
            var response = JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value);
            await Assert.That(response.GetProperty("unmatchedPhotos")[0].GetString()).IsEqualTo("favorites/photo.webp");
        }
    }
}
