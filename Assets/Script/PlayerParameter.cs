using System;
using UnityEngine;

[Serializable]
public class PlayerParameter
{
    public int id;
    public string playerName;
    public Color color = Color.white;
    public float moveSpeed = 5f;
    public int maxHp = 100;
}