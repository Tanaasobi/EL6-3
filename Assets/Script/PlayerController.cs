using UnityEngine;

public class PlayerController : MonoBehaviour
{
    public PlayerParameter Parameter { get; private set; }

    public void Initialize(PlayerParameter parameter)
    {
        Parameter = parameter;
        gameObject.name = $"Player_{parameter.id}_{parameter.playerName}";

        if (TryGetComponent<Renderer>(out var r))
            r.material.color = parameter.color;
    }
}