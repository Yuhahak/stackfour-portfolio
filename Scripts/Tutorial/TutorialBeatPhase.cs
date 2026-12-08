/// <summary>Beat 한 칸의 진행 단계.</summary>
public enum TutorialBeatPhase
{
    /// <summary>대사만 재생 후 [다음]으로 Beat 완료.</summary>
    DialogueOnly = 0,

    /// <summary>대사 후 플레이어 행동(<see cref="TutorialBeatDef.completeEventId"/>) 대기.</summary>
    DialogueThenAction = 1,

    /// <summary>대사 없이 행동만 대기.</summary>
    ActionOnly = 2,
}
