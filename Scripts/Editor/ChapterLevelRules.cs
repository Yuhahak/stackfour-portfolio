using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 챕터 JSON 메타·맵 후처리. 구간 설계는 <see cref="LevelProgressionDesign"/>.
/// </summary>
public static class ChapterLevelRules
{
    public const string SchemaSummary =
        "구간 설계:\n" +
        "· 1~100: 3색 | 1~10 전부제거 / 11~20 색 / 21~30 특수 / 31~100 클리어 랜덤\n" +
        "· 101~200: 4색, 클리어 랜덤, Lock 랜덤(10개 중 ~3스테이지, 최대 1개)\n" +
        "· 500+: 가로 7칸 (미만 6칸)\n" +
        "· 201~300: 5색, 클리어 랜덤, Lock 동일 (301+ 임시 동일)\n\n" +
        "LevelData: clearType, clearTarget*, moveLimit, rowRefillIntervalSec(5~8), initialGrid, bonusObjectives(선택)\n" +
        "· moveLimit: 전부제거=줄 수 기반 | 색 제거=target×2(+15스테이지 이하 +2) | 특수=target×3.5(21~30 +2)\n" +
        "· 줄 추가 타이머: 스테이지 JSON 고정(5~8초 정수, 스테이지 번호 기반)";

    public static string DescribeStageRules(int stageNumber) =>
        LevelProgressionDesign.Describe(stageNumber);

    static int BoardCols(LevelData stage, int stageNumber = 0)
    {
        int n = stageNumber > 0 ? stageNumber : (stage != null && stage.stage > 0 ? stage.stage : 1);
        return LevelProgressionDesign.GetBoardColumnCount(n);
    }

    /// <summary>500+ 스테이지 initialGrid를 7칸으로 맞추고 빈 칸 채움. <see cref="ChapterLevelInitialGrid.EnsureColumnWidth"/></summary>
    static void EnsureGridColumnCount(LevelData stage, int stageNumber) =>
        ChapterLevelInitialGrid.EnsureColumnWidth(stage, stageNumber);

    public static LevelData SanitizeAndApplyStageMeta(LevelData src, int arrayIndex)
    {
        LevelData stage = SanitizeStage(src, arrayIndex);
        int stageNum = stage.stage > 0 ? stage.stage : arrayIndex + 1;
        ApplyGridFeatures(stage, stageNum);
        ApplyStageMeta(stage, stageNum);
        return stage;
    }

    public static LevelData SanitizeStage(LevelData src, int arrayIndex)
    {
        if (src == null)
            return new LevelData { stage = arrayIndex + 1 };

        int clearType = NormalizeClearTypeRaw(src.clearType);
        int stageNum = src.stage > 0 ? src.stage : arrayIndex + 1;

        var dst = new LevelData
        {
            stage = stageNum,
            clearType = clearType,
            clearColorIndex = src.clearColorIndex,
            clearSpecialBlockId = src.clearSpecialBlockId >= Board.FirstSpecialBlockId && src.clearSpecialBlockId < Board.FirstItemBlockId
                ? src.clearSpecialBlockId
                : LevelProgressionDesign.HitBlockId,
            clearTargetCount = src.clearTargetCount,
            moveLimit = src.moveLimit > 0 ? src.moveLimit : 99,
            rowRefillIntervalSec = NormalizeRowRefillIntervalSec(src.rowRefillIntervalSec, stageNum),
            initialGrid = src.initialGrid
        };

        if (src.bonusObjectives != null && src.bonusObjectives.Length > 0)
        {
            var list = new List<BonusObjectiveData>();
            for (int i = 0; i < src.bonusObjectives.Length; i++)
            {
                var o = src.bonusObjectives[i];
                if (o == null || o.targetCount <= 0) continue;
                int maxColor = LevelProgressionDesign.GetPaletteColorCount(dst.stage);
                if (o.colorIndex < 0 || o.colorIndex >= maxColor) continue;
                list.Add(new BonusObjectiveData { colorIndex = o.colorIndex, targetCount = o.targetCount });
            }

            if (list.Count > 0)
                dst.bonusObjectives = list.ToArray();
        }

        return dst;
    }

    public static void ApplyStageMeta(LevelData stage, int stageNumber)
    {
        if (stage == null) return;

        int rows = stage.initialGrid != null ? stage.initialGrid.Length : 10;
        stage.rowRefillIntervalSec = LevelProgressionDesign.RollRowRefillIntervalSecForStage(stageNumber);

        CountBlocks(stage, stageNumber, out int[] colorCounts, out _, out int hitBlockCount);

        switch (LevelProgressionDesign.GetBand(stageNumber))
        {
            case LevelProgressionDesign.ProgressionBand.ClearAll:
                stage.clearType = (int)ClearConditionType.ClearAllBlocks;
                stage.bonusObjectives = null;
                break;
            case LevelProgressionDesign.ProgressionBand.ClearColor:
                stage.clearType = (int)ClearConditionType.ClearColorCount;
                stage.bonusObjectives = null;
                break;
            case LevelProgressionDesign.ProgressionBand.ClearSpecial:
                stage.clearType = (int)ClearConditionType.ClearSpecialBlockCount;
                stage.bonusObjectives = null;
                break;
            default:
                stage.clearType = (int)LevelProgressionDesign.GetRandomClearType(stageNumber);
                stage.bonusObjectives = null;
                break;
        }

        ApplyClearTargetsFromType(stage, stageNumber, colorCounts, hitBlockCount);
        stage.moveLimit = ComputeMoveLimit(stageNumber, rows, stage);
    }

    /// <summary>팔레트 클램프, Lock·HitBlock 배치.</summary>
    public static void ApplyGridFeatures(LevelData stage, int stageNumber)
    {
        if (stage?.initialGrid == null) return;

        EnsureGridColumnCount(stage, stageNumber);

        int palette = LevelProgressionDesign.GetPaletteColorCount(stageNumber);
        ClampGridPalette(stage, palette);

        int minHit = LevelProgressionDesign.GetMinHitBlocksForSpecialClearBand(stageNumber);
        if (minHit > 0)
            EnsureSpecialBlocks(stage, LevelProgressionDesign.HitBlockId, minHit, preferUpperRows: true, initialVisibleRowsOnly: true);

        if (stageNumber >= 101)
        {
            int lockCount = LevelProgressionDesign.GetLockBlockCount(stageNumber);
            EnsureSpecialBlocks(stage, LevelProgressionDesign.LockBlockId, lockCount, preferUpperRows: false);
        }

        if (LevelProgressionDesign.GetPaletteColorCount(stageNumber) >= 5)
            EnsurePaletteColorPresent(stage, 4, stageNumber);

        ChapterLevelInitialGrid.SoftenLevelGrid(stage, stageNumber);
    }

    /// <summary>201+ 맵에 5번째 색(인덱스4)이 최소 1칸 이상 있도록.</summary>
    static void EnsurePaletteColorPresent(LevelData stage, int colorIndex, int stageNumber)
    {
        if (stage?.initialGrid == null || colorIndex < 0) return;
        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage, stageNumber); c++)
            {
                if (row[c] == colorIndex) return;
            }
        }

        for (int r = stage.initialGrid.Length - 1; r >= 0; r--)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage, stageNumber); c++)
            {
                if (row[c] >= 0 && row[c] < LevelProgressionDesign.MaxPaletteColorCount)
                {
                    row[c] = colorIndex;
                    return;
                }
            }
        }
    }

    static int ComputeClearAllMoveLimit(int stageNumber, int rows)
    {
        int baseMove = stageNumber <= 30 ? 34 : stageNumber <= 100 ? 30 : 28;
        return Mathf.Max(baseMove, baseMove - 4 + rows);
    }

    /// <summary>
    /// 전부 제거=줄 수 기반. 색/특수 제거는 <see cref="LevelData.clearTargetCount"/> 비율(상한=전부제거 moves).
    /// </summary>
    static int ComputeMoveLimit(int stageNumber, int rows, LevelData stage)
    {
        int clearAllMove = ComputeClearAllMoveLimit(stageNumber, rows);
        if (stage == null)
            return clearAllMove;

        int target = Mathf.Max(0, stage.clearTargetCount);
        switch ((ClearConditionType)stage.clearType)
        {
            case ClearConditionType.ClearColorCount:
                if (target > 0)
                {
                    float ratio = stageNumber <= 100 ? 2f : 1.85f;
                    int buffer = stageNumber <= 15 ? 2 : 0;
                    int moves = Mathf.RoundToInt(target * ratio) + buffer;
                    return Mathf.Clamp(moves, 14, clearAllMove);
                }
                break;

            case ClearConditionType.ClearSpecialBlockCount:
                if (target > 0)
                {
                    float ratio = stageNumber <= 30 ? 3.5f : stageNumber <= 100 ? 3.25f : 3f;
                    int buffer = stageNumber <= 30 ? 2 : 0;
                    int moves = Mathf.RoundToInt(target * ratio) + buffer;
                    return Mathf.Clamp(moves, 12, clearAllMove);
                }
                break;
        }

        return clearAllMove;
    }

    static int NormalizeClearTypeRaw(int raw)
    {
        if (raw == 5) raw = (int)ClearConditionType.ClearAllBlocks;
        if (raw < 1 || raw > 3) raw = (int)ClearConditionType.ClearAllBlocks;
        return raw;
    }

    static void ApplyClearTargetsFromType(LevelData stage, int stageNumber, int[] colorCounts, int hitBlockCount)
    {
        var type = (ClearConditionType)stage.clearType;
        switch (type)
        {
            case ClearConditionType.ClearColorCount:
            {
                int color = DominantColorIndex(colorCounts, stageNumber);
                stage.clearColorIndex = color;
                float ratio = stageNumber <= 20 ? 0.38f : 0.42f;
                stage.clearTargetCount = Mathf.Clamp(Mathf.RoundToInt(colorCounts[color] * ratio), 10, 30);
                break;
            }
            case ClearConditionType.ClearSpecialBlockCount:
            {
                int blockId = LevelProgressionDesign.HitBlockId;
                stage.clearSpecialBlockId = blockId;
                int target = ComputeSpecialClearTargetCount(stageNumber);
                stage.clearTargetCount = target;
                EnsureSpecialBlocks(stage, blockId, target, preferUpperRows: true, initialVisibleRowsOnly: true);

                int hitAfter = CountSpecialBlocksInInitialVisibleRows(stage, blockId);
                if (hitAfter < target)
                    stage.clearTargetCount = hitAfter;
                if (stage.clearTargetCount < 1)
                {
                    stage.clearType = (int)ClearConditionType.ClearAllBlocks;
                    stage.clearTargetCount = 0;
                }
                break;
            }
            default:
                stage.clearColorIndex = 0;
                stage.clearTargetCount = 0;
                stage.clearSpecialBlockId = LevelProgressionDesign.HitBlockId;
                break;
        }
    }

    static void ClampGridPalette(LevelData stage, int palette)
    {
        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage); c++)
            {
                int v = row[c];
                if (v >= 0 && v >= palette)
                    row[c] = palette - 1;
            }
        }
    }

    static void EnsureSpecialBlocks(LevelData stage, int blockId, int targetCount, bool preferUpperRows, bool initialVisibleRowsOnly = false)
    {
        if (stage?.initialGrid == null) return;
        int stageNumber = stage.stage > 0 ? stage.stage : 1;

        if (initialVisibleRowsOnly)
            RelocateSpecialBlocksToInitialVisibleRows(stage, blockId, stageNumber);

        int visibleMaxRow = Board.InitialVisibleRows - 1;
        int existing = 0;
        var emptyCells = new List<Vector2Int>();

        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage, stageNumber); c++)
            {
                int v = row[c];
                if (v == blockId)
                {
                    if (!initialVisibleRowsOnly || r <= visibleMaxRow)
                        existing++;
                }
                else if (v >= 0 && v < LevelProgressionDesign.MaxPaletteColorCount)
                {
                    if (!initialVisibleRowsOnly || r <= visibleMaxRow)
                        emptyCells.Add(new Vector2Int(r, c));
                }
            }
        }

        int need = targetCount - existing;
        if (need < 0)
        {
            TrimSpecialBlocks(stage, blockId, -need, preferUpperRows, stageNumber, initialVisibleRowsOnly);
            return;
        }

        if (need == 0 || emptyCells.Count == 0) return;

        emptyCells.Sort((a, b) =>
        {
            int scoreA = preferUpperRows ? a.x : -a.x;
            int scoreB = preferUpperRows ? b.x : -b.x;
            return scoreB.CompareTo(scoreA);
        });

        int seed = stage.stage * 9176 + blockId;
        for (int i = 0; i < need && i < emptyCells.Count; i++)
        {
            int idx = (seed + i * 13) % emptyCells.Count;
            var cell = emptyCells[idx];
            emptyCells.RemoveAt(idx);
            var row = stage.initialGrid[cell.x].row;
            if (row != null && cell.y < row.Length)
                row[cell.y] = blockId;
        }
    }

    /// <summary>pending 줄(초기 4줄 밖)에 있는 특수 블록을 시작 보드 줄로 옮기거나 일반 색으로 치환.</summary>
    static void RelocateSpecialBlocksToInitialVisibleRows(LevelData stage, int blockId, int stageNumber)
    {
        if (stage?.initialGrid == null) return;

        int visibleMaxRow = Board.InitialVisibleRows - 1;
        var outside = new List<Vector2Int>();
        var emptyVisible = new List<Vector2Int>();

        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage, stageNumber); c++)
            {
                int v = row[c];
                if (v == blockId && r > visibleMaxRow)
                    outside.Add(new Vector2Int(r, c));
                else if (r <= visibleMaxRow && v >= 0 && v < LevelProgressionDesign.MaxPaletteColorCount)
                    emptyVisible.Add(new Vector2Int(r, c));
            }
        }

        if (outside.Count == 0) return;

        int palette = LevelProgressionDesign.GetPaletteColorCount(stageNumber);
        int seed = stageNumber * 7919 + blockId;
        for (int i = 0; i < outside.Count; i++)
        {
            var from = outside[i];
            var fromRow = stage.initialGrid[from.x].row;
            if (fromRow == null || from.y >= fromRow.Length) continue;

            if (emptyVisible.Count > 0)
            {
                int idx = (seed + i * 11) % emptyVisible.Count;
                var to = emptyVisible[idx];
                emptyVisible.RemoveAt(idx);
                var toRow = stage.initialGrid[to.x].row;
                if (toRow != null && to.y < toRow.Length)
                    toRow[to.y] = blockId;
                fromRow[from.y] = (seed + i) % palette;
            }
            else
                fromRow[from.y] = (seed + i) % palette;
        }
    }

    static int CountSpecialBlocksInInitialVisibleRows(LevelData stage, int blockId)
    {
        if (stage?.initialGrid == null) return 0;
        int visibleMaxRow = Board.InitialVisibleRows - 1;
        int n = 0;
        for (int r = 0; r <= visibleMaxRow && r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage); c++)
            {
                if (row[c] == blockId) n++;
            }
        }
        return n;
    }

    static void TrimSpecialBlocks(LevelData stage, int blockId, int removeCount, bool preferUpperRows, int stageNumber, bool initialVisibleRowsOnly = false)
    {
        var cells = new List<Vector2Int>();
        int visibleMaxRow = Board.InitialVisibleRows - 1;
        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage, stageNumber); c++)
            {
                if (row[c] == blockId)
                    cells.Add(new Vector2Int(r, c));
            }
        }

        if (cells.Count == 0) return;

        cells.Sort((a, b) =>
        {
            if (initialVisibleRowsOnly)
            {
                bool aPending = a.x > visibleMaxRow;
                bool bPending = b.x > visibleMaxRow;
                if (aPending != bPending) return bPending.CompareTo(aPending);
            }
            int scoreA = preferUpperRows ? -a.x : a.x;
            int scoreB = preferUpperRows ? -b.x : b.x;
            return scoreB.CompareTo(scoreA);
        });

        int palette = LevelProgressionDesign.GetPaletteColorCount(stageNumber > 0 ? stageNumber : 1);
        int seed = stageNumber * 4373 + blockId;
        for (int i = 0; i < removeCount && i < cells.Count; i++)
        {
            var cell = cells[i];
            var row = stage.initialGrid[cell.x].row;
            if (row == null || cell.y >= row.Length) continue;
            row[cell.y] = (seed + i) % palette;
        }
    }

    static void CountBlocks(LevelData stage, int stageNumber, out int[] colorCounts, out int lockCount, out int hitBlockCount)
    {
        int palette = LevelProgressionDesign.GetPaletteColorCount(stageNumber);
        colorCounts = new int[palette];
        lockCount = 0;
        hitBlockCount = 0;
        if (stage.initialGrid == null) return;

        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var row = stage.initialGrid[r]?.row;
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < BoardCols(stage, stageNumber); c++)
            {
                int v = row[c];
                if (v >= 0 && v < palette) colorCounts[v]++;
                else if (v == LevelProgressionDesign.LockBlockId) lockCount++;
                else if (v == LevelProgressionDesign.HitBlockId) hitBlockCount++;
            }
        }
    }

    /// <summary>특수 블록 파괴 클리어 목표 개수(스테이지별 결정적).</summary>
    static int ComputeSpecialClearTargetCount(int stageNumber)
    {
        if (stageNumber >= 21 && stageNumber <= 30)
            return 3 + ((stageNumber - 21) % 4);

        int h = (stageNumber * 1103515245 + 67890) & 0x7fffffff;
        return Mathf.Clamp(3 + (h % 6), 3, 8);
    }

    static int DominantColorIndex(int[] colorCounts, int stageNumber)
    {
        int best = 0;
        for (int i = 1; i < colorCounts.Length; i++)
        {
            if (colorCounts[i] > colorCounts[best]) best = i;
        }
        return best;
    }

    static int NormalizeRowRefillIntervalSec(int seconds, int stageNumber)
    {
        if (seconds >= LevelProgressionDesign.MinRowRefillIntervalSec &&
            seconds <= LevelProgressionDesign.MaxRowRefillIntervalSec)
            return seconds;
        return LevelProgressionDesign.RollRowRefillIntervalSecForStage(stageNumber);
    }
}
