using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// initialGrid 색 덩어리 제한. 같은 색 4칸 이상 연결 시 시작 직후 클리어가 쉬워짐.
/// </summary>
public static class ChapterLevelInitialGrid
{
    public const int MatchClearMinSize = 4;
    public const int DefaultMaxSameColorCluster = 3;

    public static int GetMaxSameColorClusterForStage(int stageNumber) => DefaultMaxSameColorCluster;

    public static int[][] GenerateGreedy(int rows, int cols, int colorLimit, int maxClusterSize)
    {
        colorLimit = Mathf.Clamp(colorLimit, 1, LevelProgressionDesign.MaxPaletteColorCount);
        maxClusterSize = Mathf.Max(1, maxClusterSize);

        var grid = new int[rows][];
        for (int r = 0; r < rows; r++)
        {
            grid[r] = new int[cols];
            for (int c = 0; c < cols; c++)
                grid[r][c] = PickColorForCell(grid, r, c, rows, cols, colorLimit, maxClusterSize);
        }

        SoftenColorClusters(grid, colorLimit, maxClusterSize, maxPasses: 48);
        return grid;
    }

    public static void SoftenLevelGrid(LevelData stage, int stageNumber)
    {
        if (stage?.initialGrid == null || stage.initialGrid.Length == 0) return;

        int palette = LevelProgressionDesign.GetPaletteColorCount(stageNumber);
        int maxCluster = GetMaxSameColorClusterForStage(stageNumber);
        int rows = stage.initialGrid.Length;
        int cols = LevelProgressionDesign.GetBoardColumnCount(stageNumber);

        var grid = new int[rows][];
        for (int r = 0; r < rows; r++)
        {
            var src = stage.initialGrid[r]?.row;
            grid[r] = new int[cols];
            for (int c = 0; c < cols; c++)
                grid[r][c] = src != null && c < src.Length ? src[c] : -1;
        }

        FillEmptyCellsInPopulatedRows(grid, palette, maxCluster);
        SoftenColorClusters(grid, palette, maxCluster, maxPasses: 64);

        for (int r = 0; r < rows; r++)
        {
            if (stage.initialGrid[r] == null)
                stage.initialGrid[r] = new LevelGridRow();
            if (stage.initialGrid[r].row == null || stage.initialGrid[r].row.Length != cols)
                stage.initialGrid[r].row = new int[cols];
            for (int c = 0; c < cols; c++)
                stage.initialGrid[r].row[c] = grid[r][c];
        }
    }

    public static bool HasOversizedColorCluster(int[][] grid, int palette, int maxClusterSize)
    {
        return FindLargestColorCluster(grid, palette) > maxClusterSize;
    }

    public static int CountColorClustersAtLeast(int[][] grid, int palette, int minSize)
    {
        if (grid == null || grid.Length == 0) return 0;
        int rows = grid.Length;
        int cols = grid[0].Length;
        bool[,] visited = new bool[rows, cols];
        int count = 0;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (visited[r, c] || !IsPaletteColor(grid[r][c], palette)) continue;
                int size = FloodFill(grid, r, c, rows, cols, palette, visited);
                if (size >= minSize) count++;
            }
        }

        return count;
    }

    static void SoftenColorClusters(int[][] grid, int palette, int maxClusterSize, int maxPasses)
    {
        for (int pass = 0; pass < maxPasses; pass++)
        {
            if (!TryBreakOneOversizedCluster(grid, palette, maxClusterSize))
                break;
        }
    }

    static bool TryBreakOneOversizedCluster(int[][] grid, int palette, int maxClusterSize)
    {
        int rows = grid.Length;
        int cols = grid[0].Length;
        bool[,] visited = new bool[rows, cols];
        List<Vector2Int> bestCells = null;
        int bestSize = 0;
        int bestColor = -1;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (visited[r, c] || !IsPaletteColor(grid[r][c], palette)) continue;
                int color = grid[r][c];
                var cells = new List<Vector2Int>();
                int size = FloodFillCollect(grid, r, c, rows, cols, palette, color, visited, cells);
                if (size <= maxClusterSize) continue;
                if (size > bestSize)
                {
                    bestSize = size;
                    bestColor = color;
                    bestCells = cells;
                }
            }
        }

        if (bestCells == null || bestCells.Count == 0) return false;

        int center = bestCells.Count / 2;
        var target = bestCells[center];
        int current = grid[target.x][target.y];

        int bestPick = -1;
        int bestLargest = int.MaxValue;
        for (int color = 0; color < palette; color++)
        {
            if (color == current) continue;
            grid[target.x][target.y] = color;
            int largest = FindLargestColorCluster(grid, palette);
            if (largest <= maxClusterSize)
            {
                grid[target.x][target.y] = color;
                return true;
            }
            if (largest < bestLargest)
            {
                bestLargest = largest;
                bestPick = color;
            }
        }

        grid[target.x][target.y] = bestPick >= 0 ? bestPick : (current + 1) % palette;
        return true;
    }

    static int FindLargestColorCluster(int[][] grid, int palette)
    {
        if (grid == null || grid.Length == 0) return 0;
        int rows = grid.Length;
        int cols = grid[0].Length;
        bool[,] visited = new bool[rows, cols];
        int largest = 0;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (visited[r, c] || !IsPaletteColor(grid[r][c], palette)) continue;
                int size = FloodFill(grid, r, c, rows, cols, palette, visited);
                if (size > largest) largest = size;
            }
        }

        return largest;
    }

    static int FloodFill(int[][] grid, int r, int c, int rows, int cols, int palette, bool[,] visited)
    {
        int color = grid[r][c];
        var cells = new List<Vector2Int>();
        return FloodFillCollect(grid, r, c, rows, cols, palette, color, visited, cells);
    }

    static int FloodFillCollect(int[][] grid, int r, int c, int rows, int cols, int palette, int color, bool[,] visited, List<Vector2Int> cells)
    {
        if (!IsPaletteColor(color, palette)) return 0;
        var q = new Queue<Vector2Int>();
        q.Enqueue(new Vector2Int(r, c));
        visited[r, c] = true;
        int[] dr = { -1, 1, 0, 0 };
        int[] dc = { 0, 0, -1, 1 };

        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            cells.Add(cur);
            for (int i = 0; i < 4; i++)
            {
                int nr = cur.x + dr[i];
                int nc = cur.y + dc[i];
                if (nr < 0 || nr >= rows || nc < 0 || nc >= cols) continue;
                if (visited[nr, nc] || grid[nr][nc] != color) continue;
                visited[nr, nc] = true;
                q.Enqueue(new Vector2Int(nr, nc));
            }
        }

        return cells.Count;
    }

    /// <summary>
    /// 500+ 등 열 수 확장: 행을 targetCols로 패딩한 뒤, 블록이 있는 행의 빈 칸을 색으로 채움.
    /// Chapter Level Pipeline / 맵 자동 생성에서 사용.
    /// </summary>
    public static void EnsureColumnWidth(LevelData stage, int stageNumber)
    {
        if (stage?.initialGrid == null) return;

        int targetCols = LevelProgressionDesign.GetBoardColumnCount(stageNumber);
        for (int r = 0; r < stage.initialGrid.Length; r++)
        {
            var src = stage.initialGrid[r]?.row;
            if (src == null)
            {
                stage.initialGrid[r] = new LevelGridRow { row = new int[targetCols] };
                for (int c = 0; c < targetCols; c++)
                    stage.initialGrid[r].row[c] = -1;
                continue;
            }
            if (src.Length >= targetCols) continue;
            var padded = new int[targetCols];
            for (int c = 0; c < src.Length; c++)
                padded[c] = src[c];
            for (int c = src.Length; c < targetCols; c++)
                padded[c] = -1;
            stage.initialGrid[r].row = padded;
        }

        int palette = LevelProgressionDesign.GetPaletteColorCount(stageNumber);
        int maxCluster = GetMaxSameColorClusterForStage(stageNumber);
        FillEmptyCellsInLevelGrid(stage.initialGrid, palette, maxCluster);
    }

    public static void FillEmptyCellsInLevelGrid(LevelGridRow[] initialGrid, int palette, int maxClusterSize = DefaultMaxSameColorCluster)
    {
        if (initialGrid == null || initialGrid.Length == 0) return;

        int rows = initialGrid.Length;
        int cols = 0;
        for (int r = 0; r < rows; r++)
        {
            var row = initialGrid[r]?.row;
            if (row != null && row.Length > cols)
                cols = row.Length;
        }
        if (cols <= 0) return;

        var grid = new int[rows][];
        for (int r = 0; r < rows; r++)
        {
            var src = initialGrid[r]?.row;
            grid[r] = new int[cols];
            for (int c = 0; c < cols; c++)
                grid[r][c] = src != null && c < src.Length ? src[c] : -1;
        }

        FillEmptyCellsInPopulatedRows(grid, palette, maxClusterSize);

        for (int r = 0; r < rows; r++)
        {
            if (initialGrid[r] == null)
                initialGrid[r] = new LevelGridRow();
            initialGrid[r].row = grid[r];
        }
    }

    static void FillEmptyCellsInPopulatedRows(int[][] grid, int palette, int maxClusterSize)
    {
        if (grid == null || grid.Length == 0) return;
        palette = Mathf.Clamp(palette, 1, LevelProgressionDesign.MaxPaletteColorCount);
        maxClusterSize = Mathf.Max(1, maxClusterSize);

        int rows = grid.Length;
        int cols = grid[0].Length;
        for (int r = 0; r < rows; r++)
        {
            if (grid[r] == null || grid[r].Length < cols)
                continue;
            if (!RowHasAnyBlock(grid[r], cols))
                continue;
            for (int c = 0; c < cols; c++)
            {
                if (grid[r][c] != -1)
                    continue;
                grid[r][c] = PickColorForCell(grid, r, c, rows, cols, palette, maxClusterSize);
            }
        }
    }

    static bool RowHasAnyBlock(int[] row, int cols)
    {
        for (int c = 0; c < cols && c < row.Length; c++)
        {
            if (row[c] >= 0)
                return true;
        }
        return false;
    }

    static int PickColorForCell(int[][] grid, int r, int c, int rows, int cols, int palette, int maxClusterSize)
    {
        var order = new List<int>(palette);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        int bestFallback = 0;
        int bestFallbackSize = int.MaxValue;

        foreach (int color in order)
        {
            int size = ClusterSizeIfPlace(grid, r, c, rows, cols, color);
            if (size <= maxClusterSize) return color;
            if (size < bestFallbackSize)
            {
                bestFallbackSize = size;
                bestFallback = color;
            }
        }

        return bestFallback;
    }

    static int ClusterSizeIfPlace(int[][] grid, int r, int c, int rows, int cols, int color)
    {
        int size = 1;
        bool[,] seenComp = new bool[rows, cols];
        int[] dr = { -1, 1, 0, 0 };
        int[] dc = { 0, 0, -1, 1 };

        for (int i = 0; i < 4; i++)
        {
            int nr = r + dr[i];
            int nc = c + dc[i];
            if (nr < 0 || nr >= rows || nc < 0 || nc >= cols) continue;
            if (grid[nr][nc] != color || seenComp[nr, nc]) continue;

            var compCells = new List<Vector2Int>();
            int compSize = FloodFillCollectSameColor(grid, nr, nc, rows, cols, color, seenComp, compCells);
            size += compSize;
        }

        return size;
    }

    static int FloodFillCollectSameColor(int[][] grid, int r, int c, int rows, int cols, int color, bool[,] visited, List<Vector2Int> cells)
    {
        var q = new Queue<Vector2Int>();
        q.Enqueue(new Vector2Int(r, c));
        visited[r, c] = true;
        int[] dr = { -1, 1, 0, 0 };
        int[] dc = { 0, 0, -1, 1 };

        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            cells.Add(cur);
            for (int i = 0; i < 4; i++)
            {
                int nr = cur.x + dr[i];
                int nc = cur.y + dc[i];
                if (nr < 0 || nr >= rows || nc < 0 || nc >= cols) continue;
                if (visited[nr, nc] || grid[nr][nc] != color) continue;
                visited[nr, nc] = true;
                q.Enqueue(new Vector2Int(nr, nc));
            }
        }

        return cells.Count;
    }

    static bool IsPaletteColor(int v, int palette) => v >= 0 && v < palette;
}
