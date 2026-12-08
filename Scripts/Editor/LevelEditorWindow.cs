using UnityEngine;
using UnityEditor;
using System.IO;
using System;

/// <summary>
/// 레벨 에디터: 챕터 JSON 로드/저장, 스테이지별 initialGrid·난이도 편집.
/// 메뉴: Tools > StackFour > Level Editor
/// </summary>
public class LevelEditorWindow : EditorWindow
{
    const string LevelsFolder = "Levels";
    const int Rows = 7;
    const int Cols = 6;
    const int FirstSpecialBlockId = Board.FirstSpecialBlockId;
    const int FirstItemBlockId = Board.FirstItemBlockId;

    string _chapterFileName = "chapter1";
    ChapterData _chapter;
    int _stageIndex;
    Vector2 _scrollGrid;
    Vector2 _scrollParams;
    int _brushId = -1; // -1=빈칸, 0~3=색, 100+=특수, 200+=아이템
    readonly int[] _brushOptions =
    {
        -1, 0, 1, 2, 3,
        Board.FirstSpecialBlockId, Board.FirstSpecialBlockId + 1,
        Board.ItemColumnBlockId, Board.ItemRowBlockId, Board.ItemRowAndColumnBlockId,
        Board.AnyColorItemBlockId, Board.ItemAdjacent8BlockId
    };
    const int BrushButtonMinWidth = 88;
    string _status = "";
    int _draftFillRows = 5; // 초안 생성 시 채울 행 수 (0~7)
    int _draftDifficulty = 1; // 0=쉬움, 1=보통, 2=어려움 (채울 행/비율에 반영)

    [MenuItem("Tools/StackFour/Level Editor")]
    public static void Open()
    {
        var w = GetWindow<LevelEditorWindow>("Level Editor");
        w.minSize = new Vector2(400, 500);
    }

    void OnGUI()
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Level Editor", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("스테이지 1개 손편집용. 챕터 전체 규칙·맵 일괄 적용은 Tools → StackFour → Chapter Level Pipeline.", MessageType.None);

        // --- 챕터 로드 ---
        EditorGUILayout.BeginHorizontal();
        _chapterFileName = EditorGUILayout.TextField("Chapter", _chapterFileName);
        if (GUILayout.Button("Load", GUILayout.Width(50)))
            LoadChapter();
        EditorGUILayout.EndHorizontal();

        if (_chapter?.stages == null || _chapter.stages.Length == 0)
        {
            EditorGUILayout.HelpBox("Load a chapter (e.g. chapter1) or create new.", MessageType.Info);
            if (GUILayout.Button("Create New Chapter"))
                CreateNewChapter();
            if (!string.IsNullOrEmpty(_status)) EditorGUILayout.LabelField(_status);
            return;
        }

        // --- 스테이지 선택 ---
        _stageIndex = Mathf.Clamp(EditorGUILayout.IntSlider("Stage Index", _stageIndex, 0, _chapter.stages.Length - 1), 0, _chapter.stages.Length - 1);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Prev")) _stageIndex = Mathf.Max(0, _stageIndex - 1);
        if (GUILayout.Button("Next")) _stageIndex = Mathf.Min(_chapter.stages.Length - 1, _stageIndex + 1);
        if (GUILayout.Button("Add Stage")) AddStage();
        if (_chapter.stages.Length > 1 && GUILayout.Button("Remove Stage")) RemoveCurrentStage();
        EditorGUILayout.EndHorizontal();

        LevelData level = _chapter.stages[_stageIndex];
        if (level.initialGrid == null || level.initialGrid.Length != Rows)
            EnsureInitialGrid(level);

        // --- 초안 생성 ---
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Generate Draft", EditorStyles.boldLabel);
        _draftFillRows = Mathf.Clamp(EditorGUILayout.IntField("Fill Rows (top)", _draftFillRows), 0, Rows);
        _draftDifficulty = EditorGUILayout.Popup("Difficulty", _draftDifficulty, new[] { "Easy", "Normal", "Hard" });
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Generate initialGrid from Stage Params"))
        {
            GenerateDraft(level);
            _status = "Draft generated (fillRows=" + _draftFillRows + ").";
        }
        EditorGUILayout.EndHorizontal();

        // --- 브러시 ---
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Brush (click grid to paint)", EditorStyles.miniLabel);
        EditorGUILayout.BeginHorizontal();
        foreach (int id in _brushOptions)
        {
            if (GUILayout.Toggle(_brushId == id, LabelForBlockId(id), EditorStyles.miniButton, GUILayout.MinWidth(BrushButtonMinWidth)))
                _brushId = id;
        }
        EditorGUILayout.EndHorizontal();

        // --- 그리드 ---
        _scrollGrid = EditorGUILayout.BeginScrollView(_scrollGrid, GUILayout.Height(520));
        DrawGrid(level);
        EditorGUILayout.EndScrollView();

        // --- 레벨 파라미터 ---
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Stage Params", EditorStyles.boldLabel);
        _scrollParams = EditorGUILayout.BeginScrollView(_scrollParams, GUILayout.Height(320));
        level.stage = EditorGUILayout.IntField("Stage Number", level.stage);

        level.clearType = EditorGUILayout.IntPopup(
            "Clear Type",
            Mathf.Clamp(level.clearType, 1, 3),
            new[] { "1 All Blocks", "2 Color Count", "3 Special Count" },
            new[] { 1, 2, 3 });
        if (level.clearType == (int)ClearConditionType.ClearColorCount)
        {
            level.clearColorIndex = EditorGUILayout.IntSlider("Clear Color", level.clearColorIndex, 0, 3);
            level.clearTargetCount = EditorGUILayout.IntField("Clear Target Count", level.clearTargetCount);
        }
        else if (level.clearType == (int)ClearConditionType.ClearSpecialBlockCount)
        {
            level.clearSpecialBlockId = EditorGUILayout.IntField("Clear Special Block Id", level.clearSpecialBlockId);
            level.clearTargetCount = EditorGUILayout.IntField("Clear Target Count", level.clearTargetCount);
        }

        level.moveLimit = EditorGUILayout.IntField("Move Limit", level.moveLimit);
        level.rowRefillIntervalSec = EditorGUILayout.IntSlider(
            "Row Refill Interval (sec)",
            Mathf.Clamp(
                level.rowRefillIntervalSec > 0
                    ? level.rowRefillIntervalSec
                    : LevelProgressionDesign.RollRowRefillIntervalSecForStage(level.stage),
                LevelProgressionDesign.MinRowRefillIntervalSec,
                LevelProgressionDesign.MaxRowRefillIntervalSec),
            LevelProgressionDesign.MinRowRefillIntervalSec,
            LevelProgressionDesign.MaxRowRefillIntervalSec);
        DrawBonusObjectives(level);
        EditorGUILayout.HelpBox(
            "보너스: bonusObjectives를 비우거나 필드를 생략하면 추가 목표 없음(클리어 보상만).\n" +
            "clearType 1: 초기 블록 0개가 되면 클리어. 매칭 불가 시 막힘 정산(무브 소모).",
            MessageType.Info);
        EditorGUILayout.EndScrollView();

        EditorGUILayout.Space(4);
        if (GUILayout.Button("Save Chapter"))
            SaveChapter();
        if (!string.IsNullOrEmpty(_status)) EditorGUILayout.LabelField(_status, EditorStyles.helpBox);
    }

    void DrawBonusObjectives(LevelData level)
    {
        int count = level.bonusObjectives != null ? level.bonusObjectives.Length : 0;
        int newCount = Mathf.Max(0, EditorGUILayout.IntField("Bonus Objectives", count));
        if (newCount != count)
        {
            var next = new BonusObjectiveData[newCount];
            for (int i = 0; i < newCount; i++)
            {
                if (level.bonusObjectives != null && i < level.bonusObjectives.Length && level.bonusObjectives[i] != null)
                    next[i] = level.bonusObjectives[i];
                else
                    next[i] = new BonusObjectiveData();
            }
            level.bonusObjectives = next;
        }

        if (level.bonusObjectives == null) return;
        for (int i = 0; i < level.bonusObjectives.Length; i++)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"Bonus {i + 1}", EditorStyles.miniBoldLabel);
            if (level.bonusObjectives[i] == null)
                level.bonusObjectives[i] = new BonusObjectiveData();
            level.bonusObjectives[i].colorIndex = EditorGUILayout.IntSlider("Color", level.bonusObjectives[i].colorIndex, 0, 3);
            level.bonusObjectives[i].targetCount = EditorGUILayout.IntField("Target Count", level.bonusObjectives[i].targetCount);
            EditorGUILayout.EndVertical();
        }
    }

    string LabelForBlockId(int id)
    {
        if (id < 0) return "□";
        if (id == 0) return "R";
        if (id == 1) return "Y";
        if (id == 2) return "G";
        if (id == 3) return "B";
        if (id == Board.FirstSpecialBlockId) return "Lock";
        if (id == Board.FirstSpecialBlockId + 1) return "HitBlock";
        if (id == Board.ItemColumnBlockId) return "Column";
        if (id == Board.ItemRowBlockId) return "Row";
        if (id == Board.ItemRowAndColumnBlockId) return "RowAndColumn";
        if (id == Board.AnyColorItemBlockId) return "AnyColor";
        if (id == Board.ItemAdjacent8BlockId) return "Adjacent8";
        if (id == Board.FirstSpecialBlockId + 2) return "102";
        return id.ToString();
    }

    void LoadChapter()
    {
        _status = "";
        _chapterFileName = NormalizeChapterFileName(_chapterFileName);
        string path = Path.Combine(Application.streamingAssetsPath, LevelsFolder, _chapterFileName.Trim() + ".json");
        if (!File.Exists(path))
        {
            _chapter = null;
            _status = "File not found: " + path;
            return;
        }
        string json = File.ReadAllText(path);
        _chapter = JsonUtility.FromJson<ChapterData>(json);
        if (_chapter?.stages == null) _chapter = new ChapterData { stages = new LevelData[0] };
        _stageIndex = Mathf.Clamp(_stageIndex, 0, _chapter.stages.Length - 1);
        _status = "Loaded " + _chapter.stages.Length + " stages.";
    }

    void CreateNewChapter()
    {
        _chapterFileName = NormalizeChapterFileName(_chapterFileName);
        //_chapter = new ChapterData { stages = new LevelData[] { NewBlankLevel() } };
        _stageIndex = 0;
        _status = "New chapter in memory. Save to write file.";
    }

    void AddStage()
    {
        var list = new LevelData[_chapter.stages.Length + 1];
        for (int i = 0; i < _chapter.stages.Length; i++) list[i] = _chapter.stages[i];
        //list[list.Length - 1] = NewBlankLevel();
        list[list.Length - 1].stage = list.Length;
        _chapter.stages = list;
        _stageIndex = list.Length - 1;
        _status = "Stage added.";
    }

    void RemoveCurrentStage()
    {
        if (_chapter.stages.Length <= 1) return;
        var list = new LevelData[_chapter.stages.Length - 1];
        int j = 0;
        for (int i = 0; i < _chapter.stages.Length; i++)
            if (i != _stageIndex) list[j++] = _chapter.stages[i];
        _chapter.stages = list;
        _stageIndex = Mathf.Clamp(_stageIndex, 0, _chapter.stages.Length - 1);
        _status = "Stage removed.";
    }

    //LevelData NewBlankLevel()
    //{
    //    var level = new LevelData { stage = 1, moveLimit = 99, addRowEveryNPlaces = 2 };
    //    level.initialGrid = new LevelGridRow[Rows];
    //    for (int r = 0; r < Rows; r++)
    //    {
    //        level.initialGrid[r] = new LevelGridRow { row = new int[Cols] };
    //        for (int c = 0; c < Cols; c++) level.initialGrid[r].row[c] = -1;
    //    }
    //    return level;
    //}

    void GenerateDraft(LevelData level)
    {
        int fillRows = Mathf.Clamp(_draftFillRows, 0, Rows);
        level.initialGrid = new LevelGridRow[Rows];
        var rng = new System.Random((int)(DateTime.UtcNow.Ticks % int.MaxValue));

        // 소거 모드: 4연결 없이 난이도별 색 분포
        GenerateDraftTotalBlocks(level, fillRows, rng);
    }

    void GenerateDraftTotalBlocks(LevelData level, int fillRows, System.Random rng)
    {
        for (int r = 0; r < Rows; r++)
        {
            level.initialGrid[r] = new LevelGridRow { row = new int[Cols] };
            for (int c = 0; c < Cols; c++)
            {
                if (r >= fillRows) { level.initialGrid[r].row[c] = -1; continue; }
                level.initialGrid[r].row[c] = PickColorTotalBlocks(level, r, c, fillRows, rng);
            }
        }
    }

    /// <summary>모든 난이도 공통: 4연결 없음. Easy=이웃과 같은 색 선호, Normal=랜덤, Hard=이웃과 다른 색 선호.</summary>
    int PickColorTotalBlocks(LevelData level, int row, int col, int fillRows, System.Random rng)
    {
        var allowed = GetAllowedColorsNoFourMatch(level, row, col, fillRows);
        if (allowed.Count == 0) return rng.Next(0, 4);
        int left = col > 0 && IsFilled(level, row, col - 1, row, col) ? level.initialGrid[row].row[col - 1] : -1;
        int top = row > 0 && IsFilled(level, row - 1, col, row, col) ? level.initialGrid[row - 1].row[col] : -1;
        if (_draftDifficulty == 0) // Easy: 이웃과 같은 색이면 그 색 선호 (2~3개 뭉침, 터치기 쉬움)
        {
            if (left >= 0 && left < 4 && allowed.Contains(left) && rng.NextDouble() < 0.7) return left;
            if (top >= 0 && top < 4 && allowed.Contains(top) && rng.NextDouble() < 0.7) return top;
        }
        else if (_draftDifficulty == 2) // Hard: 이웃과 다른 색 선호 (최대한 흩어짐, 터치기 어려움)
        {
            var notNeighbor = new System.Collections.Generic.List<int>();
            foreach (int c in allowed)
                if (c != left && c != top) notNeighbor.Add(c);
            if (notNeighbor.Count > 0 && rng.NextDouble() < 0.7)
                return notNeighbor[rng.Next(0, notNeighbor.Count)];
        }
        return allowed[rng.Next(0, allowed.Count)];
    }

    /// <summary>이 칸에 넣어도 4연결이 안 되는 색들의 목록.</summary>
    System.Collections.Generic.List<int> GetAllowedColorsNoFourMatch(LevelData level, int row, int col, int fillRows)
    {
        var forbidden = new bool[4];
        int[] dr = { -1, 1, 0, 0 }, dc = { 0, 0, -1, 1 };
        for (int color = 0; color < 4; color++)
        {
            int startR = -1, startC = -1;
            for (int d = 0; d < 4; d++)
            {
                int nr = row + dr[d], nc = col + dc[d];
                if (nr < 0 || nr >= fillRows || nc < 0 || nc >= Cols) continue;
                if (!IsFilled(level, nr, nc, row, col)) continue;
                if (level.initialGrid[nr].row[nc] == color) { startR = nr; startC = nc; break; }
            }
            if (startR < 0) continue;
            int count = GetConnectedSameColorCount(level, startR, startC, color, row, col, fillRows);
            if (count >= 3) forbidden[color] = true;
        }
        var allowed = new System.Collections.Generic.List<int>();
        for (int c = 0; c < 4; c++)
            if (!forbidden[c]) allowed.Add(c);
        return allowed;
    }

    /// <summary>row-major로 채울 때 (nr,nc)가 이미 채워진 칸인지. 현재 채우는 칸은 (currentRow, currentCol).</summary>
    bool IsFilled(LevelData level, int nr, int nc, int currentRow, int currentCol)
    {
        if (level?.initialGrid == null || nr >= level.initialGrid.Length || level.initialGrid[nr]?.row == null || nc >= level.initialGrid[nr].row.Length)
            return false;
        if (nr < currentRow) return true;
        if (nr == currentRow && nc < currentCol) return true;
        return false;
    }

    /// <summary>채워진 영역에서 (r,c)와 같은 색으로 연결된 칸 수. (excludeRow, excludeCol)은 비어 있어서 제외. 채워진 칸만 탐색.</summary>
    int GetConnectedSameColorCount(LevelData level, int r, int c, int color, int excludeRow, int excludeCol, int fillRows)
    {
        var visited = new bool[Rows, Cols];
        var queue = new System.Collections.Generic.Queue<(int row, int col)>();
        queue.Enqueue((r, c));
        visited[r, c] = true;
        int count = 0;
        int[] dr = { -1, 1, 0, 0 }, dc = { 0, 0, -1, 1 };
        while (queue.Count > 0 && count < 4)
        {
            var (cr, cc) = queue.Dequeue();
            count++;
            for (int d = 0; d < 4; d++)
            {
                int nr = cr + dr[d], nc = cc + dc[d];
                if (nr == excludeRow && nc == excludeCol) continue;
                if (nr < 0 || nr >= fillRows || nc < 0 || nc >= Cols) continue;
                if (!IsFilled(level, nr, nc, excludeRow, excludeCol)) continue;
                if (visited[nr, nc]) continue;
                if (level.initialGrid[nr].row[nc] != color) continue;
                visited[nr, nc] = true;
                queue.Enqueue((nr, nc));
            }
        }
        return count;
    }

    void EnsureInitialGrid(LevelData level)
    {
        var old = level.initialGrid;
        level.initialGrid = new LevelGridRow[Rows];
        for (int r = 0; r < Rows; r++)
        {
            level.initialGrid[r] = new LevelGridRow { row = new int[Cols] };
            for (int c = 0; c < Cols; c++)
                level.initialGrid[r].row[c] = (old != null && r < old.Length && old[r]?.row != null && c < old[r].row.Length)
                    ? old[r].row[c] : -1;
        }
    }

    void DrawGrid(LevelData level)
    {
        int cellSize = 48;
        for (int row = 0; row < Rows; row++)
        {
            EditorGUILayout.BeginHorizontal();
            for (int col = 0; col < Cols; col++)
            {
                int id = level.initialGrid[row].row[col];
                string label = LabelForBlockId(id);
                var style = new GUIStyle(GUI.skin.button);
                if (id >= 0 && id < 4) style.normal.textColor = Color.white;
                if (GUILayout.Button(label, style, GUILayout.Width(cellSize), GUILayout.Height(cellSize)))
                {
                    level.initialGrid[row].row[col] = _brushId;
                    Repaint();
                }
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    void SaveChapter()
    {
        if (_chapter == null) { _status = "No chapter loaded."; return; }
        _chapterFileName = NormalizeChapterFileName(_chapterFileName);
        string dir = Path.Combine(Application.streamingAssetsPath, LevelsFolder);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, _chapterFileName.Trim() + ".json");
        string json = JsonUtility.ToJson(_chapter, true);
        File.WriteAllText(path, json);
        _status = "Saved: " + path;
        AssetDatabase.Refresh();
    }

    static string NormalizeChapterFileName(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "chapter1";
        string s = input.Trim();

        // Strip extension if user pasted it
        if (s.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            s = s.Substring(0, s.Length - 5);

        // Common formats: "chapter_01", "chapter01", "chapter 1", "01", "1"
        s = s.Replace(" ", "");

        string digits = "";
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch >= '0' && ch <= '9') digits += ch;
        }

        if (digits.Length == 0)
        {
            // Already something like "chapter1"? If no digits, keep as-is (but avoid empty)
            return string.IsNullOrEmpty(s) ? "chapter1" : s;
        }

        // Remove leading zeros
        int chapterIndex;
        if (!int.TryParse(digits, out chapterIndex)) chapterIndex = 1;
        chapterIndex = Mathf.Max(1, chapterIndex);
        return "chapter" + chapterIndex;
    }
}
