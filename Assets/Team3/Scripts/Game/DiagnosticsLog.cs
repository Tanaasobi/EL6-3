using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Team3.Game
{
    /// <summary>
    /// 画面に出すための、直近のエラー・警告ログ。
    /// スマホのブラウザでは開発者ツールのログを見にくいので、接続できないときの原因を画面に表示するために使う。
    /// </summary>
    public static class DiagnosticsLog
    {
        private const int MaxLines = 8;
        private static readonly Queue<string> Lines = new Queue<string>();
        private static readonly object Lock = new object();
        private static bool _installed;

        /// <summary>接続処理の今の段階（画面表示用）。</summary>
        public static string Stage { get; set; } = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (_installed) return;
            _installed = true;
            Application.logMessageReceivedThreaded += OnLog;
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Log) return;
            string line = $"[{type}] {FirstLine(message)}";
            lock (Lock)
            {
                Lines.Enqueue(line.Length > 300 ? line.Substring(0, 300) + "…" : line);
                while (Lines.Count > MaxLines) Lines.Dequeue();
            }
        }

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int nl = s.IndexOf('\n');
            return nl >= 0 ? s.Substring(0, nl) : s;
        }

        public static void Clear()
        {
            lock (Lock) Lines.Clear();
        }

        /// <summary>直近のエラー・警告（新しいものが下）。無ければ空文字。</summary>
        public static string Recent(int max = MaxLines)
        {
            lock (Lock)
            {
                if (Lines.Count == 0) return "";
                var sb = new StringBuilder();
                int skip = Mathf.Max(0, Lines.Count - max);
                foreach (var l in Lines)
                {
                    if (skip-- > 0) continue;
                    sb.AppendLine(l);
                }
                return sb.ToString();
            }
        }
    }
}
