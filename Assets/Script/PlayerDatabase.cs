using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "PlayerDatabase", menuName = "Game/Player Database")]
public class PlayerDatabase : ScriptableObject
{
    [SerializeField] private List<PlayerParameter> parameters = new();

    private Dictionary<int, PlayerParameter> byId;
    private Dictionary<string, PlayerParameter> byName;

    private void BuildCache()
    {
        byId = new Dictionary<int, PlayerParameter>();
        byName = new Dictionary<string, PlayerParameter>();
        foreach (var p in parameters)
        {
            if (!byId.TryAdd(p.id, p))
                Debug.LogWarning($"識別番号が重複しています: {p.id}");
            if (!string.IsNullOrEmpty(p.playerName) && !byName.TryAdd(p.playerName, p))
                Debug.LogWarning($"名前が重複しています: {p.playerName}");
        }
    }

    public bool TryGetById(int id, out PlayerParameter result)
    {
        if (byId == null) BuildCache();
        return byId.TryGetValue(id, out result);
    }

    public bool TryGetByName(string name, out PlayerParameter result)
    {
        if (byName == null) BuildCache();
        return byName.TryGetValue(name, out result);
    }

    private void OnValidate()
    {
        byId = null;
        byName = null;
    }
}