using System.Collections.Generic;
using System.Linq;
using ArchiTech.ProTV;
using UnityEditor;
using UnityEngine;
using Entry = YouTubePlaylistSync.YouTubePlaylistSyncSettings.Entry;

namespace YouTubePlaylistSync
{
    /// <summary>Window to manage which ProTV playlist is synced with which YouTube playlist.</summary>
    public class YouTubePlaylistSyncWindow : EditorWindow
    {
        private List<(Playlist playlist, Entry entry)> rows = new List<(Playlist, Entry)>();
        private readonly Dictionary<string, string> invalidInput = new Dictionary<string, string>();
        private Vector2 scroll;
        private string ytDlpVersion;
        private GUIStyle titleStyle, okStyle, failStyle;

        [MenuItem("Tools/YouTube Playlist Sync/Manage YouTube Playlists…", false, 0)]
        public static void Open()
        {
            var window = GetWindow<YouTubePlaylistSyncWindow>();
            window.titleContent = new GUIContent("YouTube Playlists", EditorGUIUtility.IconContent("d_PlayButton").image);
            window.minSize = new Vector2(520, 260);
            window.Show();
        }

        private void OnEnable()
        {
            Refresh();
            ytDlpVersion = YouTubePlaylistUpdater.YtDlpVersion();
        }

        private void OnHierarchyChange() => Refresh();
        private void OnFocus() => Refresh();

        private void Refresh()
        {
            rows = YouTubePlaylistUpdater.CollectScene();
            Repaint();
        }

        private void InitStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
            okStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            failStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, normal = { textColor = new Color(1f, 0.45f, 0.4f) } };
        }

        private void OnGUI()
        {
            InitStyles();
            YouTubePlaylistSyncSettings settings = YouTubePlaylistSyncSettings.instance;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            // ---------- Header ----------
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Scene: " + scene.name + (scene.isDirty ? " *" : ""), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Reload", EditorStyles.toolbarButton)) Refresh();
            }

            EditorGUILayout.Space(4);
            EditorGUI.BeginChangeCheck();
            bool auto = EditorGUILayout.ToggleLeft(
                new GUIContent("Sync automatically before every VRChat upload",
                    "Fetches all enabled playlists from YouTube before the VRChat SDK builds the world. A failure does not block the upload."),
                settings.autoBeforeBuild);
            if (EditorGUI.EndChangeCheck())
            {
                settings.autoBeforeBuild = auto;
                settings.Persist();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("yt-dlp: " + (ytDlpVersion ?? "not installed (downloaded on first sync)"), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Update yt-dlp", EditorStyles.miniButton, GUILayout.Width(100)))
                {
                    try { YouTubePlaylistUpdater.EnsureYtDlp(out _, forceUpdate: true); }
                    finally { EditorUtility.ClearProgressBar(); }
                    ytDlpVersion = YouTubePlaylistUpdater.YtDlpVersion();
                }
            }

            int enabledCount = rows.Count(r => r.entry.enabled && !string.IsNullOrEmpty(r.entry.youtubeId));
            using (new EditorGUI.DisabledScope(enabledCount == 0))
            {
                if (GUILayout.Button($"Sync All Enabled ({enabledCount})", GUILayout.Height(26)))
                {
                    YouTubePlaylistUpdater.SyncAllEnabled();
                    GUIUtility.ExitGUI();
                }
            }

            if (scene.isDirty)
                EditorGUILayout.HelpBox("The scene has unsaved changes. Save with Ctrl+S; an upload saves it automatically.", MessageType.Info);

            EditorGUILayout.Space(4);

            // ---------- Playlists ----------
            if (rows.Count == 0)
            {
                EditorGUILayout.HelpBox("The open scene has no ProTV playlist.", MessageType.Info);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var (playlist, entry) in rows)
            {
                if (playlist == null) continue;
                DrawRow(playlist, entry, settings);
                EditorGUILayout.Space(4);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawRow(Playlist playlist, Entry entry, YouTubePlaylistSyncSettings settings)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                // Row 1: enabled, name, entry count, select
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    bool enabled = EditorGUILayout.Toggle(entry.enabled, GUILayout.Width(16));
                    if (EditorGUI.EndChangeCheck())
                    {
                        entry.enabled = enabled;
                        settings.Persist();
                    }

                    GUILayout.Label(playlist.name, titleStyle);
                    if (!playlist.gameObject.activeInHierarchy) GUILayout.Label("(inactive)", EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"{YouTubePlaylistUpdater.EntriesInScene(playlist)} entries in the world", EditorStyles.miniLabel);
                    if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(55)))
                    {
                        Selection.activeObject = playlist.gameObject;
                        EditorGUIUtility.PingObject(playlist.gameObject);
                    }
                }

                using (new EditorGUI.DisabledScope(!entry.enabled))
                {
                    // Row 2: YouTube playlist
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("YouTube playlist", GUILayout.Width(100));
                        invalidInput.TryGetValue(entry.playlistKey, out string pending);
                        EditorGUI.BeginChangeCheck();
                        string input = EditorGUILayout.DelayedTextField(pending ?? entry.youtubeId ?? "");
                        if (EditorGUI.EndChangeCheck()) ApplyInput(entry, input, settings);

                        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(entry.youtubeId)))
                        {
                            if (GUILayout.Button("Open", EditorStyles.miniButton, GUILayout.Width(45)))
                                Application.OpenURL(YouTubePlaylistUpdater.YouTubeUrl(entry.youtubeId));
                            if (GUILayout.Button("Sync Now", EditorStyles.miniButton, GUILayout.Width(70)))
                            {
                                YouTubePlaylistUpdater.Sync(new List<(Playlist, Entry)> { (playlist, entry) });
                                GUIUtility.ExitGUI();
                            }
                        }
                    }

                    if (invalidInput.ContainsKey(entry.playlistKey))
                        EditorGUILayout.HelpBox("No YouTube playlist found. Expected a link with \"list=…\" or the playlist ID.", MessageType.Warning);
                    else if (entry.enabled && string.IsNullOrEmpty(entry.youtubeId))
                        EditorGUILayout.HelpBox("Paste the link or ID of a YouTube playlist, e.g. https://www.youtube.com/playlist?list=PL…", MessageType.None);
                }

                // Row 3: status
                var info = new List<string>();
                if (!string.IsNullOrEmpty(entry.youtubeTitle)) info.Add("\"" + entry.youtubeTitle + "\"");
                if (!string.IsNullOrEmpty(entry.lastSync)) info.Add("last synced " + entry.lastSync);
                if (info.Count > 0) GUILayout.Label(string.Join(" · ", info), EditorStyles.miniLabel);
                if (!string.IsNullOrEmpty(entry.lastResult))
                    GUILayout.Label((entry.lastFailed ? "Error: " : "") + entry.lastResult, entry.lastFailed ? failStyle : okStyle);

                string file = YouTubePlaylistUpdater.ImportFilePath(playlist);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("File: " + (file ?? "–"), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (file != null && GUILayout.Button("Show", EditorStyles.miniButton, GUILayout.Width(45)))
                        EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<TextAsset>(file));
                }
            }
        }

        private void ApplyInput(Entry entry, string input, YouTubePlaylistSyncSettings settings)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                invalidInput.Remove(entry.playlistKey);
                SetId(entry, null, settings);
                return;
            }

            string id = YouTubePlaylistUpdater.ParseYouTubeId(input);
            if (id == null)
            {
                invalidInput[entry.playlistKey] = input;
                return;
            }

            invalidInput.Remove(entry.playlistKey);
            SetId(entry, id, settings);
        }

        private static void SetId(Entry entry, string id, YouTubePlaylistSyncSettings settings)
        {
            if (entry.youtubeId == id) return;
            entry.youtubeId = id;
            entry.youtubeTitle = null;
            entry.lastSync = null;
            entry.lastResult = id == null ? null : "Not synced yet";
            entry.lastFailed = false;
            settings.Persist();
        }
    }
}
