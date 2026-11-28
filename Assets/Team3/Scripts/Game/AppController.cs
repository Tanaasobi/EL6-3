using System;
using System.Collections;
using System.Threading.Tasks;
using Team3.Game.Battle;
using Team3.Game.Network;
using Team3.Game.UI;
using Team3.Market;
using Team3.Battle;
using Unity.Netcode;
using UnityEngine;

namespace Team3.Game
{
    /// <summary>
    /// アプリ全体の入口。UI を組み立て、接続画面 → プレイヤー画面 / 進行役画面 を切り替える。
    /// 戦闘フェーズの間は取引画面を隠し、戦闘画面（BattleView）と HUD を表示する。
    /// </summary>
    public class AppController : MonoBehaviour
    {
        [SerializeField] private MarketSession _session;
        [SerializeField] private bool _startLocalTestMode;
        [Header("Battle Audio")]
        [SerializeField] private AudioClip _battleBgm;
        [SerializeField] private AudioClip _shotSound;
        [SerializeField] private AudioClip _killSound;
        [SerializeField] private AudioClip _deathSound;
        [SerializeField, Range(0f, 1f)] private float _bgmVolume = 0.55f;
        [SerializeField, Range(0f, 1f)] private float _sfxVolume = 0.8f;
        [SerializeField, Range(0.5f, 1.5f)] private float _shotPitchMin = 0.92f;
        [SerializeField, Range(0.5f, 1.5f)] private float _shotPitchMax = 1.08f;

        private static AppController _instance;

        private ConnectScreen _connect;
        private PlayerScreen _player;
        private HostScreen _host;
        private BattleHud _battleHud;
        private GameObject _background;
        private Mode _mode = Mode.Connect;
        private bool _busy;
        private AudioSource _bgmSource;
        private AudioSource _sfxSource;
        private AudioSource _shotSource;
        private BattleSimulation _audioSimulation;
        private int _audioEventCursor;

        private enum Mode
        {
            Connect,
            Player,
            Host,
        }
#if !UNITY_WEBGL || UNITY_EDITOR
        private WebGLFileServer _webServer;
#endif

        private void Start()
        {
            // シーンのマージなどで App が 2 つになると、画面（Canvas）が 2 組でき、
            // 片方の接続画面が戦闘画面を覆い隠してしまう。2 つ目以降は止める。
            if (FindObjectsByType<AppController>(FindObjectsSortMode.None).Length > 1 && _instance != null && _instance != this)
            {
                Debug.LogError("[AppController] シーンに App（AppController）が複数あります。重複した方を無効にしました。シーンを確認してください。", this);
                enabled = false;
                return;
            }
            _instance = this;

            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Application.runInBackground = true; // 進行役 PC がフォーカスを失っても市場を止めない
            EnsureAudioListener();
            _bgmSource = gameObject.AddComponent<AudioSource>();
            _bgmSource.loop = true;
            _bgmSource.playOnAwake = false;
            _bgmSource.volume = _bgmVolume;
            _sfxSource = gameObject.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;
            _sfxSource.volume = _sfxVolume;
            _shotSource = gameObject.AddComponent<AudioSource>();
            _shotSource.playOnAwake = false;
            _shotSource.volume = _sfxVolume;

            if (_session == null) _session = FindAnyObjectByType<MarketSession>();
            if (_session == null || NetworkManager.Singleton == null)
            {
                Debug.LogError("[AppController] シーンに MarketSession / NetworkManager がありません。メニュー Team3 > Setup Base Scene を実行してください。");
                return;
            }

            UIFactory.EnsureEventSystem();
            var canvas = UIFactory.CreateCanvas("UI", new Vector2(1080, 1920));
            var bg = UIFactory.Panel("Background", canvas.transform, UIFactory.Background);
            UIFactory.Stretch(bg.rectTransform);
            _background = bg.gameObject;

            BattleView.Create();
            _connect = ConnectScreen.Create(canvas.transform);
            _player = PlayerScreen.Create(canvas.transform);
            _host = HostScreen.Create(canvas.transform);
            _battleHud = BattleHud.Create(canvas.transform);

            _connect.JoinRequested += (name, code) => Run(() => JoinRelay(name, code));
            _connect.HostRelayRequested += () => Run(HostRelay);
            _connect.LocalHostRequested += () => Run(HostLocal);
            _connect.LocalJoinRequested += (name, address) => Run(() => JoinLocal(name, address));
            _host.StartBattleRequested += () => BattleSession.Instance?.StartBattle();
            _battleHud.NewRoundRequested += () => _session.ResetRound();

            NetworkManager.Singleton.OnClientStopped += OnClientStopped;
            NetworkManager.Singleton.OnServerStopped += OnServerStopped;
            if (_session.Config != null) NetworkConnector.MaxPlayers = _session.Config.MaxPlayers;

            if (_startLocalTestMode)
            {
                Run(HostLocal);
                StartCoroutine(StartTestBattle());
            }
            else
                ShowConnect(null);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (_connect == null) return; // 重複で無効化された App は何も作っていない
            StopWebServer();
            if (NetworkManager.Singleton == null) return;
            NetworkManager.Singleton.OnClientStopped -= OnClientStopped;
            NetworkManager.Singleton.OnServerStopped -= OnServerStopped;
        }

        // ---------------------------------------------------------------- flows

        private async Task JoinRelay(string name, string code)
        {
            MarketSession.LocalPlayerName = name;
            _connect.SetStatus("接続中…");
            await NetworkConnector.JoinRelayAsync(code);
            ShowPlayer();
        }

        private Task JoinLocal(string name, string address)
        {
            MarketSession.LocalPlayerName = name;
            NetworkConnector.JoinLocal(address, ConnectScreen.LocalPort);
            ShowPlayer();
            return Task.CompletedTask;
        }

        private async Task HostRelay()
        {
            _connect.SetStatus("ゲームを作成中…");
            string code = await NetworkConnector.StartRelayServerAsync();
            // 公開 URL（GitHub Pages）があればそれを案内し、無ければ同じ Wi-Fi 向けに進行役 PC から配信する
            string publicUrl = _session.Config != null ? _session.Config.PlayerWebUrl?.Trim() : null;
            string baseUrl = !string.IsNullOrEmpty(publicUrl) ? publicUrl : StartWebServer();
            ShowHost(code, baseUrl != null ? baseUrl + "?code=" + code : null);
        }

        private Task HostLocal()
        {
            NetworkConnector.StartLocalServer(ConnectScreen.LocalPort);
            ShowHost("LOCAL :" + ConnectScreen.LocalPort, StartWebServer());
            return Task.CompletedTask;
        }

        private IEnumerator StartTestBattle()
        {
            while (_session == null || !_session.IsSpawned || !_session.IsServer)
                yield return null;

            if (!_session.RegisterTestPlayers(6)) yield break;

            _session.StartTrading(1f);
            var exchange = _session.ServerExchange;
            for (int player = 0; player < 6; player++)
            {
                string key = "game-test-" + player;
                for (int asset = 0; asset < exchange.AssetCount; asset++)
                {
                    int amount = 5 + ((player + asset) % 4) * 5;
                    exchange.ExecuteOrder(key, asset, amount, clampToAvailable: true);
                }
            }

            _session.EndTrading();
            BattleSession.Instance?.StartBattle(Team3.Battle.BattleRule.BattleRoyale);
        }

        /// <summary>スマホ用の WebGL 版を配信し、開く URL を返す（配信できなければ null）。</summary>
        private string StartWebServer()
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (_webServer == null) _webServer = WebGLFileServer.TryStart();
            if (_webServer == null) return null;
            var urls = WebGLFileServer.GetUrls(_webServer.Port);
            return urls.Count > 0 ? urls[0] : null;
#else
            return null;
#endif
        }

        private void StopWebServer()
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            _webServer?.Dispose();
            _webServer = null;
#endif
        }

        private async void Run(Func<Task> action)
        {
            if (_busy) return;
            _busy = true;
            _connect.SetBusy(true);
            try
            {
                await action();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                NetworkConnector.Shutdown();
                ShowConnect("失敗しました: " + e.Message + DiagnosticsSuffix(), true);
            }
            finally
            {
                _busy = false;
                _connect.SetBusy(false);
            }
        }

        // ---------------------------------------------------------------- network callbacks

        private void OnClientStopped(bool wasHost)
        {
            if (_mode == Mode.Player)
            {
                string reason = NetworkManager.Singleton.DisconnectReason;
                ShowConnect((string.IsNullOrEmpty(reason) ? "切断されました。同じコードで参加し直すと続きから遊べます" : "切断されました: " + reason)
                            + DiagnosticsSuffix(), true);
            }
        }

        private void OnServerStopped(bool wasHost)
        {
            StopWebServer();
            if (_mode == Mode.Host) ShowConnect("ゲームを終了しました");
        }

        /// <summary>接続画面に添える、直前の段階と直近のエラー（原因調査用）。</summary>
        private static string DiagnosticsSuffix()
        {
            string stage = string.IsNullOrEmpty(DiagnosticsLog.Stage) ? "" : $"\n（{DiagnosticsLog.Stage}で停止）";
            string errors = DiagnosticsLog.Recent(3);
            return stage + (errors.Length > 0 ? "\n<size=22>" + errors + "</size>" : "");
        }

        // ---------------------------------------------------------------- screens

        private void ShowConnect(string message, bool isError = false)
        {
            _mode = Mode.Connect;
            _connect.SetStatus(message, isError);
            ApplyScreens();
        }

        private void ShowPlayer()
        {
            _player.Bind(_session);
            _mode = Mode.Player;
            ApplyScreens();
        }

        private void ShowHost(string joinCode, string playerUrl)
        {
            _host.Bind(_session, joinCode, playerUrl);
            _battleHud.Bind(isHost: true);
            _mode = Mode.Host;
            ApplyScreens();
        }

        private void Update()
        {
            if (_connect != null) ApplyScreens();
            UpdateBattleAudio();
        }

        private void UpdateBattleAudio()
        {
            if (_session == null || _bgmSource == null || _sfxSource == null || _shotSource == null) return;

            bool inBattle = _session.IsSpawned && _session.Phase.Value == GamePhase.Battle;
            _bgmSource.volume = _bgmVolume;
            _sfxSource.volume = _sfxVolume;
            _shotSource.volume = _sfxVolume;
            if (inBattle && _battleBgm != null)
            {
                if (_bgmSource.clip != _battleBgm)
                {
                    _bgmSource.Stop();
                    _bgmSource.clip = _battleBgm;
                }
                if (!_bgmSource.isPlaying) _bgmSource.Play();
            }
            else if (_bgmSource.isPlaying)
            {
                _bgmSource.Stop();
            }

            var simulation = BattleSession.Instance != null ? BattleSession.Instance.Simulation : null;
            if (simulation == null)
            {
                _audioSimulation = null;
                _audioEventCursor = 0;
                return;
            }
            if (simulation != _audioSimulation)
            {
                _audioSimulation = simulation;
                _audioEventCursor = 0;
            }

            int localPlayerId = _session.LocalPlayerId;
            var events = simulation.Events;
            for (; _audioEventCursor < events.Count; _audioEventCursor++)
            {
                var battleEvent = events[_audioEventCursor];
                if (battleEvent.Type == BattleEventType.Shot)
                {
                    if (battleEvent.Killer >= 0 && battleEvent.Killer < simulation.Tanks.Count &&
                        simulation.Tanks[battleEvent.Killer].Player.PlayerId == localPlayerId)
                    {
                        PlayShotSound();
                    }
                    continue;
                }
                if (battleEvent.Type != BattleEventType.Kill) continue;

                if (battleEvent.Killer >= 0 && battleEvent.Killer < simulation.Tanks.Count &&
                    simulation.Tanks[battleEvent.Killer].Player.PlayerId == localPlayerId &&
                    battleEvent.Victim != battleEvent.Killer)
                {
                    PlayBattleSound(_killSound);
                }

                if (battleEvent.Victim >= 0 && battleEvent.Victim < simulation.Tanks.Count &&
                    simulation.Tanks[battleEvent.Victim].Player.PlayerId == localPlayerId)
                {
                    PlayBattleSound(_deathSound);
                }
            }
        }

        private void PlayBattleSound(AudioClip clip)
        {
            if (clip != null && _sfxSource != null) _sfxSource.PlayOneShot(clip, _sfxVolume);
        }

        private void PlayShotSound()
        {
            if (_shotSound == null || _shotSource == null) return;

            float low = Mathf.Min(_shotPitchMin, _shotPitchMax);
            float high = Mathf.Max(_shotPitchMin, _shotPitchMax);
            _shotSource.pitch = UnityEngine.Random.Range(low, high);
            _shotSource.PlayOneShot(_shotSound, _sfxVolume);
        }

        private static void EnsureAudioListener()
        {
            if (FindAnyObjectByType<AudioListener>() != null) return;

            Camera listenerCamera = Camera.main;
            if (listenerCamera == null) listenerCamera = FindAnyObjectByType<Camera>();
            if (listenerCamera != null)
            {
                listenerCamera.gameObject.AddComponent<AudioListener>();
                return;
            }

            Debug.LogError("[AppController] AudioListener を追加できる Camera がシーンにありません。");
        }

        /// <summary>今のモードとフェーズに合わせて画面の表示を切り替える。</summary>
        private void ApplyScreens()
        {
            bool battle = false;
            if (_mode != Mode.Connect && _session != null && _session.IsSpawned && BattleSession.Instance != null)
            {
                var phase = _session.Phase.Value;
                battle = (phase == GamePhase.Battle || phase == GamePhase.BattleResult) && BattleSession.Instance.Simulation != null;
            }

            if (_mode == Mode.Player && battle && !_battleHud.gameObject.activeSelf) _battleHud.Bind(isHost: false);

            SetActive(_background, !battle);
            SetActive(_connect.gameObject, _mode == Mode.Connect);
            SetActive(_player.gameObject, _mode == Mode.Player && !battle);
            SetActive(_host.gameObject, _mode == Mode.Host && !battle);
            SetActive(_battleHud.gameObject, battle);
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go.activeSelf != active) go.SetActive(active);
        }
    }
}
