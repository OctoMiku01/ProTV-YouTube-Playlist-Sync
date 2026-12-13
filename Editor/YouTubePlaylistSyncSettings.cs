using System;
using System.Collections.Generic;
using UnityEditor;

namespace YouTubePlaylistSync
{
    /// <summary>
    /// Which ProTV playlist follows which YouTube playlist.
    /// Stored in ProjectSettings/, not Assets/, so it never becomes part of the uploaded world.
    /// </summary>
    [FilePath("ProjectSettings/YouTubePlaylistSync.asset", FilePathAttribute.Location.ProjectFolder)]
    public class YouTubePlaylistSyncSettings : ScriptableSingleton<YouTubePlaylistSyncSettings>
    {
        public bool autoBeforeBuild = true;
        public List<Entry> entries = new List<Entry>();

        [Serializable]
        public class Entry
        {
            /// <summary>GlobalObjectId of the Playlist component in its scene.</summary>
            public string playlistKey;
            public bool enabled;
            public string youtubeId;

            // State of the last sync, for display only.
            public string youtubeTitle;
            public string lastSync;
            public string lastResult;
            public bool lastFailed;
        }

        public Entry Find(string key) => entries.Find(e => e.playlistKey == key);

        public void Persist() => Save(true);
    }
}
