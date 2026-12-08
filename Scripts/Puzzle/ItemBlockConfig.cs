using System;
using UnityEngine;

/// <summary>
/// Place 직후 아이템 블록이 발동하는 제거 효과 (특수 블록과 별개).
/// </summary>
public enum PlaceClearEffect
{
    None = 0,
    /// <summary>해당 블록이 Place된 세로줄 전부 제거</summary>
    Column = 1,
    /// <summary>해당 블록이 Place된 가로줄 전부 제거</summary>
    Row = 2,
    /// <summary>해당 블록이 Place된 가로+세로줄 전부 제거 (십자)</summary>
    RowAndColumn = 3,
    /// <summary>해당 블록 + 좌우대각선 인접 8칸 제거</summary>
    Adjacent8 = 4,
    /// <summary>AnyColor(와일드카드)</summary>
    AnyColor = 5,
    /// <summary>
    /// Place 시: 배치한 블럭 바로 위 칸의 "일반 색(0~3)"을 읽어서
    /// 보드에 존재하는 그 색 블록을 모두 제거. 위 칸이 빈칸/특수/아이템이면 아무 일도 하지 않음.
    /// </summary>
    ClearAllOfAboveColor = 6,
}

[Serializable]
public class ItemBlockEntry
{
    [Tooltip("아이템 블록 ID (보드 셀 값). 특수 블록(100+)과 별도로 사용 가능.")]
    public int blockId;

    [Tooltip("Place 시 발동할 제거 효과")]
    public PlaceClearEffect effect = PlaceClearEffect.None;
}

/// <summary>
/// 아이템 블록 ID → Place 제거 효과 매핑. 200=Column, 201=Row, 202=RowAndColumn, 203=AnyColor(와일드카드, Place효과 없음), 204=Adjacent8.
/// </summary>
[CreateAssetMenu(fileName = "ItemBlockConfig", menuName = "StackFour/Item Block Config", order = 2)]
public class ItemBlockConfig : ScriptableObject
{
    [SerializeField] private ItemBlockEntry[] entries = new ItemBlockEntry[0];

    /// <summary>블록 ID에 해당하는 Place 제거 효과. 203(AnyColor)은 AnyColor.</summary>
    public PlaceClearEffect GetEffect(int blockId)
    {
        // 203은 와일드카드 매칭 전용이 아니라, Place 시 전용 이펙트로 동작하도록 강제.
        if (blockId == Board.AnyColorItemBlockId)
            return PlaceClearEffect.ClearAllOfAboveColor;

        if (entries == null) return PlaceClearEffect.None;
        for (int i = 0; i < entries.Length; i++)
        {
            if (entries[i] != null && entries[i].blockId == blockId)
                return entries[i].effect;
        }
        return PlaceClearEffect.None;
    }

    /// <summary>해당 ID가 아이템 블록(Place 효과 있음 또는 AnyColor)인지 여부.</summary>
    public bool IsItemBlock(int blockId)
    {
        if (Board.IsItemBlockId(blockId))
            return true;
        return GetEffect(blockId) != PlaceClearEffect.None;
    }

    /// <summary>와일드카드(AnyColor) 여부. 특수 블록 쪽 Pick_Wildcard 대신 아이템 블록 203만 사용.</summary>
    public bool IsWildcard(int blockId)
    {
        return blockId == Board.AnyColorItemBlockId;
    }

    /// <summary>Config 없을 때 사용하는 기본 매핑.</summary>
    public static PlaceClearEffect GetEffectDefault(int blockId)
    {
        if (blockId == Board.ItemColumnBlockId) return PlaceClearEffect.Column;
        if (blockId == Board.ItemRowBlockId) return PlaceClearEffect.Row;
        if (blockId == Board.ItemRowAndColumnBlockId) return PlaceClearEffect.RowAndColumn;
        if (blockId == Board.AnyColorItemBlockId) return PlaceClearEffect.ClearAllOfAboveColor;
        if (blockId == Board.ItemAdjacent8BlockId) return PlaceClearEffect.Adjacent8;
        return PlaceClearEffect.None;
    }
}
