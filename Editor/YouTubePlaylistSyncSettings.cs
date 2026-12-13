using System;
using System.Collections.Generic;
using UnityEditor;

namespace YouTubePlaylistSync
{
    /// <summary>
    /// Welche ProTV-Playlist mit welcher YouTube-Playlist synchronisiert wird.
    /// Liegt in ProjectSettings/, nicht in Assets/: gehört also nicht zur Welt und wird nicht hochgeladen.
    /// </summary>
    [FilePath("ProjectSettings/YouTubePlaylistSync.asset", FilePathAttribute.Location.ProjectFolder)]
    public class YouTubePlaylistSyncSettings : ScriptableSingleton<YouTubePlaylistSyncSettings>
    {
        public bool autoBeforeBuild = true;
        public List<Entry> entries = new List<Entry>();

        [Serializable]
        public class Entry
        {
            /// <summary>GlobalObjectId der Playlist-Komponente in der Szene.</summary>
            public string playlistKey;
            public bool enabled;
            public string youtubeId;

            // Zustand des letzten Abgleichs, nur zur Anzeige.
            public string youtubeTitle;
            public string lastSync;
            public string lastResult;
            public bool lastFailed;
        }

        public Entry Find(string key) => entries.Find(e => e.playlistKey == key);

        public void Persist() => Save(true);
    }
}
