using System.Collections.Generic;
using UnityEngine;

public class Board : MonoBehaviour
{
    public const int Rows = 7;
    /// <summary>UI 레이아웃 기준 행 수. 실제 보드 행(<see cref="Rows"/>)보다 크게 잡아 화면 배치 여유를 둔다.</summary>
    public const int UiLayoutRows = 10;
    public const int MaxCols = 7;
    public const int Cols = 6;
    public const int InitialVisibleRows = 4;
    public static int ActiveCols { get; private set; } = Cols;

    public static void SetActiveColumnCount(int count)
    {
        ActiveCols = Mathf.Clamp(count, 1, MaxCols);
    }
    /// <summary>지원하는 최대 색 수(배열·UI 크기 기준). 스테이지에서 실제로 쓰는 색 수는 <see cref="ActiveColorCount"/>.</summary>
    public const int ColorCount = 5;
    public static int ActiveColorCount { get; private set; } = 4;

    public static void SetActiveColorCount(int count)
    {
        ActiveColorCount = Mathf.Clamp(count, 1, ColorCount);
    }
    /// <summary>특수 블록 ID 시작값. 0~9=일반 색, 100~199=특수 블록(같은 ID끼리 매칭).</summary>
    public const int FirstSpecialBlockId = 100;
    /// <summary>아이템 블록 ID 시작값. 200=Column, 201=Row, 202=RowAndColumn, 203=AnyColor(와일드카드), 204=Adjacent8.</summary>
    public const int FirstItemBlockId = 200;
    public const int ItemColumnBlockId = 200;
    public const int ItemRowBlockId = 201;
    public const int ItemRowAndColumnBlockId = 202;
    /// <summary>아이템 블록 AnyColor. 놓으면 바로 위 블록과 같은 색을 보드에서 모두 제거한다.</summary>
    public const int AnyColorItemBlockId = 203;
    public const int ItemAdjacent8BlockId = 204;
    public const int LastItemBlockId = 204;

    // grid[row][col] = 0~9(color), 100+(special), 200+(item), -1(empty)
    private int[][] grid;
    // true면 스테이지 초기 배치에서 온 블록 (클리어 조건 집계용, 나중에 추가된 랜덤 줄과 구분)
    private bool[][] initialOrigin;

    /// <summary>여러 번 맞아야 깨지는 특수 블록(hitsToDestroy>1)의 남은 타격 수. 0=미사용. 블록과 함께 이동한다.</summary>
    private int[][] specialHitRemaining;

    // Picked stack (top -> down order). Empty means Idle.
    private readonly List<int> heldStack = new List<int>();
    private readonly List<bool> heldInitialOrigin = new List<bool>();
    public bool IsHolding => heldStack.Count > 0;

    /// <summary>
    /// 아이템 버튼으로 아이템 블록 1개를 들었을 때 true.
    /// 보드 열에서 집은 경우는 false (아이템을 들고 있어도 취소·인벤 복구 대상이 아님).
    /// </summary>
    private bool _heldFromItemButton;
    public bool HeldFromItemButton => _heldFromItemButton;

    /// <summary>아이템 버튼 픽 후 취소(인벤 복구) 가능 여부. 전면광고 즉시 픽 시 false.</summary>
    private bool _heldItemCancelAllowed = true;
    public bool HeldItemCancelAllowed => _heldItemCancelAllowed;

    // Cells that were just filled by the last Place (for "only clear matches involving placed blocks").
    private readonly List<(int row, int col)> lastPlacedCells = new List<(int row, int col)>();
    // JSON 초기 배치 중 화면에 아직 안 나온 줄(처음 4줄 이후). 줄 추가 타이머마다 위에서 하나씩 밀려 들어온다.
    private readonly Queue<int[]> pendingStageRows = new Queue<int[]>();
    // 대기 줄에 남은 블록 수. 클리어 조건의 "초기 블록" 집계에 포함한다.
    private int pendingStageInitialBlockCount;
    public int PendingStageRowsCount => pendingStageRows.Count;

    // 14 rows: top 6 rows have blocks, bottom 8 rows empty (Place area)
    private static readonly int[][] Level1 = new int[][]
    {
        new int[] { 100, 100,  1,  1,  2,  2 },
        new int[] { 100, 100,  2,  2,  3,  3 },
        new int[] {  2,  0,  0,  3,  2,  1 },
        new int[] {  3,  1,  1,  0,  2,  2 },
        new int[] {  0,  2,  3,  3,  1,  0 },
        new int[] {  1,  2,  0,  1,  2,  3 },
        new int[] { -1, -1, -1, -1, -1, -1 },
    };

    private void Awake()
    {
        InitBoard();
    }

    public void InitBoard()
    {
        InitFromStageRows(Level1);
    }

    /// <summary>
    /// JSON 레벨의 initialGrid로 보드를 초기화한다. 없으면 기본 배치(Level1)를 쓴다.
    /// </summary>
    public void InitFromLevel(LevelData level)
    {
        if (level?.initialGrid != null && level.initialGrid.Length > 0)
        {
            var rows = new List<int[]>(level.initialGrid.Length);
            for (int r = 0; r < level.initialGrid.Length; r++)
            {
                var src = level.initialGrid[r]?.row;
                var row = new int[ActiveCols];
                for (int c = 0; c < ActiveCols; c++)
                    row[c] = (src != null && c < src.Length) ? src[c] : -1;
                rows.Add(row);
            }
            InitFromStageRows(rows);
            return;
        }

        InitFromStageRows(Level1);
    }

    private void InitFromStageRows(IList<int[]> stageRows)
    {
        grid = new int[Rows][];
        initialOrigin = new bool[Rows][];
        specialHitRemaining = new int[Rows][];

        for (int r = 0; r < Rows; r++)
        {
            grid[r] = new int[ActiveCols];
            initialOrigin[r] = new bool[ActiveCols];
            specialHitRemaining[r] = new int[ActiveCols];
            for (int c = 0; c < ActiveCols; c++)
            {
                grid[r][c] = -1;
                initialOrigin[r][c] = false;
                specialHitRemaining[r][c] = 0;
            }
        }

        pendingStageRows.Clear();
        pendingStageInitialBlockCount = 0;

        int totalRows = stageRows != null ? stageRows.Count : 0;
        int visibleRows = Mathf.Min(InitialVisibleRows, Mathf.Min(Rows, totalRows));
        for (int r = 0; r < visibleRows; r++)
        {
            var src = stageRows[r];
            for (int c = 0; c < ActiveCols; c++)
            {
                int v = (src != null && c < src.Length) ? src[c] : -1;
                grid[r][c] = v;
                initialOrigin[r][c] = v >= 0;
            }
        }

        for (int r = visibleRows; r < totalRows; r++)
        {
            var src = stageRows[r];
            var row = new int[ActiveCols];
            int count = 0;
            for (int c = 0; c < ActiveCols; c++)
            {
                int v = (src != null && c < src.Length) ? src[c] : -1;
                row[c] = v;
                if (v >= 0) count++;
            }
            pendingStageRows.Enqueue(row);
            pendingStageInitialBlockCount += count;
        }

        heldStack.Clear();
        heldInitialOrigin.Clear();
        _heldFromItemButton = false;
        _heldItemCancelAllowed = true;
    }

    /// <summary>보드의 다타격 특수 블록(hitsToDestroy>1)에 남은 타격 수를 채운다. 보드 생성 직후 호출.</summary>
    public void InitSpecialHitRemaining(SpecialBlockConfig config)
    {
        if (config == null || specialHitRemaining == null) return;
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                int id = GetCell(r, c);
                if (id < FirstSpecialBlockId) continue;
                var data = config.GetTypeData(id);
                if (data != null && data.hitsToDestroy > 1)
                    specialHitRemaining[r][c] = data.hitsToDestroy;
                else
                    specialHitRemaining[r][c] = 0;
            }
        }
    }

    public void ResetBoard()
    {
        InitBoard();
    }

    public int GetCell(int row, int col)
    {
        if (row < 0 || row >= Rows || col < 0 || col >= ActiveCols) return -1;
        return grid[row][col];
    }

    /// <summary>보드 위 블록 수(빈 칸 -1 제외).</summary>
    public int CountBlocksOnGrid()
    {
        if (grid == null) return 0;
        int n = 0;
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                if (grid[r][c] >= 0) n++;
            }
        }
        return n;
    }

    /// <summary>보드 + 손에 든 블록 수. 집는 중에도 남은 블록 수가 줄어든 것처럼 보이지 않게 한다.</summary>
    public int CountBlocksIncludingHeld()
    {
        return CountBlocksOnGrid() + heldStack.Count;
    }

    /// <summary>
    /// 남은 초기 배치 블록 수(보드 + 손 + 대기 줄).
    /// 나중에 추가된 랜덤 줄 블록은 세지 않는다.
    /// </summary>
    public int CountInitialBlocksRemainingIncludingHeld()
    {
        int n = pendingStageInitialBlockCount;
        if (grid != null && initialOrigin != null)
        {
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < ActiveCols; c++)
                {
                    if (grid[r][c] >= 0 && initialOrigin[r][c]) n++;
                }
            }
        }

        for (int i = 0; i < heldInitialOrigin.Count; i++)
        {
            if (heldInitialOrigin[i]) n++;
        }

        return n;
    }

    /// <summary>
    /// 특정 색(0~ColorCount-1)의 남은 초기 배치 블록 수(보드 + 손 + 대기 줄).
    /// </summary>
    public int CountInitialBlocksOfColorRemainingIncludingHeld(int colorIndex)
    {
        if (colorIndex < 0 || colorIndex >= ActiveColorCount) return 0;
        int n = 0;
        if (grid != null && initialOrigin != null)
        {
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < ActiveCols; c++)
                {
                    if (initialOrigin[r][c] && grid[r][c] == colorIndex)
                        n++;
                }
            }
        }
        for (int i = 0; i < heldInitialOrigin.Count; i++)
        {
            if (heldInitialOrigin[i] && i < heldStack.Count && heldStack[i] == colorIndex)
                n++;
        }
        n += CountPendingStageInitialBlocksOfColor(colorIndex);
        return n;
    }

    public static bool IsSpecialBlockId(int blockId) =>
        blockId >= FirstSpecialBlockId && blockId < FirstItemBlockId;

    public static bool IsItemBlockId(int blockId) =>
        blockId >= FirstItemBlockId && blockId <= LastItemBlockId;

    /// <summary>
    /// 남은 초기 배치 특수 블록(100~199) 수(보드 + 손 + 대기 줄).
    /// </summary>
    public int CountInitialSpecialBlocksRemainingIncludingHeld()
    {
        int n = 0;
        if (grid != null && initialOrigin != null)
        {
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < ActiveCols; c++)
                {
                    if (initialOrigin[r][c] && IsSpecialBlockId(grid[r][c]))
                        n++;
                }
            }
        }

        for (int i = 0; i < heldInitialOrigin.Count; i++)
        {
            if (!heldInitialOrigin[i] || i >= heldStack.Count) continue;
            if (IsSpecialBlockId(heldStack[i]))
                n++;
        }

        n += CountPendingStageInitialSpecialBlocks();
        return n;
    }

    int CountPendingStageInitialSpecialBlocks()
    {
        if (pendingStageRows == null || pendingStageRows.Count == 0) return 0;
        int n = 0;
        foreach (var row in pendingStageRows)
        {
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < ActiveCols; c++)
            {
                if (IsSpecialBlockId(row[c]))
                    n++;
            }
        }
        return n;
    }

    /// <summary>아직 보드에 올라오지 않은 대기 줄에서 특정 색 블록 수.</summary>
    int CountPendingStageInitialBlocksOfColor(int colorIndex)
    {
        if (pendingStageRows == null || pendingStageRows.Count == 0) return 0;
        int n = 0;
        foreach (var row in pendingStageRows)
        {
            if (row == null) continue;
            for (int c = 0; c < row.Length && c < ActiveCols; c++)
            {
                if (row[c] == colorIndex)
                    n++;
            }
        }
        return n;
    }

    /// <summary>위에서부터 블록이 있는 가장 아래 행까지의 줄 수. 보드가 비어 있으면 0.</summary>
    public int GetFilledRowCount()
    {
        int maxRow = -1;
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                if (grid[r][c] >= 0)
                {
                    if (r > maxRow) maxRow = r;
                }
            }
        }

        return maxRow + 1;
    }

    /// <summary>다타격 특수 블록의 남은 타격 수. 해당 없으면 0.</summary>
    public int GetSpecialHitRemaining(int row, int col)
    {
        if (specialHitRemaining == null || row < 0 || row >= Rows || col < 0 || col >= ActiveCols) return 0;
        if (row >= specialHitRemaining.Length || col >= specialHitRemaining[row].Length) return 0;
        return specialHitRemaining[row][col];
    }

    /// <summary>다타격 특수 블록에 1타를 적용하고 남은 타격 수를 반환. 아직 초기화 전(0)이면 hitsToDestroy에서 시작. 0이 되면 제거 대상.</summary>
    public int ApplySpecialHit(int row, int col, int hitsToDestroy)
    {
        if (specialHitRemaining == null || row < 0 || row >= Rows || col < 0 || col >= ActiveCols) return 0;
        if (row >= specialHitRemaining.Length || col >= specialHitRemaining[row].Length) return 0;
        int current = specialHitRemaining[row][col];
        if (current <= 0 && hitsToDestroy > 0) current = hitsToDestroy;
        current = Mathf.Max(0, current - 1);
        specialHitRemaining[row][col] = current;
        return current;
    }

    // ===== Vertical pick/place (top -> bottom) =====

    public (int row, int color) GetBottomMostBlock(int col)
    {
        if (col < 0 || col >= ActiveCols) return (-1, -1);
        for (int row = Rows - 1; row >= 0; row--)
        {
            int value = grid[row][col];
            if (value >= 0) return (row, value);
        }

        return (-1, -1);
    }

    // From bottom block, expand upward while color is same.
    public int GetConsecutiveSameColorStartUp(int col, int startRow)
    {
        if (col < 0 || col >= ActiveCols || startRow < 0 || startRow >= Rows) return startRow;

        int color = grid[startRow][col];
        if (color < 0) return startRow;

        int row = startRow;
        while (row - 1 >= 0 && grid[row - 1][col] == color)
        {
            row--;
        }

        return row;
    }

    public List<int> RemoveBlocksInColumn(int col, int startRow, int endRow)
    {
        var removed = new List<int>();
        if (col < 0 || col >= ActiveCols) return removed;

        int clampedStart = Mathf.Clamp(startRow, 0, Rows - 1);
        int clampedEnd = Mathf.Clamp(endRow, 0, Rows - 1);
        if (clampedEnd < clampedStart) return removed;

        for (int row = clampedStart; row <= clampedEnd; row++)
        {
            int value = grid[row][col];
            if (value >= 0)
            {
                removed.Add(value);
                grid[row][col] = -1;
                if (initialOrigin != null) initialOrigin[row][col] = false;
            }
        }

        return removed;
    }

    public bool TryPickColumn(int col) => TryPickColumn(col, out _);

    public bool TryPickColumn(int col, out BoardPickDebug.PickRejectReason rejectReason)
    {
        rejectReason = BoardPickDebug.PickRejectReason.Success;

        if (col < 0 || col >= ActiveCols)
        {
            rejectReason = BoardPickDebug.PickRejectReason.InvalidColumn;
            BoardPickDebug.LogPickReject(col, rejectReason, this, $"col out of range 0..{ActiveCols - 1}");
            return false;
        }

        if (IsHolding)
        {
            rejectReason = BoardPickDebug.PickRejectReason.AlreadyHolding;
            BoardPickDebug.LogPickReject(col, rejectReason, this, $"heldCount={heldStack.Count}");
            return false;
        }

        var (bottomRow, bottomId) = GetBottomMostBlock(col);
        if (bottomRow < 0)
        {
            rejectReason = BoardPickDebug.PickRejectReason.ColumnEmpty;
            BoardPickDebug.LogPickReject(col, rejectReason, this);
            return false;
        }

        // 아이템은 열 Pick 가능. 특수(100~199)는 canHold=false면 불가.
        if (IsItemBlockId(bottomId)) { /* item: allow */ }
        else if (bottomId >= FirstSpecialBlockId)
        {
            var typeData = GameManager.Instance?.SpecialBlockConfig?.GetTypeData(bottomId);
            if (typeData != null && !typeData.canHold)
            {
                rejectReason = BoardPickDebug.PickRejectReason.SpecialBlockNotHoldable;
                BoardPickDebug.LogPickReject(col, rejectReason, this,
                    $"bottom r{bottomRow} {BoardPickDebug.BlockLabel(bottomId)} template={typeData.template}");
                return false;
            }
        }

        int topRow = GetConsecutiveSameColorStartUp(col, bottomRow);
        var pickedOrigin = new List<bool>();
        for (int row = topRow; row <= bottomRow; row++)
            pickedOrigin.Add(initialOrigin != null && initialOrigin[row][col]);
        var removed = RemoveBlocksInColumn(col, topRow, bottomRow);
        if (removed.Count == 0)
        {
            rejectReason = BoardPickDebug.PickRejectReason.RemoveFailed;
            BoardPickDebug.LogPickReject(col, rejectReason, this, $"range r{topRow}..r{bottomRow}");
            return false;
        }

        heldStack.Clear();
        heldInitialOrigin.Clear();
        heldInitialOrigin.AddRange(pickedOrigin);
        heldStack.AddRange(removed);
        _heldFromItemButton = false;
        _heldItemCancelAllowed = true;
        return true;
    }

    public bool CanInsertColumn(int col, int stackSize)
    {
        if (col < 0 || col >= ActiveCols || stackSize <= 0) return false;

        int nonEmptyCount = 0;
        for (int row = 0; row < Rows; row++)
        {
            if (grid[row][col] >= 0) nonEmptyCount++;
        }

        return nonEmptyCount + stackSize <= Rows;
    }

    // Insert stack below existing blocks (top-aligned).
    // Blocks stay at top, stack attaches below them, rest is empty.
    public void InsertStackBelowBlocks(int col, List<int> stack)
    {
        if (col < 0 || col >= ActiveCols || stack == null || stack.Count == 0) return;

        var existing = new List<int>(Rows);
        var existingOrigin = new List<bool>(Rows);
        for (int row = 0; row < Rows; row++)
        {
            int value = grid[row][col];
            if (value >= 0)
            {
                existing.Add(value);
                existingOrigin.Add(initialOrigin != null && initialOrigin[row][col]);
            }
        }

        var newColumn = new List<int>(Rows);
        var newColumnOrigin = new List<bool>(Rows);
        newColumn.AddRange(existing);
        newColumnOrigin.AddRange(existingOrigin);
        newColumn.AddRange(stack);
        newColumnOrigin.AddRange(heldInitialOrigin);

        // Top-aligned: fill from row 0, rest is empty
        lastPlacedCells.Clear();
        for (int row = 0; row < Rows; row++)
        {
            grid[row][col] = row < newColumn.Count ? newColumn[row] : -1;
            if (initialOrigin != null)
                initialOrigin[row][col] = row < newColumnOrigin.Count && newColumnOrigin[row];
            if (row >= existing.Count && row < existing.Count + stack.Count)
                lastPlacedCells.Add((row, col));
        }

        //MoveCount Plus

    }

    /// <summary>Returns (row,col) of cells that were just filled by the last Place. Used to only clear matches that involve placed blocks.</summary>
    public List<(int row, int col)> GetLastPlacedCells()
    {
        return new List<(int row, int col)>(lastPlacedCells);
    }

    public bool TryPlaceColumn(int col)
    {
        if (!IsHolding) return false;
        if (!CanInsertColumn(col, heldStack.Count)) return false;

        InsertStackBelowBlocks(col, heldStack);
        heldStack.Clear();
        heldInitialOrigin.Clear();
        _heldFromItemButton = false;
        _heldItemCancelAllowed = true;
        return true;
    }

    public List<int> GetHeldStack() => heldStack;

    /// <summary>
    /// 아이템 버튼으로 아이템 블록 1개를 손에 든다(보드에서 집는 것과 같은 Place 흐름을 재사용).
    /// 200=Column, 201=Row, 202=RowAndColumn, 203=AnyColor, 204=Adjacent8.
    /// </summary>
    public bool TryPickItemBlock(int itemBlockId, bool allowCancel = true)
    {
        if (IsHolding)
        {
            BoardPickDebug.LogItemPickReject(itemBlockId, BoardPickDebug.PickRejectReason.ItemAlreadyHolding, this);
            return false;
        }
        if (!IsItemBlockId(itemBlockId))
        {
            BoardPickDebug.LogItemPickReject(itemBlockId, BoardPickDebug.PickRejectReason.ItemInvalidId, this);
            return false;
        }

        heldStack.Clear();
        heldStack.Add(itemBlockId);
        heldInitialOrigin.Clear();
        heldInitialOrigin.Add(false);
        _heldFromItemButton = true;
        _heldItemCancelAllowed = allowCancel;
        return true;
    }

    /// <summary>
    /// 아이템 버튼으로 든 블록 1개가 <paramref name="itemBlockId"/>와 같으면 내려놓기를 취소한다(인벤 복구는 호출 측 담당).
    /// 보드에서 집은 같은 ID 블록은 <see cref="HeldFromItemButton"/>이 false라 취소되지 않는다.
    /// </summary>
    public bool TryCancelSingleItemHold(int itemBlockId)
    {
        if (!_heldFromItemButton) return false;
        if (!_heldItemCancelAllowed) return false;
        if (!IsHolding || heldStack.Count != 1) return false;
        if (heldStack[0] != itemBlockId) return false;
        if (!IsItemBlockId(itemBlockId)) return false;
        heldStack.Clear();
        heldInitialOrigin.Clear();
        _heldFromItemButton = false;
        _heldItemCancelAllowed = true;
        return true;
    }

    /// <summary>
    /// Push all blocks down by 1 row and add a new row at the top.
    /// Returns true if successful, false if bottom row has blocks (cannot push).
    /// </summary>
    public bool PushDownAndAddRow(int[] newTopRow)
    {
        return PushDownAndAddRowInternal(newTopRow, false);
    }

    /// <summary>맨 아래 행에 블록이 하나라도 있으면 더 밀 수 없어 false (게임 오버 판정에 사용).</summary>
    public bool CanPushDownAndAddRow()
    {
        if (grid == null) return false;
        for (int col = 0; col < ActiveCols; col++)
        {
            if (grid[Rows - 1][col] >= 0)
                return false;
        }
        return true;
    }

    private bool PushDownAndAddRowInternal(int[] newTopRow, bool rowIsInitial)
    {
        if (!CanPushDownAndAddRow())
            return false;

        // Shift all rows down by 1 (grid + specialHitRemaining 함께 이동해 다타격 블록의 남은 타격 수 유지)
        for (int row = Rows - 1; row > 0; row--)
        {
            for (int col = 0; col < ActiveCols; col++)
            {
                grid[row][col] = grid[row - 1][col];
                if (initialOrigin != null)
                    initialOrigin[row][col] = initialOrigin[row - 1][col];
                if (specialHitRemaining != null)
                    specialHitRemaining[row][col] = specialHitRemaining[row - 1][col];
            }
        }

        // Add new row at top
        for (int col = 0; col < ActiveCols; col++)
        {
            grid[0][col] = (newTopRow != null && col < newTopRow.Length) ? newTopRow[col] : -1;
            if (initialOrigin != null)
                initialOrigin[0][col] = rowIsInitial && grid[0][col] >= 0;
            if (specialHitRemaining != null)
                specialHitRemaining[0][col] = 0;
        }

        return true;
    }

    /// <summary>
    /// Push down and add a random new row at the top.
    /// </summary>
    public bool PushDownAndAddRandomRow()
    {
        var newRow = new int[ActiveCols];
        for (int col = 0; col < ActiveCols; col++)
        {
            newRow[col] = Random.Range(0, ActiveColorCount);
        }

        return PushDownAndAddRowInternal(newRow, false);
    }

    /// <summary>다음에 위에서 추가될 스테이지 줄(큐 선두). 없으면 false.</summary>
    public bool TryPeekNextStageRow(out int[] row)
    {
        row = null;
        if (pendingStageRows.Count <= 0) return false;
        int[] src = pendingStageRows.Peek();
        row = new int[ActiveCols];
        for (int c = 0; c < ActiveCols; c++)
            row[c] = (src != null && c < src.Length) ? src[c] : -1;
        return true;
    }

    /// <summary>JSON 대기 줄 하나를 위에서 밀어 넣는다. 대기 줄이 없거나 밀 수 없으면 false.</summary>
    public bool TryPushDownAndAddNextStageRow()
    {
        if (pendingStageRows.Count <= 0) return false;
        int[] row = pendingStageRows.Peek();
        if (!PushDownAndAddRowInternal(row, true)) return false;
        pendingStageRows.Dequeue();
        pendingStageInitialBlockCount -= CountNonEmpty(row);
        return true;
    }

    /// <summary>
    /// 채워진 줄 수가 minRows보다 적으면 대기 줄을 밀어 넣어 minRows를 맞춘다.
    /// 밀어 넣기에 실패하면 false.
    /// </summary>
    public bool EnsureMinimumFilledRows(int minRows)
    {
        minRows = Mathf.Clamp(minRows, 0, Rows);
        while (GetFilledRowCount() < minRows)
        {
            // JSON 대기 줄이 바닥나면 더 채우지 않는다.
            if (pendingStageRows.Count <= 0)
                break;
            if (!TryPushDownAndAddNextStageRow())
                return false;
        }

        return true;
    }

    private static int CountNonEmpty(int[] row)
    {
        if (row == null) return 0;
        int n = 0;
        for (int i = 0; i < row.Length; i++)
            if (row[i] >= 0) n++;
        return n;
    }

    /// <summary>
    /// 막힘 판정: 지금 4개 이상 연결된 그룹이 없고, 색별 블록 수(와일드카드 포함)도 4개 미만이면 더 이상 매칭이 불가능하다고 본다.
    /// 특수 블록도 같은 ID가 4개 이상 남아 있으면 매칭 가능성이 있는 것으로 본다.
    /// </summary>
    public bool HasNoPossibleMatch(SpecialBlockConfig config)
    {
        var groups = FindMatchGroups(config);
        if (groups != null && groups.Count > 0) return false;

        var countPerColor = new int[ColorCount];
        int wildcardCount = 0;

        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                int v = grid[r][c];
                if (v >= 0 && v < ColorCount) countPerColor[v]++;
                else if (config != null && config.IsWildcard(v) && v != AnyColorItemBlockId) wildcardCount++;
            }
        }

        for (int i = 0; i < heldStack.Count; i++)
        {
            int v = heldStack[i];
            if (v >= 0 && v < ColorCount) countPerColor[v]++;
            else if (config != null && config.IsWildcard(v) && v != AnyColorItemBlockId) wildcardCount++;
        }

        for (int i = 0; i < ColorCount; i++)
        {
            if (countPerColor[i] + wildcardCount >= 4) return false;
        }

        var specialCounts = new Dictionary<int, int>();
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                int v = grid[r][c];
                if (v >= FirstSpecialBlockId && v < FirstItemBlockId)
                    specialCounts[v] = specialCounts.TryGetValue(v, out int n) ? n + 1 : 1;
            }
        }
        for (int i = 0; i < heldStack.Count; i++)
        {
            int v = heldStack[i];
            if (v >= FirstSpecialBlockId && v < FirstItemBlockId)
                specialCounts[v] = specialCounts.TryGetValue(v, out int n) ? n + 1 : 1;
        }
        foreach (var kv in specialCounts)
        {
            if (kv.Value >= 4) return false;
        }

        return true;
    }

    /// <summary>정산 연출용으로 다음에 꺼낼 초기 배치 블록 위치를 찾는다. 보드 → 손 순서이며, 손에 든 블록이면 row=-1, col=손 안 인덱스.</summary>
    public bool PeekNextInitialBlock(out int row, out int col)
    {
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                if (initialOrigin != null && initialOrigin[r][c] && grid[r][c] >= 0)
                {
                    row = r;
                    col = c;
                    return true;
                }
            }
        }
        for (int i = 0; i < heldInitialOrigin.Count; i++)
        {
            if (heldInitialOrigin[i])
            {
                row = -1;
                col = i;
                return true;
            }
        }
        row = -2;
        col = -1;
        return false;
    }

    /// <summary>PeekNextInitialBlock 결과를 제거한다. row&gt;=0이면 보드 칸, row==-1이면 손의 col번째 블록.</summary>
    public void PopPeekedInitialBlock(int row, int col)
    {
        if (row >= 0)
        {
            if (row < Rows && col >= 0 && col < ActiveCols && grid[row][col] >= 0)
            {
                grid[row][col] = -1;
                if (initialOrigin != null) initialOrigin[row][col] = false;
                if (specialHitRemaining != null && row < specialHitRemaining.Length && col < specialHitRemaining[row].Length)
                    specialHitRemaining[row][col] = 0;
            }
        }
        else if (row == -1 && col >= 0 && col < heldStack.Count)
        {
            heldStack.RemoveAt(col);
            heldInitialOrigin.RemoveAt(col);
            _heldFromItemButton = false;
            _heldItemCancelAllowed = true;
        }
    }

    // ===== Matching / Clear / Gravity / Resolve =====

    private static readonly int[] DirRow = { -1, 1, 0, 0 };
    private static readonly int[] DirCol = { 0, 0, -1, 1 };

    /// <summary>
    /// Find all connected groups of same color with size >= 4.
    /// (AnyColor 아이템 203은 일반 매칭 그룹에 포함하지 않는다)
    /// </summary>
    public List<List<(int row, int col)>> FindMatchGroups(SpecialBlockConfig config = null, HashSet<(int row, int col)> placedCellsOrNull = null)
    {
        var result = new List<List<(int, int)>>();
        var visited = new bool[Rows, ActiveCols];

        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < ActiveCols; c++)
            {
                if (visited[r, c]) continue;
                int color = grid[r][c];
                if (color < 0) continue;
                if (color == AnyColorItemBlockId) continue; // 203은 Place 효과로만 처리

                var group = new List<(int, int)>();
                var queue = new Queue<(int, int)>();
                queue.Enqueue((r, c));
                visited[r, c] = true;

                while (queue.Count > 0)
                {
                    var (cr, cc) = queue.Dequeue();
                    group.Add((cr, cc));
                    int curId = grid[cr][cc];

                    for (int d = 0; d < 4; d++)
                    {
                        int nr = cr + DirRow[d];
                        int nc = cc + DirCol[d];
                        if (nr < 0 || nr >= Rows || nc < 0 || nc >= ActiveCols) continue;
                        if (visited[nr, nc]) continue;
                        int neighborId = grid[nr][nc];
                        if (neighborId < 0) continue;
                        if (!CellsMatchForGroup(curId, neighborId, cr, cc, nr, nc, placedCellsOrNull, config)) continue;

                        visited[nr, nc] = true;
                        queue.Enqueue((nr, nc));
                    }
                }

                if (group.Count >= 4)
                    result.Add(group);
            }
        }

        return result;
    }

    /// <summary>두 칸이 같은 매칭 그룹에 들어갈 수 있는지. AnyColor(203)는 놓인 위치와 상관없이 매칭하지 않는다.</summary>
    private static bool CellsMatchForGroup(int idA, int idB, int rowA, int colA, int rowB, int colB, HashSet<(int row, int col)> placedCellsOrNull, SpecialBlockConfig config)
    {
        // 203은 색 매칭/그룹 확장에 참여하지 않는다.
        if (idA == AnyColorItemBlockId || idB == AnyColorItemBlockId)
            return false;

        // 일반 색·특수 블록 모두 "같은 ID"끼리만 연결.
        return idA == idB;
    }

    /// <summary>
    /// Clear matched groups and return total cleared count.
    /// </summary>
    public int ClearGroups(List<List<(int row, int col)>> groups)
    {
        int count = 0;
        foreach (var group in groups)
        {
            foreach (var (r, c) in group)
            {
                if (grid[r][c] >= 0)
                {
                    grid[r][c] = -1;
                    if (initialOrigin != null)
                        initialOrigin[r][c] = false;
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// 매칭 그룹에서 실제로 제거할 칸을 구한다. 특수 블록은 설정(canBeDestroyed, destroyCondition)에 따라 걸러낸다.
    /// SameIdMatch는 그룹에 포함되면 제거, AdjacentToMatch는 제거되는 칸 옆에서 타격, Never/canBeDestroyed=false는 제외.
    /// </summary>
    public HashSet<(int row, int col)> GetCellsToClear(List<List<(int row, int col)>> groups, SpecialBlockConfig config)
    {
        var toClear = new HashSet<(int row, int col)>();
        if (groups == null) return toClear;

        foreach (var group in groups)
        {
            foreach (var (r, c) in group)
            {
                int id = GetCell(r, c);
                if (id < 0) continue;
                if (id < FirstSpecialBlockId)
                {
                    toClear.Add((r, c));
                    continue;
                }
                if (config == null)
                {
                    toClear.Add((r, c));
                    continue;
                }
                var data = config.GetTypeData(id);
                if (data == null || !data.canBeDestroyed) continue;
                if (data.destroyCondition == SpecialDestroyCondition.Never) continue;
                if (data.destroyCondition != SpecialDestroyCondition.SameIdMatch) continue;

                // 다타격 블록은 마지막 1타 전까지는 남은 타격 수만 줄인다
                int hitsLeft = (specialHitRemaining != null && r < specialHitRemaining.Length && c < specialHitRemaining[r].Length)
                    ? specialHitRemaining[r][c] : 0;
                if (data.hitsToDestroy > 1)
                {
                    if (hitsLeft <= 0) hitsLeft = data.hitsToDestroy; // 초기화 전이면 최대값에서 시작
                    if (hitsLeft > 1)
                    {
                        if (specialHitRemaining != null && r < specialHitRemaining.Length && c < specialHitRemaining[r].Length)
                            specialHitRemaining[r][c] = hitsLeft - 1;
                        continue; // 이번에는 제거하지 않음
                    }
                }
                toClear.Add((r, c));
            }
        }

        // AdjacentToMatch: 매칭으로 처음 제거되는 셀(adjacentHitSources) 옆만 1히트. 이번 호출당 특수블록 1회만.
        // toClear에 나중에 들어간 2타 특수블록 좌표에서는 전파하지 않음(이중 히트 방지).
        if (config != null)
        {
            var adjacentHitSources = new HashSet<(int row, int col)>(toClear);
            var hitThisPass = new HashSet<(int row, int col)>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                var add = new List<(int row, int col)>();
                foreach (var (r, c) in adjacentHitSources)
                {
                    for (int d = 0; d < 4; d++)
                    {
                        int nr = r + DirRow[d], nc = c + DirCol[d];
                        if (nr < 0 || nr >= Rows || nc < 0 || nc >= ActiveCols) continue;
                        if (toClear.Contains((nr, nc))) continue;
                        int nid = GetCell(nr, nc);
                        if (nid < FirstSpecialBlockId) continue;
                        var nd = config.GetTypeData(nid);
                        if (nd == null || !nd.canBeDestroyed) continue;
                        if (nd.destroyCondition != SpecialDestroyCondition.AdjacentToMatch) continue;

                        if (nd.hitsToDestroy > 1)
                        {
                            if (hitThisPass.Contains((nr, nc))) continue;
                            hitThisPass.Add((nr, nc));
                            int hitsLeft = (specialHitRemaining != null && nr < specialHitRemaining.Length && nc < specialHitRemaining[nr].Length)
                                ? specialHitRemaining[nr][nc] : 0;
                            if (hitsLeft <= 0) hitsLeft = nd.hitsToDestroy;
                            hitsLeft--;
                            if (specialHitRemaining != null && nr < specialHitRemaining.Length && nc < specialHitRemaining[nr].Length)
                                specialHitRemaining[nr][nc] = Mathf.Max(0, hitsLeft);
                            if (hitsLeft <= 0) add.Add((nr, nc));
                        }
                        else
                            add.Add((nr, nc));
                    }
                }
                foreach (var p in add)
                {
                    if (toClear.Add(p)) changed = true;
                }
            }
        }

        return toClear;
    }

    /// <summary>
    /// 아이템 블록을 놓았을 때의 Place 효과로 제거할 칸을 구한다. 기준 위치는 lastPlacedCells.
    /// </summary>
    public HashSet<(int row, int col)> GetCellsToClearByPlaceEffect(PlaceClearEffect effect, List<(int row, int col)> lastPlacedCells)
    {
        var set = new HashSet<(int row, int col)>();
        if (effect == PlaceClearEffect.None || effect == PlaceClearEffect.AnyColor || lastPlacedCells == null || lastPlacedCells.Count == 0)
            return set;

        switch (effect)
        {
            case PlaceClearEffect.Column:
                foreach (var (r, c) in lastPlacedCells)
                {
                    for (int row = 0; row < Rows; row++)
                        set.Add((row, c));
                }
                break;

            case PlaceClearEffect.Row:
                foreach (var (r, c) in lastPlacedCells)
                {
                    for (int col = 0; col < ActiveCols; col++)
                        set.Add((r, col));
                }
                break;

            case PlaceClearEffect.RowAndColumn:
                foreach (var (r, c) in lastPlacedCells)
                {
                    for (int row = 0; row < Rows; row++) set.Add((row, c));
                    for (int col = 0; col < ActiveCols; col++) set.Add((r, col));
                }
                break;

            case PlaceClearEffect.Adjacent8:
                // 5x5 범위 (놓은 칸 기준 반경 2)
                const int radius = 2;
                foreach (var (r, c) in lastPlacedCells)
                {
                    for (int rr = r - radius; rr <= r + radius; rr++)
                    {
                        for (int cc = c - radius; cc <= c + radius; cc++)
                        {
                            if (rr >= 0 && rr < Rows && cc >= 0 && cc < ActiveCols)
                                set.Add((rr, cc));
                        }
                    }
                }
                break;

            case PlaceClearEffect.ClearAllOfAboveColor:
                // 203(Place) 규칙
                // - 놓인 칸 바로 위 블록이 일반 색일 때만 동작
                // - 보드에서 그 색 블록을 모두 제거
                // - 위가 비었거나 특수/아이템 블록이면 아무것도 제거하지 않음 (203도 남음)
                foreach (var (r, c) in lastPlacedCells)
                {
                    int aboveRow = r - 1;
                    if (aboveRow < 0) continue;

                    int aboveId = GetCell(aboveRow, c);
                    if (aboveId < 0 || aboveId >= ColorCount) continue; // 빈 칸/특수/아이템은 색 제거 없음

                    // 같은 일반 색 블록을 보드 전체에서 수집
                    for (int rr = 0; rr < Rows; rr++)
                    {
                        for (int cc = 0; cc < ActiveCols; cc++)
                        {
                            if (GetCell(rr, cc) == aboveId)
                                set.Add((rr, cc));
                        }
                    }

                    // 놓인 203 자신도 제거
                    set.Add((r, c));
                }
                break;
        }

        return set;
    }

    /// <summary>지정한 칸들을 비우고 제거한 블록 수를 반환.</summary>
    public int ClearCells(IEnumerable<(int row, int col)> cells)
    {
        int count = 0;
        if (cells == null) return count;
        foreach (var (r, c) in cells)
        {
            if (r >= 0 && r < Rows && c >= 0 && c < ActiveCols && grid[r][c] >= 0)
            {
                grid[r][c] = -1;
                if (initialOrigin != null)
                    initialOrigin[r][c] = false;
                if (specialHitRemaining != null && r < specialHitRemaining.Length && c < specialHitRemaining[r].Length)
                    specialHitRemaining[r][c] = 0;
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Apply gravity: compact each column so blocks are top-aligned. specialHitRemaining도 블록과 함께 이동.
    /// </summary>
    public void ApplyGravity()
    {
        for (int col = 0; col < ActiveCols; col++)
        {
            var blocks = new List<int>();
            var origins = new List<bool>();
            var hits = new List<int>();
            for (int row = 0; row < Rows; row++)
            {
                if (grid[row][col] >= 0)
                {
                    blocks.Add(grid[row][col]);
                    origins.Add(initialOrigin != null && initialOrigin[row][col]);
                    hits.Add(specialHitRemaining != null && row < specialHitRemaining.Length && col < specialHitRemaining[row].Length ? specialHitRemaining[row][col] : 0);
                }
            }

            for (int row = 0; row < Rows; row++)
            {
                grid[row][col] = row < blocks.Count ? blocks[row] : -1;
                if (initialOrigin != null)
                    initialOrigin[row][col] = row < origins.Count && origins[row];
                if (specialHitRemaining != null && row < specialHitRemaining.Length && col < specialHitRemaining[row].Length)
                    specialHitRemaining[row][col] = row < hits.Count ? hits[row] : 0;
            }
        }
    }

    /// <summary>
    /// Resolve chain: match -> clear -> gravity, repeat until no matches.
    /// Returns total cleared count.
    /// </summary>
    public int Resolve()
    {
        int totalCleared = 0;

        while (true)
        {
            var groups = FindMatchGroups();
            if (groups.Count == 0) break;

            int cleared = ClearGroups(groups);
            totalCleared += cleared;
            ApplyGravity();
        }

        return totalCleared;
    }
}
