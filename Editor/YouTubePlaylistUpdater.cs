using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ArchiTech.ProTV;
using ArchiTech.ProTV.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;
using Debug = UnityEngine.Debug;
using Entry = YouTubePlaylistSync.YouTubePlaylistSyncSettings.Entry;

namespace YouTubePlaylistSync
{
    /// <summary>
    /// Synchronisiert ProTV-Playlists mit YouTube-Playlists (Zuordnung: YouTubePlaylistSyncSettings).
    /// Läuft über das Fenster, das Menü und automatisch vor jedem VRChat-Build/Upload.
    /// </summary>
    public static class YouTubePlaylistUpdater
    {
        private const string Log = "[YouTube-Playlists] ";
        private const string Header = "?@^/#~";
        private const string NewFileFolder = "Assets/YouTube Playlists";
        private const int FetchTimeoutMs = 180000;

        private static readonly Regex IdInFileName = new Regex(@"\[(PL[\w-]+)\]");
        private static readonly Regex ListParam = new Regex(@"[?&]list=([\w-]+)");
        private static readonly Regex BareId = new Regex(@"^[\w-]{12,}$");
        private static readonly HashSet<string> UnavailableTitles = new HashSet<string> { "[Private video]", "[Deleted video]" };
        private static bool ytDlpUpdatedThisSession;

        public static string YtDlpPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "yt-dlp-full");

        private static YouTubePlaylistSyncSettings Settings => YouTubePlaylistSyncSettings.instance;

        [MenuItem("Tools/YouTube Playlist Sync/Playlists von YouTube aktualisieren", false, 1)]
        private static void UpdateFromMenu()
        {
            Report report = SyncAllEnabled();
            EditorUtility.DisplayDialog("YouTube-Playlists", report.ToString(), "OK");
        }

        // ---------- Zuordnung ----------

        public static string KeyOf(Playlist playlist) => GlobalObjectId.GetGlobalObjectIdSlow(playlist).ToString();

        /// <summary>Alle Playlists der offenen Szene mit ihrem Eintrag. Fehlende Einträge werden angelegt.</summary>
        public static List<(Playlist playlist, Entry entry)> CollectScene()
        {
            var result = new List<(Playlist, Entry)>();
            bool added = false;
            foreach (Playlist playlist in UnityEngine.Object.FindObjectsByType<Playlist>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                         .OrderBy(p => GetPath(p.transform)))
            {
                if (EditorUtility.IsPersistent(playlist)) continue;
                string key = KeyOf(playlist);
                Entry entry = Settings.Find(key);
                if (entry == null)
                {
                    // Übernahme aus dem Dateinamen der bisherigen .playlist-Datei ("... [PL…].playlist").
                    string fromFile = IdFromImportFile(playlist);
                    entry = new Entry { playlistKey = key, youtubeId = fromFile, enabled = fromFile != null };
                    Settings.entries.Add(entry);
                    added = true;
                }

                result.Add((playlist, entry));
            }

            if (added) Settings.Persist();
            return result;
        }

        private static string IdFromImportFile(Playlist playlist)
        {
            PlaylistConfig config = playlist.GetComponent<PlaylistConfig>();
            if (config == null || config.importSrc == null) return null;
            Match match = IdInFileName.Match(Path.GetFileName(AssetDatabase.GetAssetPath(config.importSrc)));
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>Akzeptiert eine Playlist-ID oder jeden YouTube-Link mit "list=". Gibt null zurück, wenn nichts erkennbar ist.</summary>
        public static string ParseYouTubeId(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            input = input.Trim();
            Match match = ListParam.Match(input);
            if (match.Success) return match.Groups[1].Value;
            return BareId.IsMatch(input) ? input : null;
        }

        public static string YouTubeUrl(string id) => "https://www.youtube.com/playlist?list=" + id;

        public static string ImportFilePath(Playlist playlist)
        {
            PlaylistConfig config = playlist.GetComponent<PlaylistConfig>();
            return config == null || config.importSrc == null ? null : AssetDatabase.GetAssetPath(config.importSrc);
        }

        public static int EntriesInScene(Playlist playlist)
        {
            PlaylistData data = playlist.storage;
            return data == null || data.mainUrls == null ? 0 : data.mainUrls.Length;
        }

        private static string GetPath(Transform t) => t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;

        // ---------- Abgleich ----------

        public sealed class Report
        {
            public readonly List<string> Updated = new List<string>();
            public readonly List<string> Unchanged = new List<string>();
            public readonly List<string> Failed = new List<string>();

            public override string ToString()
            {
                var sb = new StringBuilder();
                Append(sb, "Aktualisiert", Updated);
                Append(sb, "Unverändert", Unchanged);
                Append(sb, "Fehlgeschlagen (alte Liste bleibt)", Failed);
                return sb.Length == 0 ? "Keine Playlist zum Synchronisieren eingetragen." : sb.ToString().TrimEnd();
            }

            private static void Append(StringBuilder sb, string title, List<string> lines)
            {
                if (lines.Count == 0) return;
                sb.Append(title).Append(":\n");
                foreach (string line in lines) sb.Append("- ").Append(line).Append('\n');
                sb.Append('\n');
            }
        }

        public static Report SyncAllEnabled() =>
            Sync(CollectScene().Where(t => t.entry.enabled && !string.IsNullOrEmpty(t.entry.youtubeId)).ToList());

        /// <summary>Synchronisiert die übergebenen Playlists. Ein Fehler lässt die bisherige Liste unverändert.</summary>
        public static Report Sync(IList<(Playlist playlist, Entry entry)> targets)
        {
            var report = new Report();
            if (targets.Count == 0) return report;

            var cache = new Dictionary<string, (YtPlaylist data, string error)>();
            try
            {
                if (!EnsureYtDlp(out string ytDlpError))
                {
                    foreach (var (playlist, entry) in targets)
                    {
                        Remember(entry, ytDlpError, true);
                        report.Failed.Add(playlist.name + ": " + ytDlpError);
                    }

                    return report;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    var (playlist, entry) = targets[i];
                    EditorUtility.DisplayProgressBar("YouTube-Playlists", $"{playlist.name} wird abgerufen …", (float)i / targets.Count);
                    try
                    {
                        if (!cache.TryGetValue(entry.youtubeId, out var fetched))
                        {
                            FetchPlaylist(entry.youtubeId, out YtPlaylist data, out string error);
                            cache[entry.youtubeId] = fetched = (data, error);
                        }

                        if (fetched.error != null)
                        {
                            Remember(entry, fetched.error, true);
                            report.Failed.Add(playlist.name + ": " + fetched.error);
                            continue;
                        }

                        SyncOne(playlist, entry, fetched.data, report);
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                        Remember(entry, e.Message, true);
                        report.Failed.Add(playlist.name + ": " + e.Message);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                Settings.Persist();
            }

            Debug.Log(Log + report.ToString().Replace("\n\n", "\n"));
            return report;
        }

        private static void Remember(Entry entry, string result, bool failed)
        {
            entry.lastSync = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
            entry.lastResult = result;
            entry.lastFailed = failed;
        }

        private static void SyncOne(Playlist playlist, Entry entry, YtPlaylist yt, Report report)
        {
            string id = entry.youtubeId;
            entry.youtubeTitle = yt.title;

            var entries = (yt.entries ?? Array.Empty<YtEntry>())
                .Where(e => !string.IsNullOrWhiteSpace(e.id) && !UnavailableTitles.Contains(e.title ?? ""))
                .ToList();
            if (entries.Count == 0)
            {
                Remember(entry, "YouTube hat keine abspielbaren Videos geliefert", true);
                report.Failed.Add(playlist.name + ": YouTube hat keine abspielbaren Videos geliefert");
                return;
            }

            var text = new StringBuilder(Header).Append("\n\n");
            foreach (YtEntry e in entries)
            {
                string title = (e.title ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                text.Append("@https://youtube.com/embed/").Append(e.id).Append('\n');
                text.Append('~').Append(title).Append("\n\n");
            }

            string newText = text.ToString();

            // Zieldatei: die bisherige, wenn sie zu dieser YouTube-Playlist gehört, sonst eine neue im ProTV-Namensschema.
            PlaylistConfig config = playlist.GetComponent<PlaylistConfig>();
            if (config == null) config = Undo.AddComponent<PlaylistConfig>(playlist.gameObject);
            string assetPath = config.importSrc != null ? AssetDatabase.GetAssetPath(config.importSrc) : null;
            if (assetPath == null || IdInFileName.Match(Path.GetFileName(assetPath)).Groups[1].Value != id)
                assetPath = $"{NewFileFolder}/Playlist - {SafeFileName(yt.title)} [{id}].playlist";

            string fullPath = Path.GetFullPath(assetPath);
            string oldText = File.Exists(fullPath) ? File.ReadAllText(fullPath) : "";
            bool fileChanged = Normalize(oldText) != Normalize(newText);
            bool sourceChanged = config.importSrc == null || AssetDatabase.GetAssetPath(config.importSrc) != assetPath;
            bool sceneOutdated = EntriesInScene(playlist) != entries.Count;

            if (!fileChanged && !sourceChanged && !sceneOutdated)
            {
                Remember(entry, $"Unverändert, {entries.Count} Videos", false);
                report.Unchanged.Add($"{playlist.name} ({entries.Count} Videos)");
                return;
            }

            var oldIds = new HashSet<string>(Regex.Matches(oldText, @"^@https://youtube\.com/embed/(\S+)", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value));
            var newIds = new HashSet<string>(entries.Select(e => e.id));
            int added = newIds.Count(i => !oldIds.Contains(i));
            int removed = oldIds.Count(i => !newIds.Contains(i));

            if (fileChanged)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllText(fullPath, newText, new UTF8Encoding(true));
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }

            Undo.RecordObject(config, "YouTube-Playlist synchronisieren");
            config.importMode = PlaylistImportMode.LOCAL;
            config.importSrc = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
            config.importPath = assetPath;
            config.importUrl = YouTubeUrl(id);
            EditorUtility.SetDirty(config);

            PlaylistEditor.UnPickle(playlist, newText);
            EditorSceneManager.MarkSceneDirty(playlist.gameObject.scene);

            string summary = sourceChanged && oldIds.Count == 0
                ? $"{entries.Count} Videos übernommen"
                : $"{entries.Count} Videos (+{added} neu, −{removed} entfernt)";
            Remember(entry, summary, false);
            report.Updated.Add(playlist.name + ": " + summary);
        }

        private static string Normalize(string s) => s.TrimStart('﻿').Replace("\r\n", "\n").TrimEnd();

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "YouTube";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim();
        }

        // ---------- yt-dlp ----------

        public static bool EnsureYtDlp(out string error, bool forceUpdate = false)
        {
            error = null;
            string path = YtDlpPath;
            if (!File.Exists(path))
            {
                try
                {
                    EditorUtility.DisplayProgressBar("YouTube-Playlists", "yt-dlp wird heruntergeladen …", 0f);
                    using (var client = new WebClient())
                        client.DownloadFile("https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe", path);
                    ytDlpUpdatedThisSession = true;
                }
                catch (Exception e)
                {
                    error = "yt-dlp konnte nicht heruntergeladen werden: " + e.Message;
                    return false;
                }
            }

            // YouTube ändert sich oft; ein veraltetes yt-dlp scheitert dann. Einmal pro Editor-Sitzung aktualisieren.
            if (!ytDlpUpdatedThisSession || forceUpdate)
            {
                EditorUtility.DisplayProgressBar("YouTube-Playlists", "yt-dlp wird aktualisiert …", 0f);
                RunYtDlp("-U", 60000, out _, out string updateErr, out _);
                if (!string.IsNullOrWhiteSpace(updateErr) && updateErr.Contains("ERROR"))
                    Debug.LogWarning(Log + "yt-dlp-Update fehlgeschlagen, verwende vorhandene Version:\n" + updateErr);
                ytDlpUpdatedThisSession = true;
            }

            return true;
        }

        public static string YtDlpVersion()
        {
            if (!File.Exists(YtDlpPath)) return null;
            return RunYtDlp("--version", 15000, out string stdout, out _, out int code) && code == 0 ? stdout.Trim() : "?";
        }

        private static bool FetchPlaylist(string id, out YtPlaylist playlist, out string error)
        {
            playlist = null;
            bool finished = RunYtDlp($"--no-update --encoding utf-8 --flat-playlist -J \"{YouTubeUrl(id)}\"", FetchTimeoutMs,
                out string stdout, out string stderr, out int exitCode);
            if (!finished)
            {
                error = "Zeitüberschreitung beim Abruf von YouTube";
                return false;
            }

            if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout) || stdout.Trim() == "null")
            {
                string line = (stderr ?? "").Split('\n').LastOrDefault(l => l.Contains("ERROR")) ?? $"yt-dlp beendet mit Code {exitCode}";
                error = line.Replace("ERROR: ", "").Trim();
                return false;
            }

            try
            {
                playlist = JsonUtility.FromJson<YtPlaylist>(stdout);
            }
            catch (Exception e)
            {
                error = "Antwort von yt-dlp nicht lesbar: " + e.Message;
                return false;
            }

            error = playlist == null ? "Leere Antwort von yt-dlp" : null;
            return playlist != null;
        }

        private static bool RunYtDlp(string arguments, int timeoutMs, out string stdout, out string stderr, out int exitCode)
        {
            var info = new ProcessStartInfo(YtDlpPath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

            using (Process process = Process.Start(info))
            {
                var outTask = process.StandardOutput.ReadToEndAsync();
                var errTask = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch { /* bereits beendet */ }
                    stdout = stderr = "";
                    exitCode = -1;
                    return false;
                }

                stdout = outTask.Result;
                stderr = errTask.Result;
                exitCode = process.ExitCode;
                return true;
            }
        }

        [Serializable]
        private class YtPlaylist
        {
            public string id;
            public string title;
            public YtEntry[] entries;
        }

        [Serializable]
        private class YtEntry
        {
            public string id;
            public string title;
        }
    }

    /// <summary>Synchronisiert vor jedem VRChat-Build. Läuft vor den ProTV-Build-Checks (Reihenfolge -100).</summary>
    internal class YouTubePlaylistBuildHook : IVRCSDKBuildRequestedCallback
    {
        public int callbackOrder => -200;

        public bool OnBuildRequested(VRCSDKRequestedBuildType requestedBuildType)
        {
            if (requestedBuildType != VRCSDKRequestedBuildType.Scene || !YouTubePlaylistSyncSettings.instance.autoBeforeBuild) return true;

            YouTubePlaylistUpdater.Report report = YouTubePlaylistUpdater.SyncAllEnabled();
            if (report.Updated.Count > 0) EditorSceneManager.SaveOpenScenes();

            // Ein fehlgeschlagener Abruf blockiert den Upload nicht: die Welt behält dann die bisherige Liste.
            return true;
        }
    }
}
