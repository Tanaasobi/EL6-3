using System.Threading;
using UnityEngine;

public class DummyPlayerParameterProvider : IPlayerParameterProvider
{
    public async Awaitable<PlayerParameter> GetParameterAsync(int id, CancellationToken token)
    {
        await Awaitable.WaitForSecondsAsync(0.5f, token); // 通信待ちの疑似再現

        return new PlayerParameter
        {
            id = id,
            playerName = $"Player{id}",
            color = Color.HSVToRGB((id * 0.17f) % 1f, 0.7f, 1f)
        };
    }
}