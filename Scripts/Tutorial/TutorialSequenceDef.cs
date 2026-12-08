using UnityEngine;

/// <summary>튜토리얼 Beat 목록. Project 창에서 에셋으로 생성합니다.</summary>
[CreateAssetMenu(menuName = "StackFour/Tutorial/Sequence", fileName = "TutorialSequence_")]
public class TutorialSequenceDef : ScriptableObject
{
    [Tooltip("저장·Resume용 ID. 예: main_ftue")]
    public string sequenceId = "main_ftue";

    [Tooltip("시퀀스 전체 스킵 시 완료 처리할지")]
    public bool skippable = true;

    public TutorialBeatDef[] beats = new TutorialBeatDef[0];

    public int BeatCount => beats != null ? beats.Length : 0;

    public bool TryGetBeat(int index, out TutorialBeatDef beat)
    {
        beat = null;
        if (beats == null || index < 0 || index >= beats.Length)
            return false;
        beat = beats[index];
        return beat != null;
    }
}
