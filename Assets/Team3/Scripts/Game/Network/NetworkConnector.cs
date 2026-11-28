using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace Team3.Game.Network
{
    /// <summary>
    /// 接続の開始・終了。
    ///
    /// 本番: Unity Relay 経由（WebSocket/WSS）。進行役 PC が StartRelayServerAsync で
    ///       参加コードを発行し、プレイヤーは JoinRelayAsync で参加する。
    /// 開発: StartLocalServer / JoinLocal で Relay を使わず直接接続する（同一 PC・同一 LAN 向け）。
    ///
    /// ブラウザ（WebGL）から参加できるよう、トランスポートは常に WebSocket を使う。
    /// </summary>
    public static class NetworkConnector
    {
        private const string RelayConnectionType = "wss";

        private static Task _servicesInit;
        private static string _fallbackKey;

        /// <summary>
        /// このクライアントを識別するキー。Relay 利用時は Unity Authentication の PlayerId
        /// （ブラウザを再読み込みしても同じ）。未サインイン時はプロセスごとのランダム値。
        /// </summary>
        public static string PlayerKey
        {
            get
            {
                if (UnityServices.State == ServicesInitializationState.Initialized &&
                    AuthenticationService.Instance.IsSignedIn)
                    return AuthenticationService.Instance.PlayerId;
                return _fallbackKey ??= Guid.NewGuid().ToString("N");
            }
        }

        /// <summary>サーバーとして受け入れる最大人数（進行役は含まない）。StartServer 前に設定する。</summary>
        public static int MaxPlayers { get; set; } = 50;

        // ---------------------------------------------------------------- relay

        /// <summary>Relay でサーバーを起動し、参加コードを返す。</summary>
        public static async Task<string> StartRelayServerAsync()
        {
            await EnsureSignedInAsync();
            var allocation = await RelayService.Instance.CreateAllocationAsync(MaxPlayers);
            string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

            var transport = PrepareTransport();
            transport.SetRelayServerData(allocation.ToRelayServerData(RelayConnectionType));

            ConfigureApproval();
            if (!NetworkManager.Singleton.StartServer())
                throw new InvalidOperationException("サーバーを起動できませんでした");
            return joinCode;
        }

        /// <summary>参加コードで Relay 経由のサーバーへ接続する。</summary>
        public static async Task JoinRelayAsync(string joinCode)
        {
            if (string.IsNullOrWhiteSpace(joinCode)) throw new ArgumentException("参加コードを入力してください");
            DiagnosticsLog.Clear();
            DiagnosticsLog.Stage = "サービスにログイン中";
            await EnsureSignedInAsync();
            DiagnosticsLog.Stage = "Relay に参加中（コード " + joinCode.Trim().ToUpperInvariant() + "）";
            var allocation = await RelayService.Instance.JoinAllocationAsync(joinCode.Trim().ToUpperInvariant());

            var transport = PrepareTransport();
            transport.SetRelayServerData(allocation.ToRelayServerData(RelayConnectionType));

            DiagnosticsLog.Stage = "進行役に接続中（Relay 経由）";
            NetworkManager.Singleton.NetworkConfig.ConnectionData = GameVersion.Payload;
            if (!NetworkManager.Singleton.StartClient())
                throw new InvalidOperationException("クライアントを起動できませんでした");
        }

        // ---------------------------------------------------------------- local (開発用)

        public static void StartLocalServer(ushort port)
        {
            var transport = PrepareTransport();
            transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
            ConfigureApproval();
            if (!NetworkManager.Singleton.StartServer())
                throw new InvalidOperationException($"ポート {port} でサーバーを起動できませんでした");
        }

        public static void JoinLocal(string address, ushort port)
        {
            DiagnosticsLog.Clear();
            DiagnosticsLog.Stage = $"進行役に接続中（{address}:{port}）";
            var transport = PrepareTransport();
            transport.SetConnectionData(string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim(), port);
            NetworkManager.Singleton.NetworkConfig.ConnectionData = GameVersion.Payload;
            if (!NetworkManager.Singleton.StartClient())
                throw new InvalidOperationException("クライアントを起動できませんでした");
        }

        // ---------------------------------------------------------------- common

        public static void Shutdown()
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening) nm.Shutdown();
        }

        private static async Task EnsureSignedInAsync()
        {
            _servicesInit ??= InitializeServicesAsync();
            try
            {
                await _servicesInit;
            }
            catch
            {
                _servicesInit = null; // 次回やり直せるようにする
                throw;
            }
        }

        private static async Task InitializeServicesAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
#if UNITY_EDITOR
                // エディタを複数起動（Multiplayer Play Mode 等）しても別プレイヤーになるようにする
                options.SetProfile("editor_" + System.Diagnostics.Process.GetCurrentProcess().Id);
#endif
                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        private static UnityTransport PrepareTransport()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) throw new InvalidOperationException("シーンに NetworkManager がありません");
            if (nm.IsListening) throw new InvalidOperationException("すでに接続中です");

            var transport = nm.GetComponent<UnityTransport>();
            if (transport == null) throw new InvalidOperationException("NetworkManager に UnityTransport がありません");
            nm.NetworkConfig.NetworkTransport = transport;
            transport.UseWebSockets = true;
            // 参加直後の価格履歴（数 KB）を 1 メッセージで送れるよう余裕を持たせる
            transport.MaxPayloadSize = Mathf.Max(transport.MaxPayloadSize, 16 * 1024);
            return transport;
        }

        private static void ConfigureApproval()
        {
            var nm = NetworkManager.Singleton;
            nm.NetworkConfig.ConnectionApproval = true;
            nm.ConnectionApprovalCallback = (request, response) =>
            {
                // 進行役（サーバー自身）は数えない
                int players = nm.ConnectedClientsIds.Count - (nm.IsHost ? 1 : 0);
                response.CreatePlayerObject = false;
                if (!GameVersion.IsCompatible(request.Payload))
                {
                    response.Approved = false;
                    response.Reason = GameVersion.MismatchReason;
                    Debug.LogWarning("[NetworkConnector] バージョンが違うクライアントの参加を断りました");
                    return;
                }
                response.Approved = players < MaxPlayers;
                if (!response.Approved) response.Reason = "満員です";
            };
        }
    }
}
