using System;
using UnityEngine;

/// <summary>
/// JSON에서 2D 그리드 한 행을 표현. "initialGrid": [{"row":[0,0,1,1,2,2]}, ...]
/// </summary>
[Serializable]
public class LevelGridRow
{
    public int[] row;
}

/// <summary>
/// 스테이지 1개. 챕터 JSON <see cref="ChapterData.stages"/> 요소와 1:1.
/// 클리어: <see cref="clearType"/>. 보너스는 <see cref="bonusObjectives"/> (선택).
/// 일괄 규칙·정리: 에디터 메뉴 Tools/StackFour/Chapter Level Pipeline (<see cref="ChapterLevelRules"/>).
/// 손편집: Tools/StackFour/Level Editor.
/// </summary>
[Serializable]
public class LevelData
{
    [Tooltip("스테이지 번호 (표시·에디터 구분용)")]
    public int stage = 1;

    [Header("Clear Condition (required)")]
    [Tooltip("1=전부 제거, 2=특정 색 N개 제거, 3=특정 특수블록 N개 파괴. 0/미지정=1")]
    public int clearType = (int)ClearConditionType.ClearAllBlocks;

    [Tooltip("clearType 2일 때 목표 색 (0~3, 201+ 스테이지는 0~4)")]
    public int clearColorIndex;

    [Tooltip("clearType 3일 때 목표 특수 블록 ID (100=Lock, 101=HitBlock 등)")]
    public int clearSpecialBlockId = 101;

    [Tooltip("clearType 2·3일 때 제거 목표 개수(매칭으로 파괴한 누적)")]
    public int clearTargetCount;

    [Tooltip("Place 가능 횟수(남은 무브로 표시)")]
    public int moveLimit = 99;

    [Tooltip("막힘 시 줄 추가 타이머(초). 5~8 정수. 0이면 스테이지 번호 기반 기본값")]
    public int rowRefillIntervalSec;

    [Header("Bonus Objectives (optional)")]
    [Tooltip("비우거나 생략 가능. 클리어와 무관(레거시). 보석은 누적 클리어 마일스톤 — VillageStageFarmRewards")]
    public BonusObjectiveData[] bonusObjectives;

    [Header("Board")]
    [Tooltip("초기 배치·예정 줄. 상위 4줄=보드 시작, 이후=pending. 화면 보드 최대 7줄. -1=빈칸, 0~3=색, 100+=특수, 200+=아이템")]
    public LevelGridRow[] initialGrid;
}

/// <summary>
/// 챕터 1개 = stages 배열. 파일 예: StreamingAssets/Levels/chapter1.json
/// </summary>
[Serializable]
public class ChapterData
{
    public LevelData[] stages;
}

/// <summary>분할 챕터 인덱스. StreamingAssets/Levels/chapter1/index.json</summary>
[Serializable]
public class ChapterIndexData
{
    public int stageCount;
}

/// <summary>
/// 보너스 목표 1개 (여러 개 동시 가능).
/// </summary>
[Serializable]
public class BonusObjectiveData
{
    [Tooltip("목표 일반 색 (0~3, 201+는 0~4)")]
    public int colorIndex;

    [Tooltip("해당 색 누적 제거 개수")]
    public int targetCount;
}
