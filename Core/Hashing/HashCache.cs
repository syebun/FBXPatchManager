using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Syebun.FbxPatchManager.Core.Hashing
{
    /// <summary>パス・サイズ・更新日時をキーにしたSHA-256のキャッシュ。消えても再計算すればよい。</summary>
    public sealed class HashCache
    {
        sealed class Entry
        {
            [JsonProperty("size")] public long Size;
            [JsonProperty("mtime")] public long LastWriteTicks;
            [JsonProperty("sha256")] public string Sha256;
        }

        sealed class FileModel
        {
            [JsonProperty("formatVersion")] public int FormatVersion = 1;
            [JsonProperty("entries")] public Dictionary<string, Entry> Entries = new Dictionary<string, Entry>();
        }

        readonly string _path;
        FileModel _model = new FileModel();
        bool _dirty;

        public HashCache(string path)
        {
            _path = path;
            Load();
        }

        public bool TryGet(string key, long size, DateTime lastWriteUtc, out string sha256)
        {
            sha256 = null;
            if (!_model.Entries.TryGetValue(key, out var e)) return false;
            if (e.Size != size || e.LastWriteTicks != lastWriteUtc.Ticks) return false;
            sha256 = e.Sha256;
            return true;
        }

        public void Set(string key, long size, DateTime lastWriteUtc, string sha256)
        {
            _model.Entries[key] = new Entry { Size = size, LastWriteTicks = lastWriteUtc.Ticks, Sha256 = sha256 };
            _dirty = true;
        }

        public void Clear()
        {
            _model = new FileModel();
            _dirty = true;
            Save();
        }

        public void Save()
        {
            if (!_dirty || string.IsNullOrEmpty(_path)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllText(_path, JsonConvert.SerializeObject(_model, Formatting.None));
                _dirty = false;
            }
            catch (IOException)
            {
                // キャッシュは失われても再計算できるため、保存失敗は無視する。
            }
        }

        void Load()
        {
            if (string.IsNullOrEmpty(_path) || !File.Exists(_path)) return;
            try
            {
                _model = JsonConvert.DeserializeObject<FileModel>(File.ReadAllText(_path)) ?? new FileModel();
            }
            catch (Exception)
            {
                _model = new FileModel();
            }
        }
    }
}
