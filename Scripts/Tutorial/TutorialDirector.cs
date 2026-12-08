using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 튜토리얼 Beat 재생·입력 게이트. 완료/스킵만 세이브하며 중간 이어하기는 하지 않습니다.
/// DontDestroyOnLoad 싱글톤.
/// </summary>
[DisallowMultipleComponent]
public class TutorialDirector : MonoBehaviour
{
    public static TutorialDirector Instance { get; private set; }

    /// <summary>시퀀스가 재생 중이거나 행동 대기 중일 때 true.</summary>
    public static bool IsRunning =>
        Instance != null &&
        (Instance._running || Instance.IsWaitingForPlayerAction);

    [Header("시퀀스 (인스펙터 할당)")]
    [Tooltip("마을 FTUE. Lobby 씬 TutorialDirector에 할당.")]
    [SerializeField] TutorialSequenceDef defaultSequence;

    [Tooltip("블록 3판 FTUE. Game 씬 TutorialDirector에 할당.")]
    [SerializeField] TutorialSequenceDef blockFtueSequence;

    [Tooltip("블록 FTUE 3판 LevelData. Game 씬 TutorialDirector에 할당.")]
    [SerializeField] TutorialBlockFtueConfig blockFtueConfig;

    [Header("프레젠테이션 (Hierarchy 배치 후 할당)")]
    [SerializeField] GUI_TutorialGuide guideReference;
    [SerializeField] GUI_TutorialOverlay overlayReference;

    [Header("씬")]
    [Tooltip("Lobby용 Director만 켜세요. Game 씬 Director는 끄세요.")]
    [SerializeField] bool persistAcrossScenes;

    [Header("디버그")]
    [SerializeField] bool autoStartDefaultOnFirstLaunch = false;

    public TutorialBlockFtueConfig BlockFtueConfig => blockFtueConfig;

    TutorialSequenceDef _activeSequence;
    int _beatIndex;
    bool _running;
    bool _waitingForAction;
    bool _actionInputUnlocked;
    Coroutine _beatRoutine;
    Coroutine _blockFtueStartupRoutine;
    /// <summary>블록 FTUE 직후 로비에서만 마을 FTUE를 자동 시작합니다(앱 재시작 시에는 블록부터).</summary>
    static bool _pendingVillageFtueAfterBlockFtue;
    GUI_TutorialGuide _guide;
    GUI_TutorialOverlay _overlay;

    public bool IsWaitingForPlayerAction => _waitingForAction;

    /// <summary>
    /// 블록 FTUE 자유 플레이 판에서 게임오버 시에도 클리어와 동일하게 다음 비트로 진행합니다.
    /// </summary>
    public bool TryAdvanceBlockFtuePlayRoundOnGameOver()
    {
        if (!_running || _activeSequence == null ||
            _activeSequence.sequenceId != TutorialSequenceBlockFtueBuilder.SequenceId)
            return false;

        if (!TryGetCurrentBeat(out var beat) || beat.beatId == null || !beat.beatId.EndsWith("_play"))
            return false;

        if (beat.completeEventId != TutorialEventIds.GameStageCleared)
            return false;

        int modeIndex = BlockFtueRuntime.CurrentModeRoundIndex;
        if (modeIndex < 0 &&
            !string.IsNullOrEmpty(beat.completeEventArg) &&
            int.TryParse(beat.completeEventArg, out int parsed))
            modeIndex = parsed;

        if (modeIndex < 0)
            return false;

        if (!EventMatches(beat.completeEventId, beat.completeEventArg,
                TutorialEventIds.GameStageCleared, modeIndex.ToString()))
            return false;

        TutorialEvents.Raise(TutorialEventIds.GameStageCleared, modeIndex);
        return true;
    }

    /// <summary>딤 튜토리얼·가이드 대기 중 줄 추가 타이머 등 게임 시간 진행을 멈출지.</summary>
    public static bool ShouldPauseGameRowRefillTimer =>
        Instance != null && Instance.IsTutorialBlockingGameTime();

    bool IsTutorialBlockingGameTime()
    {
        if (!_running)
            return false;

        if (_overlay != null && _overlay.IsDimActive)
            return !(IsWaitingForPlayerAction && IsFreePlayClearWaitBeat());

        return IsWaitingForPlayerAction && !IsFreePlayClearWaitBeat();
    }

    bool IsFreePlayClearWaitBeat()
    {
        if (!TryGetCurrentBeat(out var beat) || string.IsNullOrEmpty(beat.beatId))
            return false;
        return beat.beatId.EndsWith("_play");
    }

    /// <summary>
    /// <c>*_start_prod</c> Beat에서 생산 시작 직후 건물 패널·재료 UI를 닫을지 여부.
    /// </summary>
    public static bool ShouldCloseBuildingPanelOnProductionStart(int slotId)
    {
        if (Instance == null || !Instance._waitingForAction)
            return false;
        if (!Instance.TryGetCurrentBeat(out var beat))
            return false;
        if (string.IsNullOrEmpty(beat.beatId) || !beat.beatId.EndsWith("_start_prod"))
            return false;
        if (beat.completeEventId != TutorialEventIds.VillageProductionStarted)
            return false;
        if (string.IsNullOrEmpty(beat.completeEventArg))
            return true;
        return beat.completeEventArg == slotId.ToString();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        _pendingVillageFtueAfterBlockFtue = false;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            // Intro Bootstrap 스텁보다 씬에 설정된 Director(시퀀스·AutoStart) 우선
            if (defaultSequence != null || autoStartDefaultOnFirstLaunch)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }
            else
            {
                Destroy(gameObject);
                return;
            }
        }

        Instance = this;
        if (persistAcrossScenes)
            DontDestroyOnLoad(gameObject);

        TutorialEvents.OnRaised += OnTutorialEvent;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        TutorialEvents.OnRaised -= OnTutorialEvent;
        SceneManager.sceneLoaded -= OnSceneLoaded;

        UnbindGuide();

        if (Instance == this)
            Instance = null;
    }

    void Start()
    {
        TryBindPresentation();
        if (SceneManager.GetActiveScene().name == SceneNames.Game)
            TryStartBlockFtueIfNeeded();
        else
            TryStartDefaultSequenceIfNeeded();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        TryBindPresentation();
        TutorialEvents.Raise(TutorialEventIds.SceneLoaded, scene.name);

        if (scene.name == SceneNames.HubLobby)
            TryStartDefaultSequenceIfNeeded();
        else if (scene.name == SceneNames.Game)
            TryStartBlockFtueIfNeeded();
        else if (_running && _activeSequence != null)
            RestartBeatRoutine();
    }

    void TryStartBlockFtueIfNeeded()
    {
        if (_running || blockFtueSequence == null)
            return;
        if (string.IsNullOrEmpty(blockFtueSequence.sequenceId))
            return;
        if (!TutorialProgress.ShouldEnterBlockFtueBeforeVillage())
            return;

        if (blockFtueConfig == null)
        {
            Debug.LogError("[TutorialDirector] Block FTUE: Block Ftue Config를 인스펙터에 할당하세요.");
            return;
        }

        if (guideReference == null)
            Debug.LogError("[TutorialDirector] Block FTUE: Guide Reference를 인스펙터에 할당하세요.");

        if (_blockFtueStartupRoutine != null)
            StopCoroutine(_blockFtueStartupRoutine);
        _blockFtueStartupRoutine = StartCoroutine(CoStartBlockFtueWhenLevelsReady());
    }

    IEnumerator CoStartBlockFtueWhenLevelsReady()
    {
        const float timeoutSec = 30f;
        float waited = 0f;

        while (!BlockFtueLevelPreload.IsReady && !BlockFtueLevelPreload.HasFailed && waited < timeoutSec)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }

        if (BlockFtueLevelPreload.HasFailed || !BlockFtueLevelPreload.IsReady)
        {
            Debug.LogError(
                "[TutorialDirector] 블록 FTUE 스테이지 선로드 실패 또는 시간 초과. " +
                "StreamingAssets/Levels 및 Block Ftue Config를 확인하세요.");
            _blockFtueStartupRoutine = null;
            yield break;
        }

        if (_running)
        {
            _blockFtueStartupRoutine = null;
            yield break;
        }

        StartSequence(blockFtueSequence, 0, resetProgressOnStart: true);
        _blockFtueStartupRoutine = null;
    }

    /// <summary>에디터·Development Build: O키로 블록 FTUE 즉시 스킵(UI 스킵과 동일).</summary>
    public void TryDevSkipBlockFtue()
    {
        if (!TutorialProgress.ShouldEnterBlockFtueBeforeVillage())
            return;

        if (_activeSequence != null &&
            _activeSequence.sequenceId == TutorialSequenceBlockFtueBuilder.SequenceId &&
            _activeSequence.skippable &&
            (_running || _waitingForAction))
        {
            TutorialEvents.Raise(TutorialEventIds.TutorialSkipped);
            return;
        }

        if (!CanDevSkipBlockFtueInCurrentContext())
            return;

        FinishBlockFtueSkipImmediately();
    }

    bool CanDevSkipBlockFtueInCurrentContext()
    {
        if (BlockFtueRuntime.IsActive)
            return true;
        if (_blockFtueStartupRoutine != null)
            return true;
        return SceneManager.GetActiveScene().name == SceneNames.Game && blockFtueSequence != null;
    }

    void FinishBlockFtueSkipImmediately()
    {
        if (_blockFtueStartupRoutine != null)
        {
            StopCoroutine(_blockFtueStartupRoutine);
            _blockFtueStartupRoutine = null;
        }

        if (_beatRoutine != null)
        {
            StopCoroutine(_beatRoutine);
            _beatRoutine = null;
        }

        _running = false;
        _waitingForAction = false;
        _actionInputUnlocked = true;
        _activeSequence = null;

        if (_guide != null)
        {
            _guide.HideImmediate();
            _guide.ResetPortrait();
        }

        _overlay?.HideImmediate();

        TutorialProgress.CompleteSequence(TutorialSequenceBlockFtueBuilder.SequenceId);
        CompleteBlockFtueAndReturnToLobby();
    }

    /// <summary>
    /// 완료·스킵 전이면 처음 Beat부터 시작. 중간에 끊긴 레거시 세이브도 0부터 재시작합니다.
    /// </summary>
    void TryStartDefaultSequenceIfNeeded()
    {
        if (_running || defaultSequence == null)
            return;
        if (string.IsNullOrEmpty(defaultSequence.sequenceId))
            return;
        if (TutorialProgress.IsVillageFtueCompleted())
            return;

        if (guideReference == null)
            Debug.LogError("[TutorialDirector] 마을 FTUE: Guide Reference를 인스펙터에 할당하세요.");

        bool legacyInterrupted = TutorialProgress.HasLegacyInProgressSave;
        if (!_pendingVillageFtueAfterBlockFtue && !legacyInterrupted)
            return;

        _pendingVillageFtueAfterBlockFtue = false;

        StartSequence(defaultSequence, 0, resetProgressOnStart: false);
    }

    void TryBindPresentation()
    {
        TryBindGuide();
        TryBindOverlay();
    }

    void TryBindGuide()
    {
        if (guideReference != null)
            BindGuide(guideReference);
    }

    void TryBindOverlay()
    {
        _overlay = overlayReference;
    }

    void BindGuide(GUI_TutorialGuide guide)
    {
        if (guide == null || _guide == guide)
            return;

        UnbindGuide();
        _guide = guide;
        _guide.NextClicked += OnGuideNext;
        _guide.SkipClicked += OnGuideSkip;
    }

    void UnbindGuide()
    {
        if (_guide == null)
            return;
        _guide.NextClicked -= OnGuideNext;
        _guide.SkipClicked -= OnGuideSkip;
        _guide = null;
    }

    void OnGuideNext()
    {
        if (_waitingForAction)
            return;

        TutorialEvents.Raise(TutorialEventIds.TutorialNext);
    }

    void Update()
    {
        if (StackFourDeveloperSaveReset.IsHotkeyAllowed && Input.GetKeyDown(KeyCode.O))
            TryDevSkipBlockFtue();

        if (!ShouldAdvanceMissionGoalOnScreenTap())
            return;
        if (!TryGetPointerDownThisFrame())
            return;

        TutorialEvents.Raise(TutorialEventIds.TutorialNext);
    }

    static bool TryGetPointerDownThisFrame()
    {
        if (Input.touchCount > 0)
        {
            var touch = Input.GetTouch(0);
            if (touch.phase == TouchPhase.Began)
                return true;
        }

        return Input.GetMouseButtonDown(0);
    }

    bool ShouldAdvanceMissionGoalOnScreenTap()
    {
        if (!_waitingForAction || !_actionInputUnlocked)
            return false;
        if (!TryGetCurrentBeat(out var beat))
            return false;
        return beat.completeEventId == TutorialEventIds.TutorialNext &&
               beat.beatId != null &&
               beat.beatId.EndsWith("_goal");
    }

    void OnGuideSkip()
    {
        if (_activeSequence == null || !_activeSequence.skippable)
            return;

        TutorialEvents.Raise(TutorialEventIds.TutorialSkipped);
    }

    void OnTutorialEvent(TutorialEvents.TutorialEventArgs e)
    {
        if (!_running && !_waitingForAction)
            return;

        if (e.EventId == TutorialEventIds.TutorialSkipped)
        {
            CompleteWholeSequence();
            return;
        }

        if (!_waitingForAction)
            return;

        if (!TryGetCurrentBeat(out var beat))
            return;

        if (!EventMatches(beat.completeEventId, beat.completeEventArg, e.EventId, e.Arg))
            return;

        if (_activeSequence.sequenceId == TutorialSequenceBlockFtueBuilder.SequenceId &&
            beat.beatId == "block_add_row")
            BlockFtueRuntime.OnIntroColumnTutorialFinished();

        _waitingForAction = false;
        if (_guide != null)
            _guide.HideImmediate();
        _overlay?.HideImmediate();
    }

    /// <summary>새 시퀀스 시작(저장 포함).</summary>
    public void StartSequence(TutorialSequenceDef sequence, int startBeatIndex = 0, bool resetProgressOnStart = true)
    {
        if (sequence == null || sequence.BeatCount == 0)
        {
            Debug.LogWarning("[TutorialDirector] 빈 시퀀스입니다.");
            return;
        }

        if (startBeatIndex <= 0 && resetProgressOnStart)
            ResetGameProgressForTutorialStart();

        if (sequence.sequenceId == TutorialSequenceBlockFtueBuilder.SequenceId && startBeatIndex <= 0)
            BlockFtueRuntime.BeginSession();

        _activeSequence = sequence;
        _beatIndex = Mathf.Clamp(startBeatIndex, 0, sequence.BeatCount - 1);
        _running = true;
        _waitingForAction = false;

        RestartBeatRoutine();
    }

    void RestartBeatRoutine()
    {
        if (_beatRoutine != null)
            StopCoroutine(_beatRoutine);
        _beatRoutine = StartCoroutine(CoPlayCurrentBeat());
    }

    IEnumerator CoPlayCurrentBeat()
    {
        _waitingForAction = false;

        while (_activeSequence != null && _beatIndex < _activeSequence.BeatCount)
        {
            if (!TryGetCurrentBeat(out var beat))
            {
                _beatIndex++;
                continue;
            }

            if (!IsSceneReadyForBeat(beat))
            {
                yield return null;
                continue;
            }

            ApplyBeatEnterPresentation(beat);
            ApplyBlockFtueBeatOverrides(beat);

            if (_activeSequence.sequenceId == TutorialSequenceBlockFtueBuilder.SequenceId &&
                TryParseBlockFtueModeGoalBeatId(beat.beatId, out int goalMode) &&
                goalMode > 0)
                yield return null;

            bool hasDialogue = beat.dialogueLines != null && beat.dialogueLines.Length > 0;

            switch (beat.phase)
            {
                case TutorialBeatPhase.DialogueOnly:
                    if (hasDialogue)
                    {
                        yield return CoPlayDialogue(beat);
                        yield return CoWaitForEvent(TutorialEventIds.TutorialNext);
                    }
                    break;

                case TutorialBeatPhase.ActionOnly:
                    yield return CoEnterActionWait(beat);
                    yield return CoWaitUntilActionComplete();
                    break;

                case TutorialBeatPhase.DialogueThenAction:
                default:
                    if (hasDialogue)
                    {
                        yield return CoPlayDialogue(beat);
                        yield return CoWaitForEvent(TutorialEventIds.TutorialNext);
                    }

                    yield return CoEnterActionWait(beat);
                    yield return CoWaitUntilActionComplete();
                    break;
            }

            if (ShouldKeepMissionHighlightDuringDialogue(beat))
                _overlay?.HideImmediate();

            _beatIndex++;
            yield return null;
        }

        CompleteWholeSequence();
        _beatRoutine = null;
    }

    IEnumerator CoPlayDialogue(TutorialBeatDef beat)
    {
        TryBindGuide();
        if (_guide != null)
        {
            _guide.SetSkipVisible(_activeSequence != null && _activeSequence.skippable);
            if (ShouldKeepMissionHighlightDuringDialogue(beat))
                _overlay?.ShowHighlight(beat.highlightTargetId);
            else
                _overlay?.HideImmediate();
            _guide.ShowDialogue(beat.dialogueLines, beat.portraitId);
        }

        yield break;
    }

    IEnumerator CoEnterActionWait(TutorialBeatDef beat)
    {
        if (_guide != null)
        {
            if (beat.completeEventId == TutorialEventIds.TutorialNext &&
                beat.beatId != null &&
                beat.beatId.EndsWith("_goal"))
                _guide.HideImmediate();
            else if (beat.completeEventId == TutorialEventIds.TutorialNext)
            {
                _guide.SetSkipVisible(_activeSequence != null && _activeSequence.skippable);
                _guide.ShowDialogue(beat.dialogueLines ?? System.Array.Empty<string>(), beat.portraitId);
            }
            else
                _guide.HideImmediate();
        }

        _waitingForAction = true;
        _actionInputUnlocked = false;

        if (!string.IsNullOrEmpty(beat.highlightTargetId))
        {
            if (beat.sceneRequirement == TutorialSceneRequirement.Game)
                _overlay?.ShowHighlight(beat.highlightTargetId);
            else
            {
                _overlay?.ShowInputBlocker();
                yield return TutorialVillageCameraFocus.CoFocusOnHighlight(
                    beat.highlightTargetId, beat.completeEventArg);
                _overlay?.ShowHighlight(beat.highlightTargetId);
            }
        }
        else
            _overlay?.HideImmediate();

        _actionInputUnlocked = true;

        if (string.IsNullOrEmpty(beat.completeEventId))
        {
            Debug.LogWarning(
                $"[TutorialDirector] Beat `{beat.beatId}` 에 completeEventId 가 없습니다. 즉시 통과합니다.");
            _waitingForAction = false;
            _actionInputUnlocked = true;
        }

        yield break;
    }

    IEnumerator CoWaitUntilActionComplete()
    {
        while (_waitingForAction)
            yield return null;
    }

    IEnumerator CoWaitForEvent(string eventId)
    {
        bool done = false;
        void Handler(TutorialEvents.TutorialEventArgs e)
        {
            if (e.EventId == eventId)
                done = true;
        }

        TutorialEvents.OnRaised += Handler;
        while (!done)
            yield return null;
        TutorialEvents.OnRaised -= Handler;
    }

    static void ResetGameProgressForTutorialStart()
    {
        if (!SaveResetUtility.WipeAllLocalAndApplyToRunningScene())
            Debug.LogWarning("[TutorialDirector] 튜토리얼 시작 전 진행 초기화에 실패했습니다.");

        TutorialProgress.ClearLegacyInProgressSave();
    }

    void CompleteWholeSequence()
    {
        string id = _activeSequence != null ? _activeSequence.sequenceId : string.Empty;
        _running = false;
        _waitingForAction = false;
        _actionInputUnlocked = true;
        _activeSequence = null;

        if (_guide != null)
        {
            _guide.HideImmediate();
            _guide.ResetPortrait();
        }

        _overlay?.HideImmediate();

        if (!string.IsNullOrEmpty(id))
            TutorialProgress.CompleteSequence(id);

        if (id == TutorialSequenceBlockFtueBuilder.SequenceId)
        {
            CompleteBlockFtueAndReturnToLobby();
            return;
        }

    }

    static void CompleteBlockFtueAndReturnToLobby()
    {
        _pendingVillageFtueAfterBlockFtue = true;
        BlockFtueRuntime.EndSession();
        SceneTransitionMemory.PrepareLeaveGameScene();
        LoadingScreen.LoadHubLobbyScene();
    }

    bool TryGetCurrentBeat(out TutorialBeatDef beat)
    {
        beat = null;
        return _activeSequence != null && _activeSequence.TryGetBeat(_beatIndex, out beat);
    }

    void ApplyBlockFtueBeatOverrides(TutorialBeatDef beat)
    {
        if (beat == null || _activeSequence == null ||
            _activeSequence.sequenceId != TutorialSequenceBlockFtueBuilder.SequenceId)
            return;

        int pick = BlockFtueRuntime.IntroPickColumn;
        int place = BlockFtueRuntime.IntroPlaceColumn;
        string pickArg = pick.ToString();
        string placeArg = place.ToString();

        switch (beat.beatId)
        {
            case "block_pick":
                ApplyColumnPickBeat(beat, pick);
                break;
            case "block_place":
                ApplyColumnPlaceBeat(beat, place);
                break;
            case "block_match":
                beat.completeEventId = TutorialEventIds.GameMatchOccurred;
                beat.completeEventArg = string.Empty;
                beat.highlightTargetId = string.Empty;
                beat.allowedActions = new string[0];
                break;
            case "block_add_row":
                beat.completeEventId = TutorialEventIds.GameAddRowPressed;
                beat.completeEventArg = string.Empty;
                beat.highlightTargetId = TutorialSequenceBlockFtueBuilder.AddRowButtonHighlightId;
                beat.allowedActions = new[] { TutorialActionIds.GameAddRow };
                break;
            case "block_mode2_pick_a":
                ApplyColumnPickBeat(beat, GetMode2ColumnConfig().pickA);
                break;
            case "block_mode2_place_a":
                ApplyColumnPlaceBeat(beat, GetMode2ColumnConfig().placeA);
                break;
            case "block_mode2_pick_b":
                ApplyColumnPickBeat(beat, GetMode2ColumnConfig().pickB);
                break;
            case "block_mode2_place_b":
                ApplyColumnPlaceBeat(beat, GetMode2ColumnConfig().placeB);
                break;
        }

        if (beat.beatId != null && beat.beatId.EndsWith("_goal"))
        {
            beat.highlightTargetId = TutorialSequenceBlockFtueBuilder.MissionClearHighlightId;
            beat.completeEventId = TutorialEventIds.TutorialNext;
            beat.completeEventArg = string.Empty;
            beat.phase = TutorialBeatPhase.ActionOnly;
            beat.allowedActions = new[] { TutorialActionIds.TutorialNext };

            if (TryParseBlockFtueModeGoalBeatId(beat.beatId, out int modeRoundIndex))
                BlockFtueRuntime.PrepareModeRoundGoalGate(modeRoundIndex);
        }

        if (beat.beatId != null && beat.beatId.EndsWith("_play"))
        {
            beat.highlightTargetId = string.Empty;
            beat.allowedActions = new string[0];
            int prefixLen = "block_mode".Length;
            int suffixLen = "_play".Length;
            if (beat.beatId.Length > prefixLen + suffixLen &&
                string.IsNullOrEmpty(beat.completeEventArg))
            {
                beat.completeEventArg = beat.beatId.Substring(prefixLen, beat.beatId.Length - prefixLen - suffixLen);
            }
        }
    }

    static void ApplyColumnPickBeat(TutorialBeatDef beat, int column)
    {
        string arg = column.ToString();
        beat.completeEventId = TutorialEventIds.GamePickColumn;
        beat.completeEventArg = arg;
        beat.highlightTargetId = TutorialBoardColumnTargets.GetColumnTargetId(column);
        beat.allowedActions = new[] { $"{TutorialActionIds.GamePickColumn}:{arg}" };
    }

    static void ApplyColumnPlaceBeat(TutorialBeatDef beat, int column)
    {
        string arg = column.ToString();
        beat.completeEventId = TutorialEventIds.GameColumnPlaced;
        beat.completeEventArg = arg;
        beat.highlightTargetId = TutorialBoardColumnTargets.GetColumnTargetId(column);
        beat.allowedActions = new[] { $"{TutorialActionIds.GamePlaceColumn}:{arg}" };
    }

    static (int pickA, int placeA, int pickB, int placeB) GetMode2ColumnConfig()
    {
        var config = Instance != null ? Instance.BlockFtueConfig : null;
        if (config == null)
            return (1, 5, 0, 1);
        return (config.mode2PickColumnA, config.mode2PlaceColumnA, config.mode2PickColumnB, config.mode2PlaceColumnB);
    }

    static bool TryParseBlockFtueModeGoalBeatId(string beatId, out int modeRoundIndex)
    {
        modeRoundIndex = -1;
        if (string.IsNullOrEmpty(beatId) || !beatId.StartsWith("block_mode") || !beatId.EndsWith("_goal"))
            return false;

        const string prefix = "block_mode";
        const string suffix = "_goal";
        if (beatId.Length <= prefix.Length + suffix.Length)
            return false;

        string indexPart = beatId.Substring(prefix.Length, beatId.Length - prefix.Length - suffix.Length);
        return int.TryParse(indexPart, out modeRoundIndex);
    }

    static bool ShouldKeepMissionHighlightDuringDialogue(TutorialBeatDef beat)
    {
        return beat != null &&
               beat.sceneRequirement == TutorialSceneRequirement.Game &&
               beat.highlightTargetId == TutorialSequenceBlockFtueBuilder.MissionClearHighlightId;
    }

    static void ApplyBeatEnterPresentation(TutorialBeatDef beat)
    {
        if (beat == null || string.IsNullOrEmpty(beat.beatId))
            return;

        if (beat.beatId == "21_hunger")
            CloseBuildingPanelRootIfOpen();
    }

    static void CloseBuildingPanelRootIfOpen()
    {
        if (GUI_BuildingPanel.Instance != null)
        {
            GUI_BuildingPanel.Instance.Close();
            return;
        }

        var panel = FindFirstObjectByType<GUI_BuildingPanel>(FindObjectsInactive.Include);
        panel?.Close();
    }

    bool IsSceneReadyForBeat(TutorialBeatDef beat)
    {
        string scene = SceneManager.GetActiveScene().name;
        switch (beat.sceneRequirement)
        {
            case TutorialSceneRequirement.HubLobby:
                return scene == SceneNames.HubLobby;
            case TutorialSceneRequirement.Game:
                return scene == SceneNames.Game;
            default:
                return true;
        }
    }

    /// <summary>행동 단계에서 허용된 입력인지.</summary>
    public bool IsActionAllowed(string actionId, string arg = null)
    {
        if (!_waitingForAction)
            return true;

        if (!_actionInputUnlocked)
            return false;

        if (!TryGetCurrentBeat(out var beat))
            return true;

        if (beat.allowedActions == null || beat.allowedActions.Length == 0)
            return true;

        string key = string.IsNullOrEmpty(arg) ? actionId : $"{actionId}:{arg}";
        for (int i = 0; i < beat.allowedActions.Length; i++)
        {
            string allowed = beat.allowedActions[i];
            if (string.IsNullOrEmpty(allowed))
                continue;
            if (allowed == actionId || allowed == key)
                return true;
        }

        return false;
    }

    public void NotifyBlockedAction(string actionId, string arg)
    {
        // TODO: 캐릭터 "아직은 ○○부터 해요" 대사
    }

    static bool EventMatches(string expectedId, string expectedArg, string actualId, string actualArg)
    {
        if (string.IsNullOrEmpty(expectedId))
            return false;
        if (expectedId != actualId)
            return false;
        if (string.IsNullOrEmpty(expectedArg))
            return true;
        return expectedArg == (actualArg ?? string.Empty);
    }
}
