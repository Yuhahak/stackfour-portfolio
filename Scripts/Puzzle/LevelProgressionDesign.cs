using UnityEngine;

/// <summary>
/// 챕터 스테이지 구간 설계 (클리어 타입·팔레트·맵 장애물). 에디터 <see cref="ChapterLevelRules"/>와 동일.
/// </summary>
public static class LevelProgressionDesign
{
    public const int MaxPaletteColorCount = 5;
    public const int LockBlockId = Board.FirstSpecialBlockId;
    public const int HitBlockId = Board.FirstSpecialBlockId + 1;

    /// <summary>스테이지별 사용 색 개수. 1~100=3, 101~200=4, 201+=5 (301+ 임시 동일).</summary>
    public static int GetPaletteColorCount(int stageNumber)
    {
        if (stageNumber >= 201) return 5;
        if (stageNumber >= 101) return 4;
        if (stageNumber >= 1) return 3;
        return 3;
    }

    public const int WideBoardFromStage = 500;
    public const int NarrowBoardCols = 6;
    public const int WideBoardCols = 7;

    /// <summary>스테이지별 가로 칸 수. 500 미만 6칸, 500+ 7칸.</summary>
    public static int GetBoardColumnCount(int stageNumber) =>
        stageNumber >= WideBoardFromStage ? WideBoardCols : NarrowBoardCols;

    public const int MinRowRefillIntervalSec = 5;
    public const int MaxRowRefillIntervalSec = 8;
    public const int DefaultRowRefillIntervalSec = 6;

    /// <summary>스테이지별 고정 줄 추가 타이머(초). 5~8 정수, 스테이지 번호로 결정.</summary>
    public static int RollRowRefillIntervalSecForStage(int stageNumber)
    {
        int h = (Mathf.Max(1, stageNumber) * 1103515245 + 54321) & 0x7fffffff;
        int span = MaxRowRefillIntervalSec - MinRowRefillIntervalSec + 1;
        return MinRowRefillIntervalSec + (h % span);
    }

    static bool IsValidRowRefillIntervalSec(int seconds) =>
        seconds >= MinRowRefillIntervalSec && seconds <= MaxRowRefillIntervalSec;

    /// <summary>JSON <see cref="LevelData.rowRefillIntervalSec"/> 우선, 없거나 범위 밖이면 스테이지 번호 기반 값.</summary>
    public static float ResolveRowRefillIntervalSec(LevelData data)
    {
        int stage = data != null && data.stage > 0 ? data.stage : 1;
        if (data != null && IsValidRowRefillIntervalSec(data.rowRefillIntervalSec))
            return data.rowRefillIntervalSec;
        return RollRowRefillIntervalSecForStage(stage);
    }

    public const int MaxLockBlockCount = 1;

    /// <summary>101+ Lock(100). 스테이지 시드 랜덤. 약 10스테이지 중 ~3개만 Lock 1개, 나머지 0 (제거 불가·열 픽 막힘 방지).</summary>
    public static int GetLockBlockCount(int stageNumber)
    {
        if (stageNumber < 101) return 0;

        int h = (stageNumber * 1103515245 + 12345) & 0x7fffffff;
        // 30% 확률로 Lock 스테이지 (10개 중 ~3개)
        if ((h % 10) >= 3) return 0;

        return MaxLockBlockCount;
    }

    /// <summary>21~30 특수 클리어용 HitBlock 최소 배치 수.</summary>
    public static int GetMinHitBlocksForSpecialClearBand(int stageNumber)
    {
        if (stageNumber < 21 || stageNumber > 30) return 0;
        return 3;
    }

    public enum ProgressionBand
    {
        ClearAll = 0,
        ClearColor = 1,
        ClearSpecial = 2,
        RandomClear = 3,
    }

    public static ProgressionBand GetBand(int stageNumber)
    {
        if (stageNumber <= 10) return ProgressionBand.ClearAll;
        if (stageNumber <= 20) return ProgressionBand.ClearColor;
        if (stageNumber <= 30) return ProgressionBand.ClearSpecial;
        return ProgressionBand.RandomClear;
    }

    /// <summary>31+ 스테이지 번호 기반 결정적 랜덤 클리어 타입.</summary>
    public static ClearConditionType GetRandomClearType(int stageNumber)
    {
        int h = (stageNumber * 1103515245 + 12345) & 0x7fffffff;
        int pick = h % 3;
        return pick switch
        {
            0 => ClearConditionType.ClearColorCount,
            1 => ClearConditionType.ClearSpecialBlockCount,
            _ => ClearConditionType.ClearAllBlocks,
        };
    }

    public static string Describe(int stageNumber)
    {
        var band = GetBand(stageNumber);
        int colors = GetPaletteColorCount(stageNumber);
        string bandText = band switch
        {
            ProgressionBand.ClearAll => "전부 제거",
            ProgressionBand.ClearColor => "색 N개 제거",
            ProgressionBand.ClearSpecial => "특수 N개 파괴",
            _ => $"랜덤({GetRandomClearType(stageNumber)})",
        };
        string extra = "";
        if (stageNumber >= 101)
            extra = $", Lock {GetLockBlockCount(stageNumber)}개";
        int cols = GetBoardColumnCount(stageNumber);
        return $"S{stageNumber}: {bandText}, {colors}색, {cols}칸, 줄+{RollRowRefillIntervalSecForStage(stageNumber)}초{extra}";
    }
}
