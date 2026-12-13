# ProTV YouTube Playlist Sync

> [!WARNING]
> **AI disclaimer:** The code of this tool was written by AI (Claude, by Anthropic). The author directs what it does
> and tests it in the Unity editor, but does not review the code itself. Please report problems as an issue.
>
> This tool is mainly made for private use. You are welcome to try it, but it comes without any promise of support.

A Unity editor tool for VRChat worlds that keeps ProTV (`dev.architech.protv`) playlists in sync with YouTube
playlists. You pick which ProTV playlist follows which YouTube playlist, and the tool fetches the current videos
before every VRChat upload. No more running ProTV's playlist generator and importing the file by hand.

## Why it still needs an upload

VRChat only plays URLs of the type `VRCUrl`, and Udon cannot create one from text at runtime. A world cannot read a
playlist from the web and play new videos from it. Playlist entries have to be baked into the world when it is
built. This tool automates that baking step; the upload itself stays.

## Requirements

- VRChat Worlds SDK 3.7 or newer (tested with 3.11.0-beta.3)
- ProTV 3 (tested with 3.0.0-beta.31)
- Windows. The tool uses the `yt-dlp-full` executable in your user folder, the same one ProTV's
  *Generate Playlist from Youtube* downloads. If it is missing, the tool downloads it.

## Installation

### VRChat Creator Companion (recommended)

1. Add the repository: open **[vpm.mikubeam.de](https://vpm.mikubeam.de)** and click *Add to VCC*, or add this URL
   under **Settings → Packages → Add Repository**:
   ```
   https://vpm.mikubeam.de/index.json
   ```
2. In your world project, add **ProTV YouTube Playlist Sync**.

ProTV itself comes from ArchiTech's own repository. If the Creator Companion cannot find `dev.architech.protv`, add
that repository first.

### Manually

Download the zip of the latest [release](https://github.com/OctoMiku01/ProTV-YouTube-Playlist-Sync/releases) and
extract it into `Packages/io.github.octomiku01.protv-youtube-playlist-sync/` of your project.

## Usage

Open **Tools → YouTube Playlist Sync → Manage YouTube Playlists…**.

- Every ProTV playlist in the open scene gets a box. Tick it and paste a YouTube playlist link (anything with
  `list=…`) or just the playlist ID.
- **Sync Now** fetches one playlist, **Sync All Enabled** fetches all ticked ones.
- **Sync automatically before every VRChat upload** (on by default) does the same right before the VRChat SDK builds
  the world. A failed fetch does not block the upload; the playlist keeps its previous entries.
- The box shows the YouTube title, the last sync time and the result (added and removed videos, or the error).

**Tools → YouTube Playlist Sync → Sync All Playlists Now** syncs all ticked playlists without opening the window.

## How it works

- yt-dlp reads the YouTube playlist (`--flat-playlist -J`). yt-dlp updates itself once per editor session, since old
  versions stop working with YouTube.
- Private and deleted videos are skipped.
- The result is written as a ProTV `.playlist` file and imported with ProTV's own importer
  (`PlaylistEditor.UnPickle`). The playlist is set to *In Project* mode with that file as its source.
  - If the playlist's current file already belongs to the same YouTube playlist (`… [PLAYLIST_ID].playlist`), it is
    overwritten.
  - Otherwise a new file is created in `Assets/YouTube Playlists/`, named like ProTV's generator does:
    `Playlist - <title> [<id>].playlist`.
- Which playlist follows which YouTube playlist is stored in `ProjectSettings/YouTubePlaylistSync.asset`, not in the
  scene, so it is never uploaded with the world.
- On first use, playlists whose current file name contains a YouTube playlist ID are linked to it automatically.

## Releasing (maintainers)

Raise `version` in `package.json`, add a section to `CHANGELOG.md`, then push a tag `v<version>`. The release
workflow builds the zip and creates the GitHub release. The [VCC listing](https://github.com/OctoMiku01/vpm) picks up
the new version on its next build (every 6 hours, or run its workflow by hand).

## License

[MIT](LICENSE)
