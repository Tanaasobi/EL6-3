using System;
using System.Collections.Generic;
using System.Text;
using Team3.Battle;
using Team3.Game.Client;
using Team3.Game.Network;
using Team3.Market;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Team3.Game.UI
{
    /// <summary>
    /// 進行役 PC の画面（横画面・大画面への投影を想定）。
    /// 参加受付中は QR コード・参加コードを大きく出し、取引が始まったら隠してグラフとニュースを大きく表示する。
    /// ボタンは「次に進める」ものだけを、必要なときにだけ出す。
    /// 各グラフの補足行に、対応する能力値・直近の売買の傾向・全員の保有数合計を出す。
    /// </summary>
    public class HostScreen : MonoBehaviour
    {
        public event Action StartBattleRequested;

        private MarketSession _session;
        private ClientMarketState _state;

        private Text _playersText;
        private Text _phaseText;
        private Button _action;
        private Text _actionLabel;
        private RectTransform _grid;
        private readonly List<ChartView> _charts = new List<ChartView>();
        private Text _news;

        // 参加受付パネル（Lobby のときだけ表示）
        private Image _lobby;
        private RawImage _qrImage;
        private Text _lobbyCode;
        private Text _lobbyUrl;
        private Text _lobbyPlayers;
        private Texture2D _qrTexture;

        private bool _pricesDirty = true;
        private bool _chartsDirty = true;
        private bool _newsDirty = true;
        private float _trendTimer;

        public static HostScreen Create(Transform parent)
        {
            var root = UIFactory.Rect("HostScreen", parent);
            UIFactory.Stretch(root);
            var screen = root.gameObject.AddComponent<HostScreen>();
            screen.Build(root);
            return screen;
        }

        /// <param name="playerUrl">スマホで開く URL。配信していなければ null。</param>
        public void Bind(MarketSession session, string joinCode, string playerUrl)
        {
            Unbind();
            _session = session;
            _state = session.LocalState;
            _state.MarketInfoChanged += OnMarketInfo;
            _state.PricesChanged += OnPrices;
            _state.NewsAdded += OnNews;
            if (_qrTexture != null) Destroy(_qrTexture);
            _qrTexture = string.IsNullOrEmpty(playerUrl) ? null : UIFactory.QrTexture(playerUrl);
            _qrImage.texture = _qrTexture;
            UIFactory.SetActive(_qrImage, _qrTexture != null);
            _lobbyCode.text = $"参加コード  <color={UIFactory.Hex(UIFactory.Accent)}><b>{joinCode}</b></color>";
            _lobbyUrl.text = string.IsNullOrEmpty(playerUrl)
                ? "<color=#888888>Web 版を配信していません（Team3 > Build で作成）</color>"
                : playerUrl;
            _chartsDirty = true;
            _pricesDirty = true;
            _newsDirty = true;
        }

        private void OnDestroy()
        {
            Unbind();
            if (_qrTexture != null) Destroy(_qrTexture);
        }

        private void Unbind()
        {
            if (_state == null) return;
            _state.MarketInfoChanged -= OnMarketInfo;
            _state.PricesChanged -= OnPrices;
            _state.NewsAdded -= OnNews;
            _state = null;
            _session = null;
        }

        private void OnMarketInfo() { _chartsDirty = true; _pricesDirty = true; }
        private void OnPrices() => _pricesDirty = true;
        private void OnNews(string _) => _newsDirty = true;

        // ---------------------------------------------------------------- build

        private void Build(RectTransform root)
        {
            // 画面のほぼ全部をグラフ（左）とニュース（右）に使う。見出し帯は置かず、状態はニュース欄の上に出す
            var body = UIFactory.Rect("Body", root);
            UIFactory.Stretch(body);
            UIFactory.Horizontal(body, 10, 10);

            _grid = UIFactory.Rect("Charts", body);
            UIFactory.Size(_grid, flexW: 1);
            UIFactory.Vertical(_grid, 10).childForceExpandHeight = true;

            var right = UIFactory.Rect("News", body);
            UIFactory.Size(right, width: 480);
            UIFactory.Vertical(right, 6);

            var status = UIFactory.Rect("Status", right);
            UIFactory.Size(status, height: 64);
            UIFactory.Horizontal(status, 12);
            _phaseText = UIFactory.Size(UIFactory.Label(status, "", 44, TextAnchor.MiddleLeft), flexW: 1);
            _playersText = UIFactory.Size(UIFactory.Label(status, "", 30, TextAnchor.MiddleRight, UIFactory.SubTextColor), width: 180);

            _action = UIFactory.Size(UIFactory.Button(right, "", 40, UIFactory.Accent, OnAction), height: 100);
            _actionLabel = UIFactory.ButtonLabel(_action);

            _news = UIFactory.ScrollText(right, 28, out var newsRoot);
            UIFactory.Size(newsRoot, flexH: 1);
            _news.lineSpacing = 1.15f;

            BuildLobbyPanel(root);
        }

        /// <summary>参加受付中に出す、QR コード・参加コード・人数・取引開始ボタンの大きなパネル。</summary>
        private void BuildLobbyPanel(RectTransform root)
        {
            _lobby = UIFactory.Panel("Lobby", root, UIFactory.Background);
            UIFactory.Stretch(_lobby.rectTransform);
            var row = UIFactory.Horizontal(_lobby.rectTransform, 60, 60);
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childForceExpandHeight = false;

            _qrImage = UIFactory.Rect("QR", _lobby.transform).gameObject.AddComponent<RawImage>();
            UIFactory.Size(_qrImage, height: 760, width: 760);

            var info = UIFactory.Rect("Info", _lobby.transform);
            UIFactory.Size(info, height: 760, flexW: 1);
            var col = UIFactory.Vertical(info, 24);
            col.childAlignment = TextAnchor.MiddleLeft;

            UIFactory.Size(UIFactory.Label(info, "参加受付中", 44, TextAnchor.MiddleLeft, UIFactory.SubTextColor), height: 70);
            UIFactory.Size(UIFactory.Label(info, "スマホのカメラで QR コードを読み取って参加してください", 52, TextAnchor.MiddleLeft), height: 150);
            _lobbyCode = UIFactory.Size(UIFactory.Label(info, "", 56, TextAnchor.MiddleLeft), height: 90);
            _lobbyUrl = UIFactory.Size(UIFactory.Label(info, "", 28, TextAnchor.MiddleLeft, UIFactory.SubTextColor), height: 50);
            _lobbyUrl.horizontalOverflow = HorizontalWrapMode.Overflow;
            _lobbyPlayers = UIFactory.Size(UIFactory.Label(info, "", 64, TextAnchor.MiddleLeft, UIFactory.Accent), height: 110);
            UIFactory.Size(UIFactory.Button(info, "取引開始", 52, Color.Lerp(UIFactory.Up, Color.black, 0.25f), OnAction), height: 140, width: 560);
        }

        private void RebuildCharts()
        {
            foreach (Transform child in _grid) Destroy(child.gameObject);
            _charts.Clear();
            if (_state == null || !_state.HasMarketInfo) return;

            // 2 段に分け、各段のグラフは横いっぱいに広げる（空きマスを作らない）。例: 5 銘柄なら 3 + 2
            int count = _state.AssetCount;
            int rows = count <= 3 ? 1 : 2;
            int perRow = Mathf.CeilToInt(count / (float)rows);
            for (int r = 0, index = 0; r < rows; r++)
            {
                var rowRt = UIFactory.Rect("Row" + r, _grid);
                UIFactory.Size(rowRt, flexH: 1);
                UIFactory.Horizontal(rowRt, 10).childForceExpandWidth = true;
                for (int c = 0; c < perRow && index < count; c++, index++)
                {
                    var chart = UIFactory.Size(ChartView.Create(rowRt, 30, 40), flexW: 1);
                    chart.Bind(index, _session.Config != null ? _session.Config.GetAssetColor(index) : Color.white);
                    _charts.Add(chart);
                }
            }
            _trendTimer = 0;
        }

        // ---------------------------------------------------------------- actions

        /// <summary>今のフェーズで次に進めるボタン（取引開始 / バトル開始）。</summary>
        private void OnAction()
        {
            if (_session == null) return;
            switch (_session.Phase.Value)
            {
                case GamePhase.Lobby:
                    _session.StartTrading(_session.Config != null ? _session.Config.DefaultTradingSeconds : 180f);
                    break;
                case GamePhase.Finished:
                    StartBattleRequested?.Invoke();
                    break;
            }
        }

        // ---------------------------------------------------------------- update

        private void Update()
        {
            if (_session == null || _state == null || !_session.IsSpawned) return;

            // デバッグ用: O キーで取引をすぐ終了する（エディタ・Development ビルドのみ）
            if (Debug.isDebugBuild && _session.Phase.Value == GamePhase.Trading &&
                Keyboard.current != null && Keyboard.current.oKey.wasPressedThisFrame)
            {
                Debug.Log("[HostScreen] O キーで取引を終了しました（デバッグ）");
                _session.EndTrading();
            }

            if (_chartsDirty && _state.HasMarketInfo)
            {
                _chartsDirty = false;
                RebuildCharts();
            }
            if (_pricesDirty)
            {
                _pricesDirty = false;
                foreach (var c in _charts) c.Refresh(_state);
            }

            var phase = _session.Phase.Value;
            UIFactory.SetText(_playersText, $"参加 {_session.ConnectedPlayers.Value} 人");
            switch (phase)
            {
                case GamePhase.Lobby: UIFactory.SetText(_phaseText, "参加受付中"); break;
                case GamePhase.Trading: UIFactory.SetText(_phaseText, "取引中 残り " + UIFactory.FormatTime(_session.RemainingSeconds)); break;
                case GamePhase.Finished: UIFactory.SetText(_phaseText, "取引終了"); break;
                default: UIFactory.SetText(_phaseText, "バトル"); break;
            }

            // 参加受付中は QR のパネルを出し、それ以外は隠す
            bool lobby = phase == GamePhase.Lobby;
            UIFactory.SetActive(_lobby, lobby);
            if (lobby) UIFactory.SetText(_lobbyPlayers, $"参加 {_session.ConnectedPlayers.Value} 人");

            bool showAction = phase == GamePhase.Finished;
            UIFactory.SetActive(_action, showAction);
            if (showAction) UIFactory.SetText(_actionLabel, "バトル開始");

            _trendTimer -= Time.unscaledDeltaTime;
            if (_trendTimer <= 0)
            {
                _trendTimer = 1f;
                RefreshTrends();
            }

            if (_newsDirty)
            {
                _newsDirty = false;
                var sb = new StringBuilder();
                foreach (var n in _state.News) sb.AppendLine(n);
                UIFactory.SetText(_news, sb.ToString());
            }
        }

        /// <summary>各グラフの補足行: 対応する能力値・直近の売買の傾向・全員の保有数合計。</summary>
        private void RefreshTrends()
        {
            var exchange = _session.ServerExchange;
            var config = _session.Config;
            if (exchange == null) return;

            foreach (var chart in _charts)
            {
                int i = chart.Asset;
                if (i < 0 || i >= exchange.AssetCount) continue;

                long total = 0;
                foreach (var p in exchange.Players) total += p.GetHolding(i);
                long flow = exchange.GetRecentNetFlow(i);
                string trend = flow > 0 ? $"<color={UIFactory.Hex(UIFactory.Up)}>▲ 買い優勢 +{flow:#,0}</color>"
                    : flow < 0 ? $"<color={UIFactory.Hex(UIFactory.Down)}>▼ 売り優勢 {flow:#,0}</color>"
                    : "― 様子見";
                string stats = config != null ? StatNames(config.Battle, i) : "";
                chart.SetSubtitle($"{stats}    {trend}    全員の保有 {total:#,0}");
            }
        }

        public static string StatNames(BattleSettings battle, int assetIndex)
        {
            var names = new List<string>();
            foreach (var g in battle.Stats)
                if (g.AssetIndex == assetIndex) names.Add(BattleSettings.StatLabel(g.Stat));
            return string.Join("・", names);
        }
    }
}
