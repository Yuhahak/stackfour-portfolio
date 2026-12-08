using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// 스테이지 클리어 조건 타입.
/// 공통 게임오버: 무브 소진(클리어 미달), 타이머 줄 추가로 보드 최대 줄(7) 초과 불가.
/// 보너스 목표(<see cref="LevelData.bonusObjectives"/>)는 모든 타입에서 선택(없어도 됨).
/// </summary>
public enum ClearConditionType
{
    /// <summary>조건 없음 (테스트) — 클리어 없음</summary>
    None = 0,

    /// <summary>
    /// 1) 전부 제거: 초기 블록(보드·손·대기 줄)이 0개가 되면 클리어.
    /// 매칭으로 전부 지우거나, 더 매칭할 수 없을 때(막힘) 정산으로 나머지 제거 후 클리어.
    /// 막힘 정산은 이 타입만 사용.
    /// </summary>
    ClearAllBlocks = 1,

    /// <summary>
    /// 2) 특정 색 N개 제거: 매칭으로 해당 색을 clearTargetCount개 이상 깨면 클리어(누적).
    /// 다른 색·블록이 남아 있어도 됨. 막힘 정산 없음.
    /// </summary>
    ClearColorCount = 2,

    /// <summary>
    /// 3) 특정 특수 블록 N개 파괴: clearSpecialBlockId 블록을 clearTargetCount개 이상 제거(누적) 시 클리어.
    /// 파괴 불가 특수 블록은 카운트되지 않음. 막힘 정산 없음.
    /// </summary>
    ClearSpecialBlockCount = 3,
}

/// <summary>
/// 스테이지별 클리어 조건 설정 (인스펙터/데이터용)
/// </summary>
[Serializable]
public class ClearConditionConfig
{
    [Tooltip("클리어 조건 타입")]
    public ClearConditionType clearType = ClearConditionType.ClearAllBlocks;
}

/// <summary>
/// 게임 상태
/// </summary>
public enum GameState
{
    Playing,
    GameClear,
    GameOver,
}

/// <summary>
/// 게임 진행·클리어/실패 판정 담당.
/// 클리어 조건, 무빙 제한·오버플로 실패 처리.
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Config")]
    [SerializeField] private BlockVisualConfig blockVisualConfig;
    [SerializeField] private SpecialBlockConfig specialBlockConfig;
    [SerializeField] private ItemBlockConfig itemBlockConfig;
    public BlockVisualConfig BlockVisualConfig => blockVisualConfig;
    public SpecialBlockConfig SpecialBlockConfig => specialBlockConfig;
    public ItemBlockConfig ItemBlockConfig => itemBlockConfig;

    [Header("Stage")]
    [SerializeField] private ClearConditionConfig clearCondition = new ClearConditionConfig();

    [Header("보너스 목표 (선택, 에디터 테스트용 — JSON bonusObjectives 없을 때만)")]
    [Tooltip("인스펙터만으로 테스트할 때: 목표 일반 색 인덱스")]
    [SerializeField] private int editorBonusColorIndex;
    [Tooltip("목표 제거 개수 N. 0이면 보너스 없음")]
    [SerializeField] private int editorBonusTargetCount;
    [Tooltip("무빙(Place) 제한. 초과 시 실패.")]
    [SerializeField] private int moveLimit = 99;

    [Header("막힘 클리어 연출")]
    [Tooltip("안내 이미지·블록 제거 간격 등을 생략합니다.")]
    [SerializeField] private bool skipStuckClearPresentations;
    [Tooltip("클리어 직후(블록 제거 완료 직후) 막힘/완료 연출이 시작되기 전 대기(초). 타임스케일 무시. 스킵 연출 시 생략.")]
    [SerializeField] private float delayBeforeClearEndPresentation = 1f;

    [Header("결과 UI")]
    [Tooltip("게임오버/클리어 결과 팝업을 띄우기 전 대기(초). 타임스케일 무시.")]
    [SerializeField] private float delayBeforeResultPopup = 1f;

#if UNITY_EDITOR
    [Header("에디터 스테이지 테스트")]
    [Tooltip("ON이면 Play 시 인스펙터의 스테이지 번호로 강제 시작합니다.")]
    [SerializeField] private bool useDebugStageOverride;
    [Tooltip("1 = 1스테이지. (useDebugStageOverride가 켜져 있을 때만 적용)")]
    [SerializeField] private int debugStageNumber = 1;
#endif

    [Header("References")]
    [SerializeField] private GUI_Board gui_Board;
    [SerializeField] protected GUI_TopUI gui_TopUI;
    [SerializeField] private GUI_StuckGuide gui_StuckGuide;
    [Tooltip("게임 씬 결과 팝업. 비우면 씬에서 찾거나 gui_ResultPrefab으로 생성합니다.")]
    [SerializeField] private GUI_Result gui_Result;
    [Tooltip("gui_Result가 없을 때 Canvas 아래에 생성할 프리팹.")]
    [SerializeField] private GUI_Result gui_ResultPrefab;
    public GUI_TopUI TopUI => gui_TopUI;
    public GUI_StuckGuide StuckGuide => gui_StuckGuide;
    public Board Board => gui_Board != null ? gui_Board.BoardRef : null;

    /// <summary>마을 씬 복귀 직전 게임 씬 메모리(보드 풀 등)를 해제합니다.</summary>
    public void PrepareForHubLobbyTransition()
    {
        if (_applyStageInitRoutine != null)
        {
            StopCoroutine(_applyStageInitRoutine);
            _applyStageInitRoutine = null;
        }

        gui_Board?.ReleaseForSceneUnload();
    }

    private LevelData _currentLevelData;

    Coroutine _resultFlowCoroutine;
    Coroutine _applyStageInitRoutine;

    /// <summary>깔끔 클리어(보드에 블록 없음) 직후 클리어 연출 코루틴 실행 중.</summary>
    bool _cleanClearMoveBonusRoutineRunning;

    /// <summary>깔끔 클리어 + 잔여 무브 0: 매칭 완료 연출 후 GameClear 코루틴 실행 중.</summary>
    bool _cleanClearNoMovesRoutineRunning;

    /// <summary>현재 스테이지 로드에 사용된 레벨 데이터. initialGrid 등 참조용.</summary>
    public LevelData CurrentLevelData => _currentLevelData;

    // --- 상태 ---
    private GameState _state = GameState.Playing;
    public GameState State => _state;
    public bool IsPlaying => _state == GameState.Playing;

    // --- 무빙 / Place 카운트 ---
    private int _movesUsed;

    // --- 읽기 전용 노출 ---
    public int MovesUsed => _movesUsed;
    public int MoveLimit => moveLimit;
    public ClearConditionConfig ClearCondition => clearCondition;
    public ClearConditionType CurrentClearType => clearCondition.clearType;

    /// <summary>보너스 목표가 여러 개일 수 있음(클리어 조건 아님)</summary>
    public bool HasBonusObjectives => _bonusObjectives != null && _bonusObjectives.Length > 0;
    public int BonusObjectiveCount => _bonusObjectives != null ? _bonusObjectives.Length : 0;
    public BonusObjectiveData[] BonusObjectives => _bonusObjectives;

    // 기존 UI/코드 호환용: 0번 목표를 반환
    public bool HasBonusColorObjective => HasBonusObjectives;
    public int BonusColorIndex => HasBonusObjectives ? _bonusObjectives[0].colorIndex : 0;
    public int BonusTargetCount => HasBonusObjectives ? _bonusObjectives[0].targetCount : 0;
    public int BonusColorDestroyedCount => HasBonusObjectives ? _bonusObjectivesDestroyedCounts[0] : 0;
    public bool BonusRewardGranted => HasBonusObjectives && _bonusObjectivesRewardGranted[0];

    public int GetBonusObjectiveColorIndex(int objectiveIndex)
    {
        if (!HasBonusObjectives) return 0;
        if (objectiveIndex < 0 || objectiveIndex >= _bonusObjectives.Length) return 0;
        return _bonusObjectives[objectiveIndex].colorIndex;
    }

    public int GetBonusObjectiveTargetCount(int objectiveIndex)
    {
        if (!HasBonusObjectives) return 0;
        if (objectiveIndex < 0 || objectiveIndex >= _bonusObjectives.Length) return 0;
        return _bonusObjectives[objectiveIndex].targetCount;
    }

    public int GetBonusObjectiveDestroyedCount(int objectiveIndex)
    {
        if (!HasBonusObjectives) return 0;
        if (objectiveIndex < 0 || objectiveIndex >= _bonusObjectivesDestroyedCounts.Length) return 0;
        return _bonusObjectivesDestroyedCounts[objectiveIndex];
    }

    public int GetBonusObjectiveRemainingCount(int objectiveIndex)
    {
        int left = GetBonusObjectiveTargetCount(objectiveIndex) - GetBonusObjectiveDestroyedCount(objectiveIndex);
        return Mathf.Max(0, left);
    }

    public int ClearColorIndex => _clearColorIndex;
    public int ClearSpecialBlockId => _clearSpecialBlockId;

    /// <summary>클리어 UI용 남은 수. 타입별: 전부제거=남은 초기 블록, 2·3=남은 제거 목표.</summary>
    public int GetClearObjectiveRemainingCount()
    {
        switch (clearCondition.clearType)
        {
            case ClearConditionType.ClearAllBlocks:
                return GetRemainingBlockCountForClearAll();
            case ClearConditionType.ClearColorCount:
                return Mathf.Max(0, _clearTargetCount - _clearColorDestroyedCount);
            case ClearConditionType.ClearSpecialBlockCount:
                return Mathf.Max(0, _clearTargetCount - _clearSpecialDestroyedCount);
            default:
                return 0;
        }
    }

    public bool IsClearObjectiveComplete() => CheckClear();

    private BonusObjectiveData[] _bonusObjectives;
    private int[] _bonusObjectivesDestroyedCounts;
    private bool[] _bonusObjectivesRewardGranted;

    int _clearColorIndex;
    int _clearSpecialBlockId;
    int _clearTargetCount;
    int _clearColorDestroyedCount;
    int _clearSpecialDestroyedCount;

    public event Action<GameState> OnStateChanged;

    /// <summary>GUI_StuckGuide의 btn_SkipStuckGuide 클릭 시에만 설정됨. 인스펙터 스킵 옵션과 함께 연출 생략 여부를 만든다.</summary>
    private bool _skipStuckGuideFromButton;

    /// <summary>이번 스테이지 콤보(2연쇄+)로 누적된 기본 골드(클리어 시 마을 골드 배율 적용 후 일괄 지급).</summary>
    int _chainMatchComboMoneyPendingBase;

    /// <summary>매치 연쇄 콤보 1회당 누적할 기본 골드(실제 지급은 클리어 시).</summary>
    public void RegisterChainMatchComboEarned(int baseAmountPerCombo)
    {
        if (_state != GameState.Playing) return;
        int amount = Mathf.Max(0, baseAmountPerCombo);
        if (amount <= 0) return;
        _chainMatchComboMoneyPendingBase += amount;
    }

    /// <summary>스테이지 클리어 시 누적 콤보 골드를 마을 돈으로 지급.</summary>
    int ApplyPendingChainMatchComboGoldOnClear()
    {
        if (_chainMatchComboMoneyPendingBase <= 0)
            return 0;

        float goldMult = VillageAuxBuildingRuntime.ResolveGameRewardGoldMultiplier();
        int grantGold = Mathf.Max(0, Mathf.RoundToInt(_chainMatchComboMoneyPendingBase * goldMult));
        _chainMatchComboMoneyPendingBase = 0;
        if (grantGold <= 0)
            return 0;

        if (!VillageSaveRewardPatcher.TryAddMoneyToVillageSave(grantGold))
            VillageLobbyRewardCarry.AddPendingMoney(grantGold);

        return grantGold;
    }

    /// <summary>막힘 클리어 정산 연출 스킵. GUI_StuckGuide 스킵 버튼 OnClick에서만 호출.</summary>
    public void OnSkipStuckGuideButtonClicked() => _skipStuckGuideFromButton = true;

    /// <summary>인스펙터 옵션 또는 스킵 버튼 클릭 시 true.</summary>
    public bool ShouldSkipStuckClearPresentation() =>
        !_stuckGuidePreviewIgnoreSkip && (skipStuckClearPresentations || _skipStuckGuideFromButton);

    void TryPlayStuckMatchingCompleteSfx()
    {
        if (ShouldSkipStuckClearPresentation())
            return;
        if (AudioManager.Instance != null)
            AudioManager.Instance.PlaySFX(SFXType.StuckMatchingComplete);
    }

    /// <summary>F키 미리보기 중에는 스킵 옵션을 무시하고 연출만 재생.</summary>
    private bool _stuckGuidePreviewIgnoreSkip;

    /// <summary>
    /// 제거 연출이 끝난 직후(화면에서 사라지는 시점) 호출. 다음 단계(Clear+Gravity) 전에 발행.
    /// 사운드/이펙트 연동용. 애니팡 스타일 단계 분리.
    /// </summary>
    public event Action OnRemoveEffectCompleted;

    /// <summary>제거 연출 완료 시점 알림. GUI_Board에서 연출 종료 후 호출.</summary>
    public void NotifyRemoveEffectCompleted()
    {
        OnRemoveEffectCompleted?.Invoke();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private IEnumerator Start()
    {
        yield return null;

        if (TutorialProgress.ShouldEnterBlockFtueBeforeVillage())
        {
            var ftueConfig = TutorialDirector.Instance != null
                ? TutorialDirector.Instance.BlockFtueConfig
                : null;
            yield return BlockFtueLevelPreload.PreloadAsync(ftueConfig);
            yield break;
        }

        string chapter = GameLoadRequest.Chapter;
        int stageIndex = GameLoadRequest.StageIndex;
#if UNITY_EDITOR
        if (useDebugStageOverride)
        {
            stageIndex = Mathf.Max(0, debugStageNumber - 1);
            GameLoadRequest.Set(chapter, stageIndex);
        }
#endif
        yield return LevelLoader.EnsureChapterIndexCachedAsync(chapter);
        yield return LevelLoader.LoadStageIntoCacheAsync(chapter, stageIndex);
        LevelData level = LevelLoader.LoadStage(chapter, stageIndex);
        if (level != null)
            StartStage(level);
        else
            Debug.LogError($"[GameManager] Chapter/Stage load failed. {chapter} stageIndex {stageIndex}. Check StreamingAssets/Levels/{chapter}.json");
    }

#if UNITY_EDITOR
    /// <summary>인스펙터 버튼 — Play 중 다른 스테이지로 즉시 전환.</summary>
    public void PlayDebugStage()
    {
        LoadAndStartStageByNumber(GameLoadRequest.Chapter, debugStageNumber, reloadChapterJson: true);
    }
#endif

    /// <summary>
    /// 스테이지 시작 시 호출. 보드 초기화 후 게임 시작할 때.
    /// </summary>
    public void StartStage(ClearConditionConfig condition = null, int limit = -1)
    {
        _currentLevelData = null;
        if (condition != null)
            clearCondition = condition;
        if (limit >= 0)
            moveLimit = limit;
        ApplyStageInit();
    }

    /// <summary>
    /// 챕터·스테이지 인덱스(0-based)로 JSON을 읽어 즉시 해당 스테이지를 시작합니다. (에디터/디버그용)
    /// </summary>
    public bool LoadAndStartStage(string chapter, int stageIndex, bool reloadChapterJson = false)
    {
        if (reloadChapterJson)
            LevelLoader.InvalidateChapterCache(chapter);

        GameLoadRequest.Set(chapter, stageIndex);
        LevelData level = LevelLoader.LoadStage(chapter, stageIndex);
        if (level == null)
        {
            Debug.LogError(
                $"[GameManager] LoadAndStartStage failed: {chapter} index {stageIndex}. Check StreamingAssets/Levels/{chapter}.json");
            return false;
        }

        StartStage(level);
        return true;
    }

    /// <summary>
    /// 표시용 스테이지 번호(1-based)로 시작. <see cref="LoadAndStartStage"/>.
    /// </summary>
    public bool LoadAndStartStageByNumber(string chapter, int displayStageNumber, bool reloadChapterJson = false)
    {
        int index = Mathf.Max(0, displayStageNumber - 1);
        return LoadAndStartStage(chapter, index, reloadChapterJson);
    }

    /// <summary>
    /// JSON 레벨 데이터로 스테이지 시작. (오버로드)
    /// </summary>
    public void StartStage(LevelData data)
    {
        if (data == null)
        {
            _currentLevelData = null;
            StartStage();
            return;
        }

        _currentLevelData = data;
        int stageNum = data.stage > 0 ? data.stage : 1;
        Board.SetActiveColorCount(LevelProgressionDesign.GetPaletteColorCount(stageNum));
        Board.SetActiveColumnCount(LevelProgressionDesign.GetBoardColumnCount(stageNum));
        ApplyClearConditionFromLevelData(data);
        moveLimit = data.moveLimit;
        LoadBonusObjectiveFromLevelData(data);
        ApplyStageInit();
    }

    void ApplyClearConditionFromLevelData(LevelData data)
    {
        _clearColorDestroyedCount = 0;
        _clearSpecialDestroyedCount = 0;
        _clearColorIndex = 0;
        _clearSpecialBlockId = Board.FirstSpecialBlockId + 1;
        _clearTargetCount = 0;

        if (data == null)
        {
            clearCondition.clearType = ClearConditionType.ClearAllBlocks;
            return;
        }

        int raw = data.clearType;
        if (raw == 5)
            raw = (int)ClearConditionType.ClearAllBlocks;

        var type = (ClearConditionType)raw;
        if (!Enum.IsDefined(typeof(ClearConditionType), type) || type == ClearConditionType.None)
            type = ClearConditionType.ClearAllBlocks;

        clearCondition.clearType = type;
        _clearColorIndex = Mathf.Clamp(data.clearColorIndex, 0, Board.ActiveColorCount - 1);
        _clearSpecialBlockId = data.clearSpecialBlockId >= Board.FirstSpecialBlockId && data.clearSpecialBlockId < Board.FirstItemBlockId
            ? data.clearSpecialBlockId
            : Board.FirstSpecialBlockId + 1;
        _clearTargetCount = Mathf.Max(0, data.clearTargetCount);

        if (type == ClearConditionType.ClearColorCount && _clearTargetCount <= 0)
            clearCondition.clearType = ClearConditionType.ClearAllBlocks;
        if (type == ClearConditionType.ClearSpecialBlockCount && _clearTargetCount <= 0)
            clearCondition.clearType = ClearConditionType.ClearAllBlocks;
    }

    private void ApplyStageInit()
    {
        _state = GameState.Playing;
        _movesUsed = moveLimit;
        _clearColorDestroyedCount = 0;
        _clearSpecialDestroyedCount = 0;
        if (_currentLevelData == null)
            LoadBonusObjectiveFromEditorDefaults();
        if (_bonusObjectivesDestroyedCounts != null)
        {
            for (int i = 0; i < _bonusObjectivesDestroyedCounts.Length; i++)
                _bonusObjectivesDestroyedCounts[i] = 0;
        }
        if (_bonusObjectivesRewardGranted != null)
        {
            for (int i = 0; i < _bonusObjectivesRewardGranted.Length; i++)
                _bonusObjectivesRewardGranted[i] = false;
        }
        _skipStuckGuideFromButton = false;
        _chainMatchComboMoneyPendingBase = 0;
        OnStateChanged?.Invoke(_state);

        if (_applyStageInitRoutine != null)
            StopCoroutine(_applyStageInitRoutine);
        _applyStageInitRoutine = StartCoroutine(CoApplyStageInitBoard());
    }

    IEnumerator CoApplyStageInitBoard()
    {
        if (gui_Board != null)
            gui_Board.SetRowRefillIntervalSec(
                LevelProgressionDesign.ResolveRowRefillIntervalSec(_currentLevelData));

        // 로비→게임 전환 직후 미사용 에셋(텍스처 등) 해제 후 보드 생성.
        yield return Resources.UnloadUnusedAssets();

        if (gui_Board != null)
            gui_Board.Create_Board();
        if (gui_TopUI != null)
            gui_TopUI.Init_TopUI();

        if (LoadingScreen.ShouldDeferGameBgm)
            LoadingScreen.RequestGameBgmAfterReveal();
        else if (AudioManager.Instance != null)
            AudioManager.Instance.PlayBGM(BGMType.Game);

        if (BlockFtueRuntime.IsActive)
        {
            if (BlockFtueRuntime.CurrentModeRoundIndex >= 0)
                TutorialGate.RaiseIfRunning(
                    TutorialEventIds.GameStageStarted, BlockFtueRuntime.CurrentModeRoundIndex);
        }
        else
            TutorialGate.RaiseIfRunning(TutorialEventIds.GameStageStarted);

        _applyStageInitRoutine = null;
    }

    void ClearBonusObjective()
    {
        _bonusObjectives = null;
        _bonusObjectivesDestroyedCounts = null;
        _bonusObjectivesRewardGranted = null;
    }

    void LoadBonusObjectiveFromLevelData(LevelData data)
    {
        if (data == null)
        {
            ClearBonusObjective();
            return;
        }

        if (data.bonusObjectives == null || data.bonusObjectives.Length == 0)
        {
            ClearBonusObjective();
            return;
        }

        var list = new System.Collections.Generic.List<BonusObjectiveData>();
        for (int i = 0; i < data.bonusObjectives.Length; i++)
        {
            var obj = data.bonusObjectives[i];
            if (obj == null) continue;
            if (obj.targetCount <= 0) continue;
            if (obj.colorIndex < 0 || obj.colorIndex >= Board.ActiveColorCount) continue;
            list.Add(obj);
        }

        if (list.Count == 0)
        {
            ClearBonusObjective();
            return;
        }

        _bonusObjectives = list.ToArray();
        _bonusObjectivesDestroyedCounts = new int[_bonusObjectives.Length];
        _bonusObjectivesRewardGranted = new bool[_bonusObjectives.Length];
    }

    void LoadBonusObjectiveFromEditorDefaults()
    {
        if (editorBonusTargetCount <= 0)
        {
            ClearBonusObjective();
            return;
        }
        if (editorBonusColorIndex < 0 || editorBonusColorIndex >= Board.ColorCount)
        {
            ClearBonusObjective();
            return;
        }

        _bonusObjectives = new BonusObjectiveData[]
        {
            new BonusObjectiveData
            {
                colorIndex = editorBonusColorIndex,
                targetCount = editorBonusTargetCount
            }
        };
        _bonusObjectivesDestroyedCounts = new int[_bonusObjectives.Length];
        _bonusObjectivesRewardGranted = new bool[_bonusObjectives.Length];
    }

    void TryGrantBonusReward()
    {
        if (!HasBonusObjectives) return;
        if (_bonusObjectivesRewardGranted == null || _bonusObjectivesDestroyedCounts == null) return;

        for (int i = 0; i < _bonusObjectives.Length; i++)
        {
            if (_bonusObjectivesRewardGranted[i]) continue;
            int need = _bonusObjectives[i].targetCount;
            if (_bonusObjectivesDestroyedCounts[i] < need) continue;

            _bonusObjectivesRewardGranted[i] = true;
        }
    }

    /// <summary>보너스 목표가 있고, 모든 목표의 남은 개수가 0 이하일 때 true.</summary>
    public bool AreAllBonusObjectivesComplete()
    {
        if (!HasBonusObjectives) return false;
        int n = BonusObjectiveCount;
        for (int i = 0; i < n; i++)
        {
            if (GetBonusObjectiveRemainingCount(i) > 0)
                return false;
        }
        return true;
    }

    /// <summary>직전 클리어 결과창에 표시할 보석(이번 판에 실제 지급된 합계). 지급은 SetState 클리어 시 한 번에 처리.</summary>
    public int LastResultGemRewardTotal { get; private set; }

    /// <summary>이번 클리어에서 지급된 보석 마일스톤 보상(결과 UI용, <see cref="LastResultGemRewardTotal"/>과 동일).</summary>
    public int LastResultBonusGemGranted { get; private set; }

    /// <summary>
    /// 매칭으로 블록이 제거된 뒤 호출. 클리어 여부 검사.
    /// </summary>
    public void ReportClearedBlocks(int totalCleared, int[] clearedPerColor = null, System.Collections.Generic.Dictionary<int, int> specialDestroyedById = null)
    {
        if (_state != GameState.Playing) return;

        AccumulateBonusProgressFromClear(clearedPerColor);
        AccumulateClearProgressFromClear(clearedPerColor, specialDestroyedById);
        gui_TopUI?.Update_MissionProgressUI();

        if (!CheckClear())
        {
            TryGameOverOnMoveExhausted();
            return;
        }

        // 막힘 루틴(TryEvaluateStuckEndGameRoutine)은 '남은 블록이 있을 때'만 타므로,
        // 매칭으로 보드를 비운 깔끔 클리어 + 잔여 무브가 있으면 여기서 무브 보너스 연출 후 클리어 처리.
        if (_movesUsed > 0)
        {
            if (_cleanClearMoveBonusRoutineRunning)
                return;
            StartCoroutine(CoFinishClearWithRemainingMovesAfterCleanBoard());
            return;
        }

        if (_cleanClearNoMovesRoutineRunning)
            return;
        StartCoroutine(CoFinishClearAfterCleanBoardNoMovesLeft());
    }

    /// <summary>보드에 블록이 이미 없는 상태에서 클리어: 매칭 완료 안내 후 GameClear(잔여 무브는 점수화하지 않음).</summary>
    IEnumerator CoFinishClearWithRemainingMovesAfterCleanBoard()
    {
        _cleanClearMoveBonusRoutineRunning = true;
        try
        {
            gui_StuckGuide?.SetStuckGuidePanelActive(true);
            TryPlayStuckMatchingCompleteSfx();
            if (!ShouldSkipStuckClearPresentation() && delayBeforeClearEndPresentation > 0f)
                yield return new WaitForSecondsRealtime(delayBeforeClearEndPresentation);
            if (gui_StuckGuide != null && !ShouldSkipStuckClearPresentation())
                yield return gui_StuckGuide.PlayStuckClearIntroSequence(false);
            else
                gui_StuckGuide?.HideStuckGuideImages();

            _skipStuckGuideFromButton = false;
            gui_StuckGuide?.HideStuckGuide();
            SetState(GameState.GameClear);
        }
        finally
        {
            _cleanClearMoveBonusRoutineRunning = false;
        }
    }

    /// <summary>보드 비움 + 잔여 무브 0: 매칭 완료 안내만 한 뒤 GameClear.</summary>
    IEnumerator CoFinishClearAfterCleanBoardNoMovesLeft()
    {
        _cleanClearNoMovesRoutineRunning = true;
        try
        {
            gui_StuckGuide?.SetStuckGuidePanelActive(true);
            TryPlayStuckMatchingCompleteSfx();
            if (!ShouldSkipStuckClearPresentation() && delayBeforeClearEndPresentation > 0f)
                yield return new WaitForSecondsRealtime(delayBeforeClearEndPresentation);
            if (gui_StuckGuide != null && !ShouldSkipStuckClearPresentation())
                yield return gui_StuckGuide.PlayStuckClearIntroSequence(false);
            else
                gui_StuckGuide?.HideStuckGuideImages();

            _skipStuckGuideFromButton = false;
            gui_StuckGuide?.HideStuckGuide();
            SetState(GameState.GameClear);
        }
        finally
        {
            _cleanClearNoMovesRoutineRunning = false;
        }
    }

    void AccumulateBonusProgressFromClear(int[] clearedPerColor)
    {
        if (!HasBonusObjectives || clearedPerColor == null) return;
        if (_bonusObjectivesDestroyedCounts == null) return;

        for (int i = 0; i < _bonusObjectives.Length; i++)
        {
            int colorIdx = _bonusObjectives[i].colorIndex;
            if (colorIdx < 0 || colorIdx >= clearedPerColor.Length) continue;
            _bonusObjectivesDestroyedCounts[i] += clearedPerColor[colorIdx];
        }

        TryGrantBonusReward();
    }

    void AccumulateClearProgressFromClear(int[] clearedPerColor, System.Collections.Generic.Dictionary<int, int> specialDestroyedById)
    {
        if (clearCondition.clearType == ClearConditionType.ClearColorCount && clearedPerColor != null)
        {
            if (_clearColorIndex >= 0 && _clearColorIndex < clearedPerColor.Length)
                _clearColorDestroyedCount += clearedPerColor[_clearColorIndex];
        }

        if (clearCondition.clearType == ClearConditionType.ClearSpecialBlockCount && specialDestroyedById != null)
        {
            if (specialDestroyedById.TryGetValue(_clearSpecialBlockId, out int n))
                _clearSpecialDestroyedCount += n;
        }
    }

    /// <summary>
    /// Place 1회 시 호출. 무브 소모.
    /// </summary>
    public void OnMoveUsed()
    {
        if (_state != GameState.Playing) return;

        if (_movesUsed > 0)
            _movesUsed--;

        if (gui_TopUI != null)
            gui_TopUI.Update_MoveCount();

        // 무브 0 → 게임오버는 ReportClearedBlocks 이후에 판정한다.
        // (마지막 무브로 보드를 비우는 경우 클리어가 우선되어야 함)
    }

    /// <summary>막힘 클리어 연출 중 무브 1칸 차감(잔여 무브).</summary>
    public void ApplyStuckSettlementMoveTick()
    {
        if (_state != GameState.Playing) return;
        if (_movesUsed > 0)
            _movesUsed--;
        gui_TopUI?.Update_MoveCount();
    }

    /// <summary>
    /// JSON 스테이지 줄이 모두 소진된 뒤, 4매칭으로 더 진행할 수 없고 초기 블록이 남아 있을 때:
    /// 승리 시 블록마다 제거 파티클 + 무브 1칸씩 차감 연출 후 클리어. 패배 시 즉시 게임오버.
    /// </summary>
    public IEnumerator TryEvaluateStuckEndGameRoutine()
    {
        if (_state != GameState.Playing) yield break;
        if (clearCondition.clearType != ClearConditionType.ClearAllBlocks) yield break;
        if (gui_Board == null || gui_Board.BoardRef == null) yield break;

        Board board = gui_Board.BoardRef;
        if (board.PendingStageRowsCount > 0) yield break;
        if (board.IsHolding) yield break;

        int remaining = board.CountInitialBlocksRemainingIncludingHeld();
        if (remaining <= 0) yield break;
        if (!board.HasNoPossibleMatch(SpecialBlockConfig)) yield break;

        if (_movesUsed < remaining)
        {
            _skipStuckGuideFromButton = false;
            SetState(GameState.GameOver);
            yield break;
        }

        gui_StuckGuide?.SetStuckGuidePanelActive(true);
        TryPlayStuckMatchingCompleteSfx();

        if (!ShouldSkipStuckClearPresentation() && delayBeforeClearEndPresentation > 0f)
            yield return new WaitForSecondsRealtime(delayBeforeClearEndPresentation);

        if (gui_StuckGuide != null && !ShouldSkipStuckClearPresentation())
            yield return gui_StuckGuide.PlayStuckClearIntroSequence(remaining > 0);
        else
            gui_StuckGuide?.HideStuckGuideImages();

        yield return gui_Board.RunStuckWinSettlementCoroutine(remaining);
        if (_state != GameState.Playing)
        {
            gui_StuckGuide?.HideStuckGuide();
            yield break;
        }

        _skipStuckGuideFromButton = false;
        gui_StuckGuide?.HideStuckGuide();
        SetState(GameState.GameClear);
    }

    /// <summary>공통 게임오버 1: 무브 소진 + 클리어 미달성.</summary>
    public void TryGameOverOnMoveExhausted()
    {
        if (_state != GameState.Playing) return;
        if (_movesUsed <= 0 && !CheckClear())
            SetState(GameState.GameOver);
    }

    /// <summary>공통 게임오버 2: 타이머 줄 추가 시 보드가 가득 차 한 줄 더 못 밀 때(맨 아래 막힘).</summary>
    public void TryGameOverOnBoardRowOverflow()
    {
        if (_state != GameState.Playing) return;
        SetState(GameState.GameOver);
    }

    private bool CheckClear()
    {
        switch (clearCondition.clearType)
        {
            case ClearConditionType.None:
                return false;
            case ClearConditionType.ClearAllBlocks:
                return GetRemainingBlockCountForClearAll() <= 0;
            case ClearConditionType.ClearColorCount:
                return _clearTargetCount > 0 && _clearColorDestroyedCount >= _clearTargetCount;
            case ClearConditionType.ClearSpecialBlockCount:
                return _clearTargetCount > 0 && _clearSpecialDestroyedCount >= _clearTargetCount;
            default:
                return false;
        }
    }

    int GetRemainingBlockCountForClearAll()
    {
        if (gui_Board == null || gui_Board.BoardRef == null) return int.MaxValue;
        return gui_Board.BoardRef.CountInitialBlocksRemainingIncludingHeld();
    }

    private void SetState(GameState newState)
    {
        if (_state == newState) return;
        _state = newState;

        // 결과창은 로비에서 띄우도록 변경: 게임씬에서는 팝업을 열지 않는다.
        // 대신 결과 데이터를 캐리하고 로비로 자동 이동한다.
        if (newState == GameState.GameClear)
        {
            if (BlockFtueRuntime.IsActive && BlockFtueRuntime.CurrentModeRoundIndex >= 0)
                TutorialGate.RaiseIfRunning(
                    TutorialEventIds.GameStageCleared, BlockFtueRuntime.CurrentModeRoundIndex);
            else
                TutorialGate.RaiseIfRunning(TutorialEventIds.GameStageCleared);

            if (!BlockFtueRuntime.ShouldSkipStageProgressSave)
            {
                PlayerProgress.RecordStageClearedAndSave(GameLoadRequest.Chapter, GameLoadRequest.StageIndex);
                PlayerProgress.IncrementLifeStageClearsAndSave();
                PlayerProgress.IncrementDreamPassStageClearsAndSave();

                var villageGrant = VillageFarmRewardBridge.ApplyRewardsOnStageClear(
                    GameLoadRequest.Chapter, GameLoadRequest.StageIndex);
                int chainComboGoldGranted = ApplyPendingChainMatchComboGoldOnClear();

                LastResultGemRewardTotal = villageGrant.gemsGranted;
                LastResultBonusGemGranted = villageGrant.gemsGranted;

                PlayerProgress.SetProgressAndSave(GameLoadRequest.Chapter, GameLoadRequest.StageIndex + 1);

                StackFourGameDataSyncManager.Instance?.RequestPromptCloudSync();

                LobbyStageResultCarry.SetPending(new LobbyStageResultCarry.Data
                {
                    isClear = true,
                    chapter = GameLoadRequest.Chapter,
                    stageIndex = GameLoadRequest.StageIndex,
                    bonusGemGranted = villageGrant.gemsGranted,
                    totalGemGranted = villageGrant.gemsGranted,
                    moneyGranted = villageGrant.moneyGranted + chainComboGoldGranted,
                    dreamShardGranted = villageGrant.dreamShardGranted,
                });
            }
            else
            {
                LastResultGemRewardTotal = 0;
                LastResultBonusGemGranted = 0;
            }
        }
        else if (newState == GameState.GameOver)
        {
            _chainMatchComboMoneyPendingBase = 0;
            LastResultGemRewardTotal = 0;
            LastResultBonusGemGranted = 0;

            if (!BlockFtueRuntime.ShouldSkipStageProgressSave)
            {
                LobbyStageResultCarry.SetPending(new LobbyStageResultCarry.Data
                {
                    isClear = false,
                    chapter = GameLoadRequest.Chapter,
                    stageIndex = GameLoadRequest.StageIndex,
                    bonusGemGranted = 0,
                    totalGemGranted = 0,
                    moneyGranted = 0,
                    dreamShardGranted = 0,
                });
            }
        }

        if (newState == GameState.GameOver || newState == GameState.GameClear)
        {
            if (!BlockFtueRuntime.ShouldSkipLobbyReturn)
                StackFourPromotionCoordinator.TryGrantAfterStageSession();

            if (BlockFtueRuntime.IsActive && newState == GameState.GameOver)
            {
                if (_resultFlowCoroutine != null)
                    StopCoroutine(_resultFlowCoroutine);

                bool advanceTutorial = TutorialDirector.Instance != null &&
                                       TutorialDirector.Instance.TryAdvanceBlockFtuePlayRoundOnGameOver();

                if (!advanceTutorial)
                    _resultFlowCoroutine = StartCoroutine(CoRetryBlockFtueRoundAfterGameOver());
            }
            else if (!BlockFtueRuntime.ShouldSkipLobbyReturn)
            {
                if (_resultFlowCoroutine != null)
                    StopCoroutine(_resultFlowCoroutine);
                _resultFlowCoroutine = StartCoroutine(CoShowResultAfterEnd());
            }
        }

        OnStateChanged?.Invoke(_state);
    }

    /// <summary>클리어/게임오버 후 로비로 나가지 않고 게임 씬에서 결과 UI를 엽니다.</summary>
    IEnumerator CoShowResultAfterEnd()
    {
        float wait = Mathf.Max(0f, delayBeforeResultPopup);
        if (wait > 0f)
            yield return new WaitForSecondsRealtime(wait);

        if (_state != GameState.GameOver && _state != GameState.GameClear)
            yield break;

        var resultUi = ResolveResultUi();
        if (resultUi == null)
        {
            Debug.LogError("[GameManager] GUI_Result가 없어 결과 팝업을 표시할 수 없습니다.");
            _resultFlowCoroutine = null;
            yield break;
        }

        if (!resultUi.OpenFromPendingCarry())
            Debug.LogWarning("[GameManager] LobbyStageResultCarry 대기 결과가 없습니다.");

        _resultFlowCoroutine = null;
    }

    GUI_Result ResolveResultUi()
    {
        if (gui_Result != null)
            return gui_Result;

        gui_Result = FindFirstObjectByType<GUI_Result>(FindObjectsInactive.Include);
        if (gui_Result != null)
            return gui_Result;

        if (gui_ResultPrefab == null)
            return null;

        Transform parent = null;
        if (gui_TopUI != null)
            parent = gui_TopUI.GetComponentInParent<Canvas>()?.transform;
        if (parent == null)
            parent = FindFirstObjectByType<Canvas>()?.transform;

        gui_Result = parent != null
            ? Instantiate(gui_ResultPrefab, parent, false)
            : Instantiate(gui_ResultPrefab);
        gui_Result.name = "GUI_Result";
        return gui_Result;
    }

    IEnumerator CoRetryBlockFtueRoundAfterGameOver()
    {
        float wait = Mathf.Max(0f, delayBeforeResultPopup);
        if (wait > 0f)
            yield return new WaitForSecondsRealtime(wait);

        if (_state != GameState.GameOver)
            yield break;

        if (BlockFtueRuntime.CurrentModeRoundIndex >= 0)
            BlockFtueRuntime.RequestLoadModeRound(BlockFtueRuntime.CurrentModeRoundIndex);
        else
            BlockFtueRuntime.RequestLoadIntroStage();
        _resultFlowCoroutine = null;
    }
}
