# PROJECT AGENTS

NOTE TO AI: CLAUDE.md is a symlink to this file. When modifying this file, preserve all sections, including those intended for other AI tools. Do not overwrite the entire file; only edit relevant sections and specify if the operation is unique to which AI tool.

## Project Overview

.NET 10 ASP.NET Core API that downloads random photos from a Synology NAS, converts them to WebP format, and serves them for a slideshow client. Uses SignalR for real-time client notifications, Hangfire for scheduled background jobs, and channel-based workers for async photo/thumbnail processing.

## Build & Run Commands

```bash
# Build
dotnet build

# Run (HTTP: 5097, HTTPS: 7078 in dev)
dotnet run --project src/Synology.Photos.Slideshow.Api

# Docker (includes Redis)
docker-compose -f docker-compose.yaml -f docker-compose.local.yaml up -d --build
```

## Docker

```bash
# Local — run when developing/testing locally
docker-compose -f docker-compose.yaml -f docker-compose.local.yaml build
docker-compose -f docker-compose.yaml -f docker-compose.local.yaml up -d

# To deploy — run when pushing to Docker Hub
docker-compose build
docker push esausilva/synology.photos.slideshow.api:latest
```

## Release Tags

Use a `vMAJOR.MINOR.PATCH` tag. Bump the patch version for fixes, the minor version for backward-compatible features, or the major version for breaking changes.

From this repo, fetch the existing tags and confirm that `origin/main` points to the commit you want to release.

```bash
git fetch --tags origin
git tag --list 'v*.*.*' --sort=-version:refname
git log -1 --oneline origin/main
```

Review the commits from the preceding release tag through `origin/main`. Write a plain-text annotation in `tag-message.txt` using the `v1.0.0` tag format. Start with `Release vX.Y.Z - Short Release Summary`, add a brief overview, then list the changes in dash bullets under `Key Features & Highlights:`. Keep the annotation emoji-free.

```text
Release v1.2.3 - Short Release Summary

Briefly summarize what shipped in this release.

Key Features & Highlights:
- Feature or fix: Describe the change and its impact.
- Deployment or maintenance: Summarize related updates if applicable.
```

Replace the example version with the selected version in both the annotation and the commands. Create the annotated tag from the message file and review its contents before pushing.

```bash
release_tag=v1.2.3
git tag -a "$release_tag" origin/main -F tag-message.txt
git tag --list --format='%(contents)' "$release_tag"
git push origin "refs/tags/$release_tag"
```

Pushing a tag matching `v*.*.*` starts the **Build and Publish Docker Image** workflow. It builds `linux/amd64` and `linux/arm64` images from the tagged commit and publishes them to Docker Hub as `esausilva/synology.photos.slideshow.api`. For a stable tag such as `v1.2.3`, the image tags are `1.2.3`, `1.2`, `1`, and `latest`. [Workflow configuration](.github/workflows/docker-publish.yml)

Check the run for the tag in GitHub **Actions** and confirm that it succeeds before publishing the [GitHub release notes](#github-release-notes).

## GitHub Release Notes

Use the latest pushed release tag as the target and the preceding release tag on the same history as the comparison base. Review the full commit range and inspect the diff so the notes cover all changes that shipped, including fixes, features, dependencies, deployment, and documentation. Replace both example tags with the actual tags.

```bash
git fetch --tags origin
previous_tag=v1.1.0
release_tag=v1.2.3
git log --format='%h %s%n%b' "${previous_tag}..${release_tag}"
git diff --stat "$previous_tag" "$release_tag"
```

Use a title in the form `vX.Y.Z - Short Release Summary`. Follow the headings and bold bullet labels from the [v1.0.0 release](https://github.com/esausilva/synology-photos-slideshow-api/releases/tag/v1.0.0). Keep the title and body emoji-free. Group related changes in the bullets and use the actual version without the leading `v` in the versioned Docker pull command.

When a release contains breaking changes, include `## Breaking Changes` immediately after `## Overview`. Explain what existing users must change when upgrading, such as request fields, configuration keys, runtime versions, or deployment steps.

````markdown
## Overview

Summarize the release in a short paragraph.

## Breaking Changes

Include this section only when the release contains breaking changes. Describe the impact and the steps to upgrade.

## Key Capabilities

* **Change summary**: Describe the change and its impact.

## Docker Image

The image is available on Docker Hub.

```bash
docker pull esausilva/synology.photos.slideshow.api:1.2.3
docker pull esausilva/synology.photos.slideshow.api:latest
```
````

After the Docker publish workflow succeeds, save the reviewed notes to a Markdown file and publish them using the existing tag. Replace the example title and file path as needed.

```bash
release_title="$release_tag - Short Release Summary"
gh release create "$release_tag" --verify-tag --title "$release_title" --notes-file release-notes.md
```

## Testing

Unit tests are written using **TUnit** and **NSubstitute**.

```bash
# Run all tests
dotnet test

# Run tests with code coverage
dotnet test --collect "Code Coverage"

dotnet test -- --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml                                                                                                                                                     
dotnet reportgenerator \
-reports:"tests/Synology.Photos.Slideshow.Api.Tests/bin/Debug/net10.0/TestResults/coverage.cobertura.xml" \
-targetdir:"coverage-report" \
-reporttypes:"Html;TextSummary" \
-assemblyfilters:"+Synology.Photos.Slideshow.Api" \
-filefilters:"-**/obj/**;-**/*.generated.cs;-**/*.g.cs"
```

Tests are located in `tests/Synology.Photos.Slideshow.Api.Tests/UnitTests/` and organized by component: `AuthTests`, `ExtensionsTests`, `MessagingTests`, `ProvidersTests`, `ServicesTests`, and `ValidatorsTests`.

## Commit Messages

- Start with a concise, imperative subject that describes the change. Use a plain subject such as `Automate thumbnail deletion in FileProcessor`.
- For multi-part changes, leave a blank line after the subject and summarize the key changes in a `-` bullet list. A subject alone is enough for a simple change.
- Omit all Git trailers, including `Co-Authored-By` and `Signed-off-by`.

## Architecture

For a detailed breakdown of call flows and component interactions, see [Architecture Overview](docs/architecture.md).

```mermaid
graph TD
    Client[Slideshow Client]
    API[ASP.NET Core API]
    NAS[Synology NAS]
    FS[Local File System]
    SignalR[SignalR Hub]
    
    subgraph Background Processing
        PhotoChannel[Photo Processing Channel]
        ThumbChannel[Thumbnail Processing Channel]
        PhotoWorker[Photo Processing Worker]
        ThumbWorker[Thumbnail Processing Worker]
        FavWorker[Favorites Folder Watcher]
        FavRefreshChannel[Favorites Refresh Signal Channel]
        FavRefreshWorker[Favorites Refresh Worker]
        Hangfire[Hangfire Scheduled Job]
    end

    Client -->|HTTP Request| API
    API -->|Search & Download| NAS
    API -->|Extract| FS
    API -->|Publish| PhotoChannel
    API -->|Move Favorites| FS
    API -->|Publish| FavRefreshChannel
    API -->|Return 204| Client

    FavWorker -->|Monitor| FS
    FavWorker -->|Convert & Notify| SignalR

    FavRefreshWorker -->|Read| FavRefreshChannel
    FavRefreshWorker -->|Notify| SignalR

    PhotoWorker -->|Read| PhotoChannel
    PhotoWorker -->|Convert WebP| FS
    PhotoWorker -->|Publish| ThumbChannel
    PhotoWorker -->|Notify| SignalR

    ThumbWorker -->|Read| ThumbChannel
    ThumbWorker -->|Generate Thumbnails| FS
    ThumbWorker -->|Notify| SignalR

    Hangfire -->|Execute| API
    SignalR -.->|Real-time Updates| Client
```

### Request Flow

HTTP requests → CORS → `GlobalExceptionHandlerMiddleware` → `SynologyAuthenticationMiddleware` (extracts Synology auth token into HttpContext feature) → Minimal API endpoints under `/photos` group.

Photo download is async: endpoint queues work into a `System.Threading.Channels` unbounded channel → `PhotoProcessingWorker` / `ThumbnailProcessingWorker` (hosted services) consume and process → SignalR hub (`/hubs/slideshow`) notifies clients when done.

### Key Directories (under `src/Synology.Photos.Slideshow.Api/`)

- **Slideshow/Endpoints/** — Minimal API endpoint handlers (`GetSlides`, `DownloadPhotos`, `DeletePhotos`, `Thumbnails`, `ToggleFavorite`)
- **Slideshow/Services/** — Core business logic: NAS search, file download/extraction, WebP conversion, EXIF metadata, geolocation
- **Slideshow/BackgroundServices/** — Channel consumers (`PhotoProcessingWorker`, `ThumbnailProcessingWorker`, `PhotoRefreshWorker`) and directory monitors (`FavoritesFolderWatcherWorker`) with Polly retry. `PhotoRefreshWorker` debounces refresh notifications after photo deletions and favorite toggles.
- **Slideshow/Jobs/** — Hangfire scheduled job (`PhotoDownloadJob`) for weekly auto-downloads
- **Slideshow/Messaging/** — Channel abstractions (`IPhotoProcessingChannel`, `IPhotoThumbnailProcessingChannel`, `IPhotoRefreshSignalChannel`)
- **Slideshow/Auth/** — Two auth patterns: `ISynologyAuthenticationContext` (scoped, from HTTP context) and `IBackgroundJobSynologyAuthentication` (transient, re-authenticates for background jobs)
- **Extensions/** — Service registration (`ConfigurationExtensions`), route mapping (`ConfigureEndpointsExtensions`), Hangfire setup
- **Configuration/** — Options classes bound from `appsettings.json` sections

### Patterns & Conventions

- **Prefer .NET 10 and C# 14 compatible code and features**
- **Follow clean code best practices** (e.g., Single Responsibility Principle, descriptive naming, extracting complex logic into helper methods)
- **FluentResults** `Result<T>` pattern for service-layer error handling (not exceptions)
- **FluentValidation** for request validation
- **Options pattern** with validation for all configuration sections
- **High-performance logging** via `[LoggerMessage]` partial methods (compile-time generated)
- **Serilog** structured JSON logging to `./logs/` with daily rolling files
- **HybridCache** (in-memory + optional Redis) for geolocation results
- **SixLabors.ImageSharp** for image processing: WebP encoding (75% quality photos, 60% thumbnails), EXIF extraction, auto-orientation, metadata stripping on thumbnails
- **Conditional Mocking**: `GoogleLocationService` is swapped for `GoogleLocationServiceMock` in `DEBUG` mode if `GoogleMapsOptions.EnableMocks` is true.

### SignalR Client Methods

`RefreshSlideshow`, `PhotoProcessingError`, `RefreshGallery`, `ThumbnailsProcessingError` — all invoked from hub at `/hubs/slideshow`.

### API Endpoints

| Method | Route | Purpose |
|--------|-------|---------|
| GET | `/photos/download` | Trigger async photo download (returns 204) |
| GET | `/photos/slides` | Get photo metadata with URLs, dates, locations |
| GET | `/photos/thumbnails` | Get thumbnail relative URLs |
| POST | `/photos/bulk-delete` | Delete photos by case-sensitive relative paths in `photoPaths` |
| POST | `/photos/favorite` | Move a photo in or out of the favorites folder |
| GET | `/jobs` | Hangfire dashboard |

### Storage

No database — file system is the persistent store. Photos saved to `/app/slides` (configurable via `SynoApiOptions:DownloadAbsolutePath`). Hangfire uses in-memory storage.

### Configuration

Key `appsettings.json` sections include `UriBase` (NAS connection), `SynologyUser` (credentials), `SynoApiOptions` (search folders, download count/path), `ThirdPartyServices` (feature flags for geolocation/Redis), `GoogleMapsOptions` (geocoding API), `PhotoDownloadScheduledJobOptions` (weekly job schedule with timezone), and `PhotoChangeOptions` (debounce for favorites-folder additions and SignalR refreshes after photo deletions and favorite toggles).

### No Authentication

API is designed for local network use only. CORS allows all origins.
