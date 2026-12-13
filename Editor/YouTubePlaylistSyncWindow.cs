using System.Collections.Generic;
using System.Linq;
using ArchiTech.ProTV;
using UnityEditor;
using UnityEngine;
using Entry = YouTubePlaylistSync.YouTubePlaylistSyncSettings.Entry;

namespace YouTubePlaylistSync
{
    /// <summary>Fenster zum Verwalten, welche ProTV-Playlist mit welcher YouTube-Playlist synchronisiert wird.</summary>
    public class YouTubePlaylistSyncWindow : EditorWindow
    {
        private List<(Playlist playlist, Entry entry)> rows = new List<(Playlist, Entry)>();
        private readonly Dictionary<string, string> invalidInput = new Dictionary<string, string>();
        private Vector2 scroll;
        private string ytDlpVersion;
        private GUIStyle titleStyle, okStyle, failStyle;

        [MenuItem("Tools/YouTube Playlist Sync/YouTube-Playlists verwalten …", false, 0)]
        public static void Open()
        {
            var window = GetWindow<YouTubePlaylistSyncWindow>();
            window.titleContent = new GUIContent("YouTube-Playlists", EditorGUIUtility.IconContent("d_PlayButton").image);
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

            // ---------- Kopfbereich ----------
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Szene: " + scene.name + (scene.isDirty ? " *" : ""), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Neu laden", EditorStyles.toolbarButton)) Refresh();
            }

            EditorGUILayout.Space(4);
            EditorGUI.BeginChangeCheck();
            bool auto = EditorGUILayout.ToggleLeft(
                new GUIContent("Vor jedem VRChat-Upload automatisch synchronisieren",
                    "Holt alle aktivierten Playlists von YouTube, bevor das VRChat-SDK die Welt baut. Ein Fehler blockiert den Upload nicht."),
                settings.autoBeforeBuild);
            if (EditorGUI.EndChangeCheck())
            {
                settings.autoBeforeBuild = auto;
                settings.Persist();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("yt-dlp: " + (ytDlpVersion ?? "nicht vorhanden (wird beim ersten Abgleich geladen)"), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("yt-dlp aktualisieren", EditorStyles.miniButton, GUILayout.Width(120)))
                {
                    try { YouTubePlaylistUpdater.EnsureYtDlp(out _, forceUpdate: true); }
                    finally { EditorUtility.ClearProgressBar(); }
                    ytDlpVersion = YouTubePlaylistUpdater.YtDlpVersion();
                }
            }

            int enabledCount = rows.Count(r => r.entry.enabled && !string.IsNullOrEmpty(r.entry.youtubeId));
            using (new EditorGUI.DisabledScope(enabledCount == 0))
            {
                if (GUILayout.Button($"Alle aktivierten synchronisieren ({enabledCount})", GUILayout.Height(26)))
                {
                    YouTubePlaylistUpdater.SyncAllEnabled();
                    GUIUtility.ExitGUI();
                }
            }

            if (scene.isDirty)
                EditorGUILayout.HelpBox("Die Szene hat ungespeicherte Änderungen. Mit Strg+S speichern; ein Upload speichert sie automatisch.", MessageType.Info);

            EditorGUILayout.Space(4);

            // ---------- Playlists ----------
            if (rows.Count == 0)
            {
                EditorGUILayout.HelpBox("In der offenen Szene gibt es keine ProTV-Playlist.", MessageType.Info);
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
                // Zeile 1: Aktiv, Name, Anzahl, Auswählen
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
                    if (!playlist.gameObject.activeInHierarchy) GUILayout.Label("(inaktiv)", EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"{YouTubePlaylistUpdater.EntriesInScene(playlist)} Einträge in der Welt", EditorStyles.miniLabel);
                    if (GUILayout.Button("Auswählen", EditorStyles.miniButton, GUILayout.Width(70)))
                    {
                        Selection.activeObject = playlist.gameObject;
                        EditorGUIUtility.PingObject(playlist.gameObject);
                    }
                }

                using (new EditorGUI.DisabledScope(!entry.enabled))
                {
                    // Zeile 2: YouTube-Playlist
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("YouTube-Playlist", GUILayout.Width(100));
                        invalidInput.TryGetValue(entry.playlistKey, out string pending);
                        EditorGUI.BeginChangeCheck();
                        string input = EditorGUILayout.DelayedTextField(pending ?? entry.youtubeId ?? "");
                        if (EditorGUI.EndChangeCheck()) ApplyInput(entry, input, settings);

                        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(entry.youtubeId)))
                        {
                            if (GUILayout.Button("Öffnen", EditorStyles.miniButton, GUILayout.Width(55)))
                                Application.OpenURL(YouTubePlaylistUpdater.YouTubeUrl(entry.youtubeId));
                            if (GUILayout.Button("Jetzt synchronisieren", EditorStyles.miniButton, GUILayout.Width(130)))
                            {
                                YouTubePlaylistUpdater.Sync(new List<(Playlist, Entry)> { (playlist, entry) });
                                GUIUtility.ExitGUI();
                            }
                        }
                    }

                    if (invalidInput.ContainsKey(entry.playlistKey))
                        EditorGUILayout.HelpBox("Keine YouTube-Playlist erkannt. Erwartet wird ein Link mit „list=…“ oder die Playlist-ID.", MessageType.Warning);
                    else if (entry.enabled && string.IsNullOrEmpty(entry.youtubeId))
                        EditorGUILayout.HelpBox("Link oder ID einer YouTube-Playlist eintragen, z. B. https://www.youtube.com/playlist?list=PL…", MessageType.None);
                }

                // Zeile 3: Status
                var info = new List<string>();
                if (!string.IsNullOrEmpty(entry.youtubeTitle)) info.Add("„" + entry.youtubeTitle + "“");
                if (!string.IsNullOrEmpty(entry.lastSync)) info.Add("zuletzt " + entry.lastSync);
                if (info.Count > 0) GUILayout.Label(string.Join(" · ", info), EditorStyles.miniLabel);
                if (!string.IsNullOrEmpty(entry.lastResult))
                    GUILayout.Label((entry.lastFailed ? "Fehler: " : "") + entry.lastResult, entry.lastFailed ? failStyle : okStyle);

                string file = YouTubePlaylistUpdater.ImportFilePath(playlist);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Datei: " + (file ?? "–"), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (file != null && GUILayout.Button("Zeigen", EditorStyles.miniButton, GUILayout.Width(55)))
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
            entry.lastResult = id == null ? null : "Noch nicht synchronisiert";
            entry.lastFailed = false;
            settings.Persist();
        }
    }
}
