using System;
using UnityEditor.PackageManager;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// Variantの組み替えに使う一時的な追加シーン（内部設計書8・14.1）。保存せずに閉じ、利用者のシーンには触れない。
    /// プレビューシーンでは一番外側のインスタンスを差し替えられないため使わない。
    /// 未保存の無題シーンが開いているとUnityは新しい追加シーンを作れないため、そのときはパッケージ内の空のシーン
    /// （FpmWorkScene.unity）を追加で開いて使う。どちらも保存はしない。
    /// </summary>
    public sealed class TemporaryScene : IDisposable
    {
        const string WorkSceneName = "FpmWorkScene.unity";

        public Scene Scene { get; }

        public TemporaryScene()
        {
            var active = SceneManager.GetActiveScene();
            try
            {
                Scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            }
            catch (InvalidOperationException)
            {
                var path = WorkScenePath;
                var leftover = SceneManager.GetSceneByPath(path);
                if (leftover.IsValid()) EditorSceneManager.CloseScene(leftover, true);
                Scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            }
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
        }

        static string WorkScenePath
        {
            get
            {
                var info = PackageInfo.FindForAssembly(typeof(TemporaryScene).Assembly);
                var root = info != null ? info.assetPath : "Packages/" + Services.FpmPaths.PackageName;
                return $"{root}/Editor/Prefabs/{WorkSceneName}";
            }
        }

        public void Dispose()
        {
            if (Scene.IsValid()) EditorSceneManager.CloseScene(Scene, true);
        }
    }
}
