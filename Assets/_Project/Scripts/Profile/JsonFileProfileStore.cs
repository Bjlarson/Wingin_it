using System;
using System.IO;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// Keeps the profile as JSON in a file (by default in the app's persistent data folder). Saves write a temp file
    /// first and swap it in, so a crash mid-save leaves the old profile (or the new one), never half of each. A save
    /// that can't be read is moved aside to "*.corrupt" instead of being overwritten, so the coins can be recovered.
    /// </summary>
    public sealed class JsonFileProfileStore : IProfileStore
    {
        public const string FileName = "profile.json";

        readonly string _path;

        public JsonFileProfileStore(string path) => _path = path;

        public static string DefaultPath => Path.Combine(Application.persistentDataPath, FileName);

        string TempPath => _path + ".tmp";

        public ProfileData Load()
        {
            // A crash between deleting the old file and moving the new one in leaves only the temp file.
            string path = File.Exists(_path) ? _path : File.Exists(TempPath) ? TempPath : null;
            if (path == null)
                return null;
            try
            {
                string json = File.ReadAllText(path);
                var data = new ProfileData();
                JsonUtility.FromJsonOverwrite(json, data); // fields missing from an older save keep their defaults
                return data;
            }
            catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[Profile] Couldn't read {path} ({e.Message}); starting a new profile");
                try
                {
                    File.Copy(path, _path + ".corrupt", true);
                }
                catch (IOException)
                {
                    // keeping the bad copy is best effort
                }
                return null;
            }
        }

        public void Save(ProfileData data)
        {
            string dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(TempPath, JsonUtility.ToJson(data, true));
            if (File.Exists(_path))
                File.Delete(_path);
            File.Move(TempPath, _path);
        }
    }
}
