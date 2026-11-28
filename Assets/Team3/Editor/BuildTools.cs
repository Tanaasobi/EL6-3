using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Team3.EditorTools
{
    /// <summary>
    /// ビルド用メニュー。
    ///   Team3 > Build > All            WebGL（プレイヤー用）→ Windows（進行役用）の順に作り、WebGL を進行役フォルダへ同梱
    ///   Team3 > Build > WebGL (Players) プレイヤー用だけ（エディタで HOST したときもここから配信される）
    ///   Team3 > Build > Host (Windows)  進行役用だけ
    ///
    /// 出力: Builds/WebGL, Builds/Host/EL6th_Team3_Host.exe（+ Builds/Host/WebGL）
    /// 進行役は Builds/Host フォルダごと持っていき、exe を起動するだけでよい。
    /// </summary>
    public static class BuildTools
    {
        private const string ScenePath = "Assets/Team3/Scenes/Main.unity";
        private const string WebGLDir = "Builds/WebGL";
        private const string HostDir = "Builds/Host";
        private const string HostExe = HostDir + "/EL6th_Team3_Host.exe";

        [MenuItem("Team3/Build/All (WebGL + Host)", priority = 100)]
        public static void BuildAll()
        {
            if (!BuildWebGLInternal()) return;
            if (!BuildHostInternal()) return;
            Reveal(HostDir);
        }

        [MenuItem("Team3/Build/WebGL (Players)", priority = 111)]
        public static void BuildWebGL()
        {
            if (BuildWebGLInternal()) Reveal(WebGLDir);
        }

        [MenuItem("Team3/Build/Host (Windows)", priority = 112)]
        public static void BuildHost()
        {
            if (BuildHostInternal()) Reveal(HostDir);
        }

        /// <summary>GitHub Pages 公開用。WebGL をビルドして成否を返す。</summary>
        public static bool BuildWebGLForPublish() => BuildWebGLInternal();

        private static bool BuildWebGLInternal()
        {
            if (!CheckScene()) return false;

            // ブラウザのタブ・WebGL のページに出るアプリ名
            PlayerSettings.productName = Team3.Game.UI.ConnectScreen.GameTitle;

            // GitHub Pages は .gz に Content-Encoding ヘッダーを付けないので、ブラウザ側（JS）で展開する設定にする。
            // この設定なら進行役 PC の簡易サーバーからもそのまま配信できる
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            // 公開し直したときにスマホに古いファイルが残らないよう、ファイル名に中身のハッシュを付ける
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            // WebAssembly 2023（ネイティブの例外処理など）を使う。
            // 使わないと try/catch のたびに JavaScript の中継関数（invoke_*）を経由し、呼び出しの深さの上限が小さい
            // iPhone のブラウザで「RangeError: Maximum call stack size exceeded」になる。
            // 対応: iOS 16.4 以降の Safari / 最近の Chrome・Edge・Firefox。
            PlayerSettings.WebGL.wasm2023 = true;
            // コード削除が強すぎると Netcode / Services の型が消えることがあるので控えめにする
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Minimal);

            return Build(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = WebGLDir,
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL,
                options = BuildOptions.None,
            });
        }

        private static bool BuildHostInternal()
        {
            if (!CheckScene()) return false;

            bool ok = Build(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = HostExe,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            });
            if (!ok) return false;

            // WebGL 版を同梱（進行役アプリが exe の隣の WebGL フォルダを配信する）
            string dest = Path.Combine(HostDir, "WebGL");
            if (Directory.Exists(dest)) FileUtil.DeleteFileOrDirectory(dest);
            if (File.Exists(Path.Combine(WebGLDir, "index.html")))
            {
                FileUtil.CopyFileOrDirectory(WebGLDir, dest);
                Debug.Log($"[Team3] WebGL 版を {dest} に同梱しました");
            }
            else
            {
                Debug.LogWarning("[Team3] WebGL 版がまだありません。スマホ配信するには Team3 > Build > All を使ってください。");
            }
            return true;
        }

        private static bool Build(BuildPlayerOptions options)
        {
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[Team3] ビルド成功: {options.target} → {options.locationPathName}（{summary.totalSize / (1024f * 1024f):0.0} MB, {summary.totalTime.TotalSeconds:0} 秒）");
                return true;
            }
            Debug.LogError($"[Team3] ビルド失敗: {options.target}（{summary.result}, エラー {summary.totalErrors} 件）。Console を確認してください。");
            return false;
        }

        private static bool CheckScene()
        {
            if (File.Exists(ScenePath)) return true;
            EditorUtility.DisplayDialog("Team3", "シーンがありません。先に Team3 > Setup Base Scene を実行してください。", "OK");
            return false;
        }

        private static void Reveal(string path)
        {
            if (Directory.Exists(path)) EditorUtility.RevealInFinder(path);
        }
    }
}
