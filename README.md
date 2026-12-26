# Jellyfin Watched Video Replacement

A Jellyfin plugin that replaces old watched movie and episode files with a configurable placeholder file.

## Features

- Select watched movies, episodes, or both.
- Replace media after a configurable number of days since it was last played.
- Optionally exclude favorites and items currently being played.
- Dry-run mode is enabled by default.

## Compatibility

- Jellyfin 12.0
- .NET 10

## Installation

1. In Jellyfin, open **Dashboard > Plugins > Repositories** and add this repository:

   ```
   https://raw.githubusercontent.com/Ryas-Yusenda/jellyfin-watched-replacement/master/catalog.json
   ```

2. Find **Watched Video Replacement** in the plugin catalog and select **Install**.
3. Restart Jellyfin when prompted.

## Configuration and use

1. Open **Dashboard > Plugins > Watched Video Replacement**.
2. Select the Jellyfin user whose watched history will be checked.
3. Choose a placeholder video file. It will be uploaded to the Jellyfin server (maximum size: 1 GiB), and its server path will be filled in when the upload completes.
4. Select **Movies** and/or **Episodes** using the checkboxes, then set the minimum number of days since last played. Favorites and active playback are protected by default.
5. Select **Save** after the upload and configuration are complete.
6. Keep **Dry-run** enabled for the first run. Run **Replace old watched videos** from **Dashboard > Scheduled Tasks** and review the task log.
7. Disable **Dry-run** only when you are ready to replace eligible media files, then run the task again.

Replacement changes the media file on disk. The original is kept as a temporary backup during the operation and removed after a successful replacement, so test with dry-run before disabling it.
