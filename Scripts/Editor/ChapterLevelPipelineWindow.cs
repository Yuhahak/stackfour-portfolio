using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 챕터 레벨 제작 통합 창 — 맵 생성·메타 규칙·JSON 정리를 한 곳에서.
/// </summary>
public class ChapterLevelPipelineWindow : EditorWindow
{
    const string LevelsFolder = "Levels";

    string _chapterFileName = "chapter1";
    int _applyFromStage = 1;
    int _applyToStage = 99999;
    bool _regenerateGrids;
    int _randomSeed = 12345;

    [MenuItem("Tools/StackFour/Chapter Level Pipeline")]
    public static void Open()
    {
        var w = GetWindow<ChapterLevelPipelineWindow>("Chapter Level Pipeline");
        w.minSize = new Vector2(480f, 420f);
    }

    /// <summary>메뉴 리다이렉트용. 맵 재생성 없이 JSON 정리 + 규칙만 적용.</summary>
    public static void QuickApply(string chapterFileName, bool regenerateGrids, int fromStage = 1, int toStage = 99999, int seed = 12345)
    {
        var w = GetWindow<ChapterLevelPipelineWindow>("Chapter Level Pipeline");
        w._chapterFileName = chapterFileName;
        w._applyFromStage = fromStage;
        w._applyToStage = toStage;
        w._regenerateGrids = regenerateGrids;
        w._randomSeed = seed;
        w.RunPipeline();
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("Chapter Level Pipeline", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(ChapterLevelRules.SchemaSummary, MessageType.None);

        EditorGUILayout.Space(6f);
        _chapterFileName = EditorGUILayout.TextField("Chapter JSON", _chapterFileName);

        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("적용 스테이지 범위 (1-based)", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            _applyFromStage = EditorGUILayout.IntField("From", _applyFromStage);
            _applyToStage = EditorGUILayout.IntField("To", _applyToStage);
        }

        EditorGUILayout.Space(8f);
        _regenerateGrids = EditorGUILayout.ToggleLeft("initialGrid도 자동 재생성 (500+ 7열 맵 포함, 끄면 6→7열 확장·채움만)", _regenerateGrids);
        if (_regenerateGrids)
            _randomSeed = EditorGUILayout.IntField("Random Seed", _randomSeed);

        EditorGUILayout.Space(10f);
        if (GUILayout.Button("▶ 통합 적용 (정리 + 규칙 + 선택 시 맵 생성)", GUILayout.Height(36f)))
            RunPipeline();

        EditorGUILayout.Space(4f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Level Editor (손편집)"))
                LevelEditorWindow.Open();
            if (GUILayout.Button("Levels 폴더"))
                EditorUtility.RevealInFinder(Path.Combine(Application.streamingAssetsPath, LevelsFolder));
        }

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("구간 미리보기", EditorStyles.miniBoldLabel);
        int[] preview = { 1, 10, 11, 20, 21, 30, 31, 50, 100, 101, 150, 201, 250 };
        for (int i = 0; i < preview.Length; i++)
            EditorGUILayout.LabelField(ChapterLevelRules.DescribeStageRules(preview[i]), EditorStyles.miniLabel);
    }

    public void RunPipeline()
    {
        string path = Path.Combine(Application.streamingAssetsPath, LevelsFolder, _chapterFileName.Trim() + ".json");
        if (!File.Exists(path))
        {
            EditorUtility.DisplayDialog("오류", $"파일 없음:\n{path}", "확인");
            return;
        }

        string json = File.ReadAllText(path);
        ChapterData chapter = JsonUtility.FromJson<ChapterData>(json);
        if (chapter?.stages == null || chapter.stages.Length == 0)
        {
            EditorUtility.DisplayDialog("오류", "stages 없음", "확인");
            return;
        }

        if (_regenerateGrids)
            StageGridAutoGeneratorWindow.RegenerateGridsForChapter(chapter, _randomSeed);

        int from = Mathf.Max(1, _applyFromStage);
        int to = Mathf.Max(from, _applyToStage);
        int count = 0;

        for (int i = 0; i < chapter.stages.Length; i++)
        {
            int stageNum = chapter.stages[i] != null && chapter.stages[i].stage > 0 ? chapter.stages[i].stage : i + 1;
            if (stageNum < from || stageNum > to) continue;

            chapter.stages[i] = ChapterLevelRules.SanitizeAndApplyStageMeta(chapter.stages[i], i);
            count++;
        }

        File.WriteAllText(path, JsonUtility.ToJson(chapter, true));
        LevelLoader.InvalidateChapterCache();

        string splitMsg = string.Empty;
        if (ChapterLevelSplitExporter.ExportChapter(path, _chapterFileName.Trim(), removeMonolith: false, out splitMsg))
            splitMsg = "\n\n[스테이지 분할]\n" + splitMsg;

        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog("완료",
            $"통합 적용 {count} stages (S{from}~S{to})\n" +
            (_regenerateGrids ? "· initialGrid 재생성\n" : "") +
            "· JSON 스키마 정리\n· clearType/보너스/move 규칙\n\n" + path + splitMsg,
            "확인");
    }
}
