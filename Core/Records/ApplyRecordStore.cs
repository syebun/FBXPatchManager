using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Syebun.FbxPatchManager.Core.Records
{
    /// <summary>適用記録（ApplyRecords.json）の読み書き。同じパッチID・ターゲット・出力先の記録は1件だけ持つ。</summary>
    public sealed class ApplyRecordStore
    {
        sealed class FileModel
        {
            [JsonProperty("formatVersion")] public int FormatVersion = 1;
            [JsonProperty("records")] public List<ApplyRecord> Records = new List<ApplyRecord>();
        }

        readonly string _path;
        FileModel _model = new FileModel();

        public ApplyRecordStore(string path)
        {
            _path = path;
            Reload();
        }

        public IReadOnlyList<ApplyRecord> Records => _model.Records;

        public void Reload()
        {
            if (!File.Exists(_path))
            {
                _model = new FileModel();
                return;
            }
            try
            {
                _model = JsonConvert.DeserializeObject<FileModel>(File.ReadAllText(_path)) ?? new FileModel();
            }
            catch (JsonException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, "ApplyRecords.json is broken: " + e.Message, e);
            }
        }

        /// <summary>そのパッチ・ターゲットの最新の記録。</summary>
        public ApplyRecord FindLatest(string patchId, string targetKey) =>
            _model.Records.LastOrDefault(r => r.PatchId == patchId && r.TargetKey == targetKey);

        public IEnumerable<ApplyRecord> FindAll(string patchId, string targetKey) =>
            _model.Records.Where(r => r.PatchId == patchId && r.TargetKey == targetKey);

        public void Upsert(ApplyRecord record)
        {
            _model.Records.RemoveAll(r => r.PatchId == record.PatchId && r.TargetKey == record.TargetKey &&
                                          string.Equals(r.OutputPath, record.OutputPath, StringComparison.OrdinalIgnoreCase));
            _model.Records.Add(record);
            Save();
        }

        public void Remove(ApplyRecord record)
        {
            _model.Records.Remove(record);
            Save();
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllText(_path, JsonConvert.SerializeObject(_model, Formatting.Indented));
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
        }
    }
}
