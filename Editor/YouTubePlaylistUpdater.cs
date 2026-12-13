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
using Object = UnityEngine.Object;

namespace YouTubePlaylistSync
{
    /// <summary>
    /// Syncs ProTV playlists with YouTube playlists (mapping: YouTubePlaylistSyncSettings).
    /// Runs from the window, the menu, and automatically before every VRChat build/upload.
    /// </summary>
    /// <remarks>
    /// ProTV keeps the fields used here internal. This package lives in its own assembly, so it reads and
    /// writes them through SerializedObject by their serialized names instead of accessing them directly.
    /// </remarks>
    public static class YouTubePlaylistUpdater
    {
        private const string Log = "[YouTube Playlist Sync] ";
        private const string ProgressTitle = "YouTube Playlist Sync";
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

        [MenuItem("Tools/YouTube Playlist Sync/Sync All Playlists Now", false, 1)]
        private static void SyncFromMenu()
        {
            Report report = SyncAllEnabled();
            EditorUtility.DisplayDialog(ProgressTitle, report.ToString(), "OK");
        }

        // ---------- ProTV data (internal fields, accessed via SerializedObject) ----------

        private static TextAsset GetImportSource(PlaylistConfig config)
        {
            if (config == null) return null;
            return new SerializedObject(config).FindProperty("importSrc")?.objectReferenceValue as TextAsset;
        }

        /// <summary>Number of entries currently baked into the playlist's PlaylistData.</summary>
        public static int EntriesInScene(Playlist playlist)
        {
            Object storage = new SerializedObject(playlist).FindProperty("storage")?.objectReferenceValue;
            if (storage == null) return 0;
            SerializedProperty urls = new SerializedObject(storage).FindProperty("mainUrls");
            return urls != null && urls.isArray ? urls.arraySize : 0;
        }

        private static void PointConfigAt(PlaylistConfig config, TextAsset source, string assetPath, string youtubeId)
        {
            var so = new SerializedObject(config);
            SerializedProperty mode = so.FindProperty("importMode");
            int local = Array.IndexOf(mode.enumNames, "LOCAL");
            mode.enumValueIndex = local >= 0 ? local : 1;
            so.FindProperty("importSrc").objectReferenceValue = source;
            so.FindProperty("importPath").stringValue = assetPath;
            so.FindProperty("importUrl").stringValue = YouTubeUrl(youtubeId);
            so.ApplyModifiedProperties();
        }

        // ---------- Mapping ----------

        public static string KeyOf(Playlist playlist) => GlobalObjectId.GetGlobalObjectIdSlow(playlist).ToString();

        /// <summary>All playlists in the open scene with their entry. Missing entries are created.</summary>
        public static List<(Playlist playlist, Entry entry)> CollectScene()
        {
            var result = new List<(Playlist, Entry)>();
            bool added = false;
            foreach (Playlist playlist in Object.FindObjectsByType<Playlist>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                         .OrderBy(p => GetPath(p.transform)))
            {
                if (EditorUtility.IsPersistent(playlist)) continue;
                string key = KeyOf(playlist);
                Entry entry = Settings.Find(key);
                if (entry == null)
                {
                    // Take over the ID from the current file name ("... [PL…].playlist", as ProTV's generator names it).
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
            string path = ImportFilePath(playlist);
            if (path == null) return null;
            Match match = IdInFileName.Match(Path.GetFileName(path));
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>Accepts a playlist ID or any YouTube link with "list=". Returns null when nothing matches.</summary>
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
            TextAsset source = GetImportSource(playlist.GetComponent<PlaylistConfig>());
            return source == null ? null : AssetDatabase.GetAssetPath(source);
        }

        private static string GetPath(Transform t) => t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;

        // ---------- Sync ----------

        public sealed class Report
        {
            public readonly List<string> Updated = new List<string>();
            public readonly List<string> Unchanged = new List<string>();
            public readonly List<string> Failed = new List<string>();

            public override string ToString()
            {
                var sb = new StringBuilder();
                Append(sb, "Updated", Updated);
                Append(sb, "Unchanged", Unchanged);
                Append(sb, "Failed (previous entries kept)", Failed);
                return sb.Length == 0 ? "No playlist is set up for syncing." : sb.ToString().TrimEnd();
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

        /// <summary>Syncs the given playlists. A failure leaves that playlist's entries unchanged.</summary>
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
                    EditorUtility.DisplayProgressBar(ProgressTitle, $"Fetching {playlist.name} …", (float)i / targets.Count);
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
            entry.lastSync = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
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
                const string noVideos = "YouTube returned no playable videos";
                Remember(entry, noVideos, true);
                report.Failed.Add(playlist.name + ": " + noVideos);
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

            // Target file: the current one if it belongs to this YouTube playlist, otherwise a new one named like ProTV's generator does.
            PlaylistConfig config = playlist.GetComponent<PlaylistConfig>();
            if (config == null) config = Undo.AddComponent<PlaylistConfig>(playlist.gameObject);
            TextAsset currentSource = GetImportSource(config);
            string assetPath = currentSource != null ? AssetDatabase.GetAssetPath(currentSource) : null;
            if (assetPath == null || IdInFileName.Match(Path.GetFileName(assetPath)).Groups[1].Value != id)
                assetPath = $"{NewFileFolder}/Playlist - {SafeFileName(yt.title)} [{id}].playlist";

            string fullPath = Path.GetFullPath(assetPath);
            string oldText = File.Exists(fullPath) ? File.ReadAllText(fullPath) : "";
            bool fileChanged = Normalize(oldText) != Normalize(newText);
            bool sourceChanged = currentSource == null || AssetDatabase.GetAssetPath(currentSource) != assetPath;
            bool sceneOutdated = EntriesInScene(playlist) != entries.Count;

            if (!fileChanged && !sourceChanged && !sceneOutdated)
            {
                Remember(entry, $"Unchanged, {entries.Count} videos", false);
                report.Unchanged.Add($"{playlist.name} ({entries.Count} videos)");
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

            PointConfigAt(config, AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath), assetPath, id);
            PlaylistEditor.UnPickle(playlist, newText);
            EditorSceneManager.MarkSceneDirty(playlist.gameObject.scene);

            string summary = sourceChanged && oldIds.Count == 0
                ? $"{entries.Count} videos imported"
                : $"{entries.Count} videos (+{added} added, −{removed} removed)";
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
                    EditorUtility.DisplayProgressBar(ProgressTitle, "Downloading yt-dlp …", 0f);
                    using (var client = new WebClient())
                        client.DownloadFile("https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe", path);
                    ytDlpUpdatedThisSession = true;
                }
                catch (Exception e)
                {
                    error = "Could not download yt-dlp: " + e.Message;
                    return false;
                }
            }

            // YouTube changes often and outdated yt-dlp versions stop working. Update once per editor session.
            if (!ytDlpUpdatedThisSession || forceUpdate)
            {
                EditorUtility.DisplayProgressBar(ProgressTitle, "Updating yt-dlp …", 0f);
                RunYtDlp("-U", 60000, out _, out string updateErr, out _);
                if (!string.IsNullOrWhiteSpace(updateErr) && updateErr.Contains("ERROR"))
                    Debug.LogWarning(Log + "yt-dlp update failed, using the installed version:\n" + updateErr);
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
                error = "Timed out while fetching from YouTube";
                return false;
            }

            if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout) || stdout.Trim() == "null")
            {
                string line = (stderr ?? "").Split('\n').LastOrDefault(l => l.Contains("ERROR")) ?? $"yt-dlp exited with code {exitCode}";
                error = line.Replace("ERROR: ", "").Trim();
                return false;
            }

            try
            {
                playlist = JsonUtility.FromJson<YtPlaylist>(stdout);
            }
            catch (Exception e)
            {
                error = "Could not read the yt-dlp output: " + e.Message;
                return false;
            }

            error = playlist == null ? "yt-dlp returned nothing" : null;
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
                    try { process.Kill(); } catch { /* already exited */ }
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

    /// <summary>Syncs before every VRChat build. Runs before ProTV's build checks (order -100).</summary>
    internal class YouTubePlaylistBuildHook : IVRCSDKBuildRequestedCallback
    {
        public int callbackOrder => -200;

        public bool OnBuildRequested(VRCSDKRequestedBuildType requestedBuildType)
        {
            if (requestedBuildType != VRCSDKRequestedBuildType.Scene || !YouTubePlaylistSyncSettings.instance.autoBeforeBuild) return true;

            YouTubePlaylistUpdater.Report report = YouTubePlaylistUpdater.SyncAllEnabled();
            if (report.Updated.Count > 0) EditorSceneManager.SaveOpenScenes();

            // A failed fetch does not block the upload: the world keeps the previous entries.
            return true;
        }
    }
}
