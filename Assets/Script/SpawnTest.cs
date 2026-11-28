using UnityEngine;

public class SpawnTest : MonoBehaviour
{
    [SerializeField] private PlayerSpawner spawner;
    [SerializeField] private int startCount = 3;

    private int nextId = 1;

    private async void Start()
    {
        spawner.SetProvider(new DummyPlayerParameterProvider());

        for (int i = 0; i < startCount; i++)
            await SpawnNext();
    }

    // Inspectorのこのコンポーネント右上「︙」→ Spawn One から、再生中に追加できる
    [ContextMenu("Spawn One")]
    private async void SpawnOne() => await SpawnNext();

    private async Awaitable SpawnNext()
    {
        int id = nextId++;
        var player = await spawner.SpawnByIdAsync(id);
        if (player != null)
            Debug.Log($"生成成功: {player.name} / 位置 {player.transform.position}");
    }
}