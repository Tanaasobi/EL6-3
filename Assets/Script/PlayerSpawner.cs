using System.Collections.Generic;
using UnityEngine;

public class PlayerSpawner : MonoBehaviour
{
    [SerializeField] private PlayerController playerPrefab;

    [Header("スポーン範囲(このオブジェクトを中心とした円)")]
    [SerializeField] private float spawnRadius = 5f;
    [SerializeField] private float playerRadius = 0.5f;   // 重なり判定用
    [SerializeField] private LayerMask playerLayer;       // プレイヤーのレイヤー
    [SerializeField] private int maxTries = 10;

    private IPlayerParameterProvider provider;
    private readonly Dictionary<int, PlayerController> players = new();
    private readonly HashSet<int> spawning = new();

    public void SetProvider(IPlayerParameterProvider provider)
    {
        this.provider = provider;
    }

    /// <summary>識別番号からプレイヤーを生成。position を省略すると範囲内ランダム</summary>
    public async Awaitable<PlayerController> SpawnByIdAsync(int id, Vector3? position = null)
    {
        if (provider == null)
        {
            Debug.LogError("IPlayerParameterProvider が設定されていません");
            return null;
        }
        if (players.TryGetValue(id, out var existing)) return existing;
        if (!spawning.Add(id)) return null; // 取得中の二重呼び出しを防ぐ

        try
        {
            var param = await provider.GetParameterAsync(id, destroyCancellationToken);
            if (param == null)
            {
                Debug.LogError($"識別番号 {id} のパラメータを取得できませんでした");
                return null;
            }

            var pos = position ?? GetRandomPosition();
            var player = Instantiate(playerPrefab, pos, Quaternion.identity);
            player.Initialize(param);
            players.Add(id, player);
            return player;
        }
        finally
        {
            spawning.Remove(id);
        }
    }

    public bool TryGetPlayer(int id, out PlayerController player)
        => players.TryGetValue(id, out player);

    public void Despawn(int id)
    {
        if (players.Remove(id, out var player) && player != null)
            Destroy(player.gameObject);
    }

    private Vector3 GetRandomPosition()
    {
        Vector3 pos = transform.position;
        for (int i = 0; i < maxTries; i++)
        {
            Vector2 offset = Random.insideUnitCircle * spawnRadius;
            pos = transform.position + new Vector3(offset.x, 0f, offset.y);
            if (!Physics.CheckSphere(pos, playerRadius, playerLayer))
                return pos; // 他プレイヤーと重ならない位置
        }
        return pos; // 空きが見つからなければ最後の候補を使う
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, spawnRadius);
    }
}