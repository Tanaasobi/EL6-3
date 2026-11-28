using System;
using UnityEngine;
using UnityEngine.UI;

namespace Team3.Game.UI
{
    /// <summary>
    /// 最初の画面。名前と参加コードを入力して参加する。
    /// PC 版では進行役としてサーバーを立てるボタンも出す（WebGL ではサーバーになれない）。
    /// </summary>
    public class ConnectScreen : MonoBehaviour
    {
        private const string PrefName = "team3.name";
        private const string PrefCode = "team3.code";
        private const string PrefAddress = "team3.address";
        public const ushort LocalPort = 7777;

        /// <summary>ゲームのタイトル（接続画面とブラウザのタブに出る）。</summary>
        public const string GameTitle = "ドパトレーダー.io";

        public event Action<string, string> JoinRequested;          // name, code
        public event Action HostRelayRequested;
        public event Action LocalHostRequested;
        public event Action<string, string> LocalJoinRequested;     // name, address

        private InputField _name;
        private InputField _code;
        private InputField _address;
        private Text _status;
        private Button[] _buttons;

        public static ConnectScreen Create(Transform parent)
        {
            var root = UIFactory.Rect("ConnectScreen", parent);
            UIFactory.Stretch(root);
            var screen = root.gameObject.AddComponent<ConnectScreen>();
            screen.Build(root);
            return screen;
        }

        private RectTransform _root;
        private RectTransform _column;
        private static readonly Vector2 ColumnSize = new Vector2(860, 1400);

        private void Update()
        {
            // 横画面（PC）でも収まるよう、入りきらなければ縮小する
            var size = _root.rect.size;
            float scale = Mathf.Min(1f, size.x / (ColumnSize.x + 40), size.y / (ColumnSize.y + 40));
            if (scale > 0 && !Mathf.Approximately(_column.localScale.x, scale))
                _column.localScale = new Vector3(scale, scale, 1);
        }

        private void Build(RectTransform root)
        {
            _root = root;
            var column = UIFactory.Rect("Column", root);
            _column = column;
            column.anchorMin = new Vector2(0.5f, 0.5f);
            column.anchorMax = new Vector2(0.5f, 0.5f);
            column.sizeDelta = ColumnSize;
            var layout = UIFactory.Vertical(column, 24, 0);
            layout.childAlignment = TextAnchor.MiddleCenter;

            UIFactory.Size(UIFactory.Label(column, GameTitle, 80, TextAnchor.MiddleCenter), height: 140);
            UIFactory.Size(UIFactory.Label(column, "能力値を売り買いして、最終決戦に挑もう", 32, TextAnchor.MiddleCenter, UIFactory.SubTextColor), height: 60);

            UIFactory.Size(UIFactory.Label(column, "名前", 32), height: 44);
            _name = UIFactory.Size(UIFactory.Input(column, "名前を入力", 44), height: 110);
            _name.characterLimit = 16;
            _name.text = PlayerPrefs.GetString(PrefName, "");
            WebTextInput.Attach(_name, "名前を入力してください（16文字まで）");

            UIFactory.Size(UIFactory.Label(column, "参加コード", 32), height: 44);
            _code = UIFactory.Size(UIFactory.Input(column, "ABC123", 44), height: 110);
            _code.characterLimit = 12;
            _code.characterValidation = InputField.CharacterValidation.Alphanumeric;
            _code.text = PlayerPrefs.GetString(PrefCode, "");
            string urlCode = GetQueryParameter(Application.absoluteURL, "code");
            if (!string.IsNullOrEmpty(urlCode)) _code.text = urlCode.ToUpperInvariant();

            var join = UIFactory.Size(UIFactory.Button(column, "参加する", 48, UIFactory.Accent, OnJoin), height: 140);

            _status = UIFactory.Size(UIFactory.Label(column, "", 28, TextAnchor.UpperCenter, UIFactory.SubTextColor), height: 200);
            _status.verticalOverflow = VerticalWrapMode.Overflow;

#if !UNITY_WEBGL || UNITY_EDITOR
            UIFactory.Size(UIFactory.Label(column, "進行役（PC）", 30, TextAnchor.MiddleLeft, UIFactory.SubTextColor), height: 44);
            var host = UIFactory.Size(UIFactory.Button(column, "ゲームを主催する（Relay）", 38, UIFactory.PanelLight, () => HostRelayRequested?.Invoke()), height: 110);

            UIFactory.Size(UIFactory.Label(column, "開発用（Relay なし）", 30, TextAnchor.MiddleLeft, UIFactory.SubTextColor), height: 44);
            var devRow = UIFactory.Rect("DevRow", column);
            UIFactory.Size(devRow, height: 100);
            UIFactory.Horizontal(devRow, 16).childForceExpandWidth = true;
            _address = UIFactory.Size(UIFactory.Input(devRow, "127.0.0.1", 34), flexW: 2);
            _address.text = PlayerPrefs.GetString(PrefAddress, "127.0.0.1");
            var localHost = UIFactory.Size(UIFactory.Button(devRow, "ローカル主催", 30, UIFactory.PanelLight, () => LocalHostRequested?.Invoke()), flexW: 1);
            var localJoin = UIFactory.Size(UIFactory.Button(devRow, "ローカル参加", 30, UIFactory.PanelLight, OnLocalJoin), flexW: 1);
            _buttons = new[] { join, host, localHost, localJoin };
#else
            _buttons = new[] { join };
#endif
        }

        /// <summary>URL のクエリ（?code=ABC123）から値を取り出す。WebGL でページの URL に参加コードを埋め込む用。</summary>
        private static string GetQueryParameter(string url, string key)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOf('?');
            if (q < 0) return null;
            string query = url.Substring(q + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);
            foreach (var pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (pair.Substring(0, eq) == key) return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return null;
        }

        public void SetStatus(string message, bool isError = false)
        {
            _status.text = message ?? "";
            _status.color = isError ? UIFactory.Down : UIFactory.SubTextColor;
        }

        public void SetBusy(bool busy)
        {
            foreach (var b in _buttons) b.interactable = !busy;
        }

        private void OnJoin()
        {
            string name = _name.text.Trim();
            string code = _code.text.Trim().ToUpperInvariant();
            if (name.Length == 0)
            {
                SetStatus("名前を入力してください", true);
                return;
            }
            if (code.Length == 0)
            {
                SetStatus("参加コードを入力してください", true);
                return;
            }
            PlayerPrefs.SetString(PrefName, name);
            PlayerPrefs.SetString(PrefCode, code);
            PlayerPrefs.Save();
            JoinRequested?.Invoke(name, code);
        }

        private void OnLocalJoin()
        {
            string name = _name.text.Trim();
            if (name.Length == 0)
            {
                SetStatus("名前を入力してください", true);
                return;
            }
            string address = _address != null ? _address.text.Trim() : "127.0.0.1";
            PlayerPrefs.SetString(PrefName, name);
            PlayerPrefs.SetString(PrefAddress, address);
            PlayerPrefs.Save();
            LocalJoinRequested?.Invoke(name, address);
        }
    }
}
