using System;
using UnityEngine;

/// <summary>
/// 특수 블록 파괴 조건. (내부용, 템플릿에서 매핑됨)
/// </summary>
public enum SpecialDestroyCondition
{
    SameIdMatch = 0,
    AdjacentToMatch = 1,
    Never = 2,
}

/// <summary>
/// 특수 블록 2종 템플릿. AnyColor(와일드카드)는 ItemBlockConfig 쪽 아이템 블록 203으로만 사용.
/// </summary>
public enum SpecialBlockTemplate
{
    [Tooltip("1. 옮길 수 없고 부서지지 않음")]
    DontPick_DontDestroyBlock = 0,

    [Tooltip("2. 옮길 수 없고, 주변 블록이 부서질 때 1히트·2히트 시 제거")]
    DontPick_AdjacentTwoHit = 1,
}

/// <summary>
/// 특수 블록 타입 하나의 설정. ID 100 = index 0, 101 = 1. 와일드카드는 ItemBlockConfig 203.
/// </summary>
[Serializable]
public class SpecialBlockTypeData
{
    [Tooltip("이 타입에 적용할 템플릿 (1~2번 중 선택)")]
    public SpecialBlockTemplate template = SpecialBlockTemplate.DontPick_DontDestroyBlock;

    public bool canHold => false;
    public bool canBeDestroyed => template != SpecialBlockTemplate.DontPick_DontDestroyBlock;
    public SpecialDestroyCondition destroyCondition =>
        template == SpecialBlockTemplate.DontPick_AdjacentTwoHit ? SpecialDestroyCondition.AdjacentToMatch :
        SpecialDestroyCondition.Never;
    public int hitsToDestroy => template == SpecialBlockTemplate.DontPick_AdjacentTwoHit ? 2 : 1;
    public bool matchesAnyColor => false;
}

/// <summary>
/// 특수 블록 타입별 설정. 인덱스 0 = ID 100(Lock), 1 = 101(HitBlock).
/// </summary>
[CreateAssetMenu(fileName = "SpecialBlockConfig", menuName = "StackFour/Special Block Config", order = 1)]
public class SpecialBlockConfig : ScriptableObject
{
    [SerializeField] private SpecialBlockTypeData[] typeData = new SpecialBlockTypeData[0];

    /// <summary>특수 블록 ID(100+)에 해당하는 타입 데이터. 인덱스 0=100, 1=101.</summary>
    public SpecialBlockTypeData GetTypeData(int blockId)
    {
        if (blockId < Board.FirstSpecialBlockId) return null;
        int idx = blockId - Board.FirstSpecialBlockId;
        if (typeData == null || idx < 0 || idx >= typeData.Length) return DefaultData();
        var d = typeData[idx];
        return d != null ? d : DefaultData();
    }

    /// <summary>와일드카드 여부. AnyColor는 ItemBlockConfig 쪽 아이템 블록 203에서만 true.</summary>
    public bool IsWildcard(int blockId)
    {
        return blockId == Board.AnyColorItemBlockId;
    }

    private static SpecialBlockTypeData _default;
    private static SpecialBlockTypeData DefaultData()
    {
        if (_default == null)
            _default = new SpecialBlockTypeData { template = SpecialBlockTemplate.DontPick_DontDestroyBlock };
        return _default;
    }
}
