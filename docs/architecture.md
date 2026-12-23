# Architecture Overview

The Synology Photos Slideshow API follows a decoupled architecture using background workers and channels for long-running photo processing tasks.

## System Architecture

```mermaid
graph TD
    Client[Slideshow Client]
    API[ASP.NET Core API]
    MW[Authentication Middleware]
    EP[Endpoints]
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
    API --> MW
    MW --> EP
    
    EP -->|Search & Download Zip| NAS
    EP -->|Extract & Flatten| FS
    EP -->|Publish| PhotoChannel
    EP -->|Move Favorites| FS
    EP -->|Publish| FavRefreshChannel
    EP -->|Return 204/Metadata| Client

    FavWorker -->|Monitor| FS
    FavWorker -->|Convert & Thumbnail| FS
    FavWorker -->|Notify| SignalR

    FavRefreshWorker -->|Read| FavRefreshChannel
    FavRefreshWorker -->|Notify| SignalR

    PhotoWorker -->|Read| PhotoChannel
    PhotoWorker -->|Convert WebP| FS
    PhotoWorker -->|Notify| SignalR
    PhotoWorker -->|Publish| ThumbChannel

    ThumbWorker -->|Read| ThumbChannel
    ThumbWorker -->|Generate Thumbnails| FS
    ThumbWorker -->|Notify| SignalR

    Hangfire -->|Execute| EP
    SignalR -.->|Real-time Updates| Client
```

---

## Call Flows

### 1. Download Photos (`GET /photos/download`)

This flow handles the initial discovery, download, and asynchronous processing of photos.

```mermaid
sequenceDiagram
    participant Client
    participant EP as DownloadPhotos Endpoint
    participant NAS as Synology NAS
    participant FS as Local File System
    participant Ch as PhotoProcessingChannel
    participant Worker as PhotoProcessingWorker
    participant ThumbCh as PhotoThumbnailProcessingChannel
    participant ThumbWorker as ThumbnailProcessingWorker
    participant Sig as SignalR Hub

    Client->>EP: GET /photos/download
    EP->>NAS: Search Photos
    NAS-->>EP: File List
    EP->>NAS: Download Zip
    NAS-->>EP: Zip File
    EP->>FS: Extract & Flatten Files
    EP->>Ch: Publish Processing Request
    EP-->>Client: 204 No Content
    
    Note over Worker: Background Execution
    Worker->>Ch: Read Message
    Worker->>FS: Convert Photos to WebP (IPhotosService)
    Worker->>Sig: Invoke RefreshSlideshow
    Sig-->>Client: RefreshSlideshow
    Worker->>ThumbCh: Publish Thumbnail Request
    
    Note over ThumbWorker: Background Execution
    ThumbWorker->>ThumbCh: Read Message
    ThumbWorker->>FS: Generate Thumbnails (IPhotosService)
    ThumbWorker->>Sig: Invoke RefreshGallery
    Sig-->>Client: RefreshGallery
```

### 2. Get Photo Slides (`GET /photos/slides`)

Retrieves metadata and locations for currently processed photos.

```mermaid
sequenceDiagram
    participant Client
    participant EP as Slides Endpoint
    participant Svc as PhotosService
    participant FS as Local File System
    participant Cache as HybridCache (Redis)
    participant Google as Google Maps API

    Client->>EP: GET /photos/slides
    EP->>Svc: GetSlides()
    Svc->>FS: List WebP Files
    Svc->>FS: Read EXIF (Date/GPS)
    opt Geolocation Enabled
        Svc->>Cache: GetOrCreateAsync(GPS)
        alt Cache Miss
            Svc->>Google: Reverse Geocode GPS
            Google-->>Svc: City, State
        else Cache Hit
            Cache-->>Svc: City, State
        end
    end
    Svc-->>EP: List of SlideResponse
    EP-->>Client: 200 OK (JSON)
```

### 3. Get Thumbnails (`GET /photos/thumbnails`)

Retrieves the list of available thumbnail URLs.

```mermaid
sequenceDiagram
    participant Client
    participant EP as Thumbnails Endpoint
    participant Svc as PhotosService
    participant FS as Local File System

    Client->>EP: GET /photos/thumbnails
    EP->>Svc: GetThumbnails()
    Svc->>FS: List *__thumb.webp Files
    Svc-->>EP: List of Strings
    EP-->>Client: 200 OK (JSON)
```

### 4. Bulk Delete Photos (`POST /photos/bulk-delete`)

Deletes specific photos from the local cache and queues a debounced refresh.

```mermaid
sequenceDiagram
    participant Client
    participant EP as DeletePhotos Endpoint
    participant Svc as PhotosService
    participant FS as Local File System
    participant Chan as PhotoRefreshSignalChannel
    participant Worker as PhotoRefreshWorker
    participant Sig as SignalR Hub
    participant Others as Other Clients

    Client->>EP: POST /photos/bulk-delete (PhotoPaths, SignalRConnectionId)
    EP->>Svc: GetSlides() to verify existence
    EP->>FS: Delete Files
    EP->>Chan: Publish(SignalRConnectionId)
    EP-->>Client: 200 OK (Unmatched List)
    Worker->>Chan: Read signals
    Worker->>Worker: Wait for the configured quiet period
    Worker->>Sig: Invoke RefreshSlideshow & RefreshGallery
    Sig-->>Others: RefreshSlideshow, RefreshGallery
```

### 5. Scheduled Job (`Hangfire`)

Automated weekly download flow.

```mermaid
sequenceDiagram
    participant Job as PhotoDownloadJob
    participant NAS as Synology NAS
    participant FS as Local File System
    participant Sig as SignalR Hub
    participant Ch as ThumbnailChannel

    Job->>NAS: Authenticate & Search
    Job->>NAS: Download & Extract
    Job->>FS: Convert to WebP
    Job->>Sig: Invoke RefreshSlideshow
    Job->>Ch: Publish Thumbnail Request
```

### 6. Favorites Folder Watcher

Monitors the `favorites/` subfolder, debounces file changes, and converts manually added photos & generates thumbnails.

```mermaid
sequenceDiagram
    participant User as User (DSM/SMB/DS File)
    participant FS as Local File System
    participant Worker as FavoritesFolderWatcherWorker
    participant Chan as SignalChannel (Internal)
    participant Svc as PhotosService
    participant Sig as SignalR Hub
    participant Client as Slideshow Client

    User->>FS: Add/Upload image to favorites/ folder
    Note over Worker: FileSystemWatcher detects file
    Worker->>Chan: Write Signal
    
    Note over Worker: Consumer Loop (Background)
    Worker->>Chan: Read Signal
    Worker->>Worker: Debounce Delay (Wait for silence)
    Worker->>Svc: ProcessPhotos(favoritesPath)
    Svc->>FS: Convert Photos to WebP
    Worker->>Svc: CreateThumbnails(favoritesPath)
    Svc->>FS: Generate Thumbnails
    Worker->>Sig: Invoke RefreshSlideshow
    Sig-->>Client: RefreshSlideshow
```

### 7. Toggle Favorite (`POST /photos/favorite`)

Moves a photo and its thumbnail into or out of the `favorites/` subfolder. Refresh notifications are debounced so consecutive toggles send a single refresh.

```mermaid
sequenceDiagram
    participant Client as Gallery Client
    participant EP as ToggleFavorite Endpoint
    participant FP as FileProcessor
    participant FS as Local File System
    participant Chan as PhotoRefreshSignalChannel
    participant Worker as PhotoRefreshWorker
    participant Sig as SignalR Hub
    participant Others as Other Clients

    Client->>EP: POST /photos/favorite (FileName, IsFavorite, SignalRConnectionId)
    EP->>EP: Validate request
    EP->>FP: ToggleFavorite()
    FP->>FS: Move photo & thumbnail (append -2, -3, ... on collision)
    FP-->>EP: Final file name
    EP->>Chan: Publish(SignalRConnectionId)
    EP-->>Client: 200 OK (FileName)

    Note over Worker: Consumer Loop (Background)
    Worker->>Chan: Read signals
    Worker->>Worker: Debounce Delay (each new signal resets the timer)
    Worker->>Sig: Invoke RefreshSlideshow & RefreshGallery (excluding the single sender)
    Sig-->>Others: RefreshSlideshow, RefreshGallery
```
