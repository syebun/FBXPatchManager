using System;
using System.IO;
using Syebun.FbxPatchManager.Services;
using UnityEngine;

namespace Syebun.FbxPatchManager.Logging
{
    /// <summary>Consoleと日別のログファイルに書く。絶対パスは書かない（プロジェクトからの相対パスにする）。</summary>
    public static class FpmLog
    {
        const string Prefix = "[FPM] ";

        public static void Info(string message)
        {
            Debug.Log(Prefix + message);
            Append("INFO", message);
        }

        public static void Warn(string message)
        {
            Debug.LogWarning(Prefix + message);
            Append("WARN", message);
        }

        public static void Error(string message)
        {
            Debug.LogError(Prefix + message);
            Append("ERROR", message);
        }

        static void Append(string level, string message)
        {
            try
            {
                Directory.CreateDirectory(FpmPaths.LogDirectory);
                var file = Path.Combine(FpmPaths.LogDirectory, DateTime.Now.ToString("yyyyMMdd") + ".log");
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss} {level} {message}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // ログの書き込み失敗で処理を止めない。
            }
        }
    }
}
