# ProTV YouTube Playlist Sync

Unity-Editor-Tool für VRChat-Welten als VPM-Paket (`de.mikubeam.protv-youtube-playlist-sync`), das ProTV-Playlists (`dev.architech.protv`) automatisch aus YouTube-Playlists befüllt – manuell oder vor jedem VRChat-Upload. Eigenprojekt (öffentliches Repo `OctoMiku01/ProTV-YouTube-Playlist-Sync`, MIT-Lizenz).

## Tech-Stack & Architektur

- **Plattform & Abhängigkeiten**: Unity `2022.3`, C#, VRChat Worlds SDK (`com.vrchat.worlds >=3.7.0`), ProTV 3 (`dev.architech.protv >=3.0.0-beta.29`), Windows (`yt-dlp-full` im Benutzerprofil).
- **Assembly**: `Editor/YouTubePlaylistSync.Editor.asmdef` (nur `Editor`-Plattform, Namespace `YouTubePlaylistSync`, referenziert ProTV-, ArchiTech-SDK- und UdonSharp-Assemblies).
- **Wichtigste Dateien**:
  - `Editor/YouTubePlaylistUpdater.cs` – Kernlogik: yt-dlp-Aufruf (`--flat-playlist -J`, Auto-Download & einmaliges Session-Update), Erzeugen von `.playlist`-Dateien in `Assets/YouTube Playlists/`, Import über `PlaylistEditor.UnPickle`, VRChat-Pre-Build-Callback (`VRC.SDKBase.Editor.BuildPipeline`) und Menüpunkt `Tools/YouTube Playlist Sync/Sync All Playlists Now`.
  - `Editor/YouTubePlaylistSyncWindow.cs` – Editor-Fenster (`Tools/YouTube Playlist Sync/Manage YouTube Playlists…`) zum Zuordnen und Synchronisieren der Playlists in der offenen Szene.
  - `Editor/YouTubePlaylistSyncSettings.cs` – `ScriptableSingleton`, speichert Zuordnungen und letzten Sync-Status in `ProjectSettings/YouTubePlaylistSync.asset` (nie in der Szene, wird nicht mit der Welt hochgeladen).
  - `package.json` – VPM-Paketmetadaten und `vpmDependencies`.
  - `.github/workflows/release.yml` – baut das Paket-ZIP und erstellt GitHub-Releases bei `v*`-Tags.

## Build, Test & Ausführung

- Das Repo enthält kein eigenständiges CLI-Build-System; Kompilierung und Tests laufen direkt im Unity-Editor eines VRChat-Weltprojekts (Paket unter `Packages/de.mikubeam.protv-youtube-playlist-sync/` bzw. über den VRChat Creator Companion installiert).
- Im Unity-Editor testen über:
  - `Tools → YouTube Playlist Sync → Manage YouTube Playlists…`
  - `Tools → YouTube Playlist Sync → Sync All Playlists Now`
  - Test-Build/Upload über das VRChat SDK (prüft den automatischen Pre-Build-Sync; Fehler beim Abruf dürfen den Upload nicht blockieren).
- `yt-dlp-full` wird unter `%USERPROFILE%\yt-dlp-full` erwartet und bei Fehlen automatisch geladen.

## Branches, Versionierung & Deployment

- **Branch**: `main` (aktueller Stand `v1.0.0`).
- **Release-Ablauf**:
  1. `version` in `package.json` erhöhen.
  2. Passenden Abschnitt `## [<version>] - YYYY-MM-DD` in `CHANGELOG.md` ergänzen (das Workflow-Skript extrahiert daraus die Release-Notes).
  3. Erst nach ausdrücklicher Freigabe committen, pushen und den passenden Tag `v<version>` pushen (`release.yml` bricht ab, falls Tag ≠ `v` + `package.json`-Version).
- **VCC-Distribution**: Das Repo erzeugt nur das GitHub-Release mit `<name>-<version>.zip` und `package.json`. Die zentrale Paketliste liegt in `OctoMiku01/vpm` (`https://vpm.mikubeam.de/index.json`). Nach einem Release das Listing bei Bedarf sofort aktualisieren:
  ```powershell
  gh workflow run build-listing.yml -R OctoMiku01/vpm
  ```

## Wichtige Konventionen & Besonderheiten

- **`AGENTS.md` immer mitpflegen:** Sie ist die geräteübergreifende Erinnerung für dieses Projekt. Bei jeder Änderung an Architektur, Befehlen, Versionen, Branches, Entscheidungen oder Stolperfallen im selben Commit aktualisieren und Veraltetes ersetzen statt nur anzuhängen; keine Secrets oder privaten Daten eintragen. Gepusht wird nur nach Freigabe des Nutzers.
- **Immer VPM-Paketstruktur wahren**: Keine losen Skripte in `Assets/Editor/` eines Zielprojekts ablegen; dieses Repo dient als Vorlage für alle weiteren `de.mikubeam.<tool-name>`-Pakete.
- **`.meta`-Dateien & GUIDs erhalten**: Bestehende `.meta`-Dateien niemals löschen oder neu generieren – insbesondere die Skript-GUID von `YouTubePlaylistSyncSettings.cs.meta` muss stabil bleiben, damit `ProjectSettings/YouTubePlaylistSync.asset` weiter geladen wird. Neue Dateien benötigen passende `.meta`-Dateien; neue Top-Level-Ordner/-Dateien müssen zusätzlich in `.github/workflows/release.yml` in den `zip`-Befehl aufgenommen werden.
- **Interne ProTV-Felder**: Da der Code in einer eigenen `asmdef` liegt, stehen `internal`-Felder von ProTV nicht direkt offen – Zugriff erfolgt konsequent über `SerializedObject` / `FindProperty`.
- **Architektur-Grenze VRChat/Udon**: Udon kann zur Laufzeit keine `VRCUrl` aus Strings erzeugen (`VRCUrl.TryCreateAllowlistedVRCUrl` ist nicht für Udon freigegeben). Keine Laufzeit-Pastebin-Lösung und keine Untrusted-URL-Weiterleitung vorschlagen, solange VRChat das nicht ändert.
- **Sprache & Workflow**: Editor-UI, `README.md` und `CHANGELOG.md` bleiben auf Englisch. Änderungen zuerst lokal im Unity-Editor testen; erst nach Freigabe pushen oder taggen.
