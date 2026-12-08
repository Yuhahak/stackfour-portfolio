using System;
using UnityEngine;

/// <summary>튜토리얼 시퀀스 안의 한 Beat(대사 + 행동 조건).</summary>
[Serializable]
public class TutorialBeatDef
{
    [Tooltip("디버그·저장용 ID. 비우면 인덱스만 사용합니다.")]
    public string beatId;

    [Tooltip("이 Beat가 동작하는 씬. Any면 씬 전환을 기다리지 않습니다.")]
    public TutorialSceneRequirement sceneRequirement = TutorialSceneRequirement.Any;

    public TutorialBeatPhase phase = TutorialBeatPhase.DialogueThenAction;

    [Header("캐릭터 대사 (화자 이름은 UI에 마로 고정)")]
    [TextArea(2, 6)]
    public string[] dialogueLines;

    [Header("행동 완료")]
    [Tooltip("TutorialEvents.Raise(eventId, arg)와 일치해야 합니다.")]
    public string completeEventId;
    [Tooltip("선택. 비우면 eventId만 일치하면 완료.")]
    public string completeEventArg;

    [Header("입력 게이트 (Action 단계)")]
    [Tooltip("허용할 행동 ID. 예: VillageEmptySlotClick, VillageEmptySlotClick:3")]
    public string[] allowedActions;

    [Header("연출 (선택)")]
    [Tooltip("행동 단계 딤·손가락 대상 ID (TutorialHighlightTarget)")]
    public string highlightTargetId;

    [Tooltip("이 Beat 대사부터 쓸 초상화 ID (비우면 이전 초상화 유지)")]
    public string portraitId;
}
