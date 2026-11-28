using System.Threading;
using UnityEngine;

public interface IPlayerParameterProvider
{
    /// <summary>識別番号に設定されているパラメータを取得する。失敗時は null を返す</summary>
    Awaitable<PlayerParameter> GetParameterAsync(int id, CancellationToken token);
}