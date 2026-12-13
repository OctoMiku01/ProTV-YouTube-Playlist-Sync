# ProTV YouTube Playlist Sync

> [!WARNING]
> **AI disclaimer:** The code of this tool was written by AI (Claude, by Anthropic). The author directs what it does
> and tests it in the Unity editor, but does not review the code itself. Please report problems as an issue.
>
> This tool is mainly made for private use. You are welcome to try it, but it comes without any promise of support.

A Unity editor tool for VRChat worlds that keeps ProTV (`dev.architech.protv`) playlists in sync with YouTube playlists.
You pick which ProTV playlist follows which YouTube playlist, and the tool fetches the current videos before every
VRChat upload. No more running ProTV's playlist generator and importing the file by hand.

The editor UI is in German.

## Why it still needs an upload

VRChat only plays URLs of the type `VRCUrl`, and Udon cannot create one from text at runtime. A world cannot read a
playlist from the web and play new videos from it. Playlist entries have to be baked into the world when it is
built. This tool automates that baking step; the upload itself stays.

## Requirements

- VRChat Worlds SDK (tested with 3.11.0-beta.3)
- ProTV 3 (tested with 3.0.0-beta.29.4)
- Windows. The tool uses the `yt-dlp-full` executable in your user folder, the same one ProTV's
  *Generate Playlist from Youtube* downloads. If it is missing, the tool downloads it.

## Installation

Copy the three files from `Editor/` into a folder named `Editor` in your project, for example `Assets/Editor/`.

The folder must not belong to an assembly definition (`.asmdef`). The scripts use ProTV editor members that ProTV
only exposes to Unity's default editor assembly, `Assembly-CSharp-Editor`.

## Usage

Open **Tools → YouTube Playlist Sync → YouTube-Playlists verwalten …**.

- Every ProTV playlist in the open scene gets a box. Tick it and paste a YouTube playlist link (anything with
  `list=…`) or just the playlist ID.
- **Jetzt synchronisieren** fetches one playlist, **Alle aktivierten synchronisieren** fetches all ticked ones.
- **Vor jedem VRChat-Upload automatisch synchronisieren** (on by default) does the same right before the VRChat SDK
  builds the world. A failed fetch does not block the upload; the playlist keeps its previous entries.
- The box shows the YouTube title, the last sync time and the result (added and removed videos, or the error).

**Tools → YouTube Playlist Sync → Playlists von YouTube aktualisieren** syncs all ticked playlists without opening the
window.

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

## License

[MIT](LICENSE)
