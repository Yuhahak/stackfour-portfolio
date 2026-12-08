using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 FTUE: Pick/Place/매칭(1스테이지) → 모드별 3판(클리어 목표 딤) → 마을 튜토리얼.
/// </summary>
public static class TutorialSequenceBlockFtueBuilder
{
    public const string SequenceId = "block_ftue";
    public const string MissionClearHighlightId = "TargetBlock";
    public const string AddRowButtonHighlightId = "Btn_AddRow";
    public const int ModeRoundCount = 3;

    public static TutorialSequenceDef CreateSequence()
    {
        var seq = ScriptableObject.CreateInstance<TutorialSequenceDef>();
        seq.sequenceId = SequenceId;
        seq.skippable = true;
        seq.beats = BuildAllBeats();
        return seq;
    }

    public static TutorialBeatDef[] BuildAllBeats()
    {
        var list = new List<TutorialBeatDef>(16);

        for (int m = 0; m < ModeRoundCount; m++)
        {
            string roundArg = m.ToString();

            // 매 판: (2·3판은 goal 진입 시 스테이지 로드) TargetBlock 딤 → 화면 탭 → 플레이
            list.Add(GoalBeat($"block_mode{m}_goal"));

            if (m == 0)
            {
                list.Add(A("block_pick", TutorialEventIds.GamePickColumn, TutorialActionIds.GamePickColumn));
                list.Add(A("block_place", TutorialEventIds.GameColumnPlaced, TutorialActionIds.GamePlaceColumn));
                list.Add(A("block_match", TutorialEventIds.GameMatchOccurred));
                list.Add(A("block_add_row", TutorialEventIds.GameAddRowPressed, TutorialActionIds.GameAddRow));
            }
            else if (m == 2)
            {
                list.Add(A("block_mode2_pick_a", TutorialEventIds.GamePickColumn, TutorialActionIds.GamePickColumn));
                list.Add(A("block_mode2_place_a", TutorialEventIds.GameColumnPlaced, TutorialActionIds.GamePlaceColumn));
                list.Add(A("block_mode2_pick_b", TutorialEventIds.GamePickColumn, TutorialActionIds.GamePickColumn));
                list.Add(A("block_mode2_place_b", TutorialEventIds.GameColumnPlaced, TutorialActionIds.GamePlaceColumn));
            }

            list.Add(A($"block_mode{m}_play", TutorialEventIds.GameStageCleared, roundArg));
        }

        return list.ToArray();
    }

    static TutorialBeatDef A(string beatId, string completeEventId, params string[] allowedActions)
    {
        return new TutorialBeatDef
        {
            beatId = beatId,
            sceneRequirement = TutorialSceneRequirement.Game,
            phase = TutorialBeatPhase.ActionOnly,
            dialogueLines = new string[0],
            completeEventId = completeEventId ?? string.Empty,
            completeEventArg = string.Empty,
            highlightTargetId = string.Empty,
            allowedActions = allowedActions ?? new string[0]
        };
    }

    static TutorialBeatDef A(string beatId, string completeEventId, string completeEventArg)
    {
        var beat = A(beatId, completeEventId);
        beat.completeEventArg = completeEventArg ?? string.Empty;
        return beat;
    }

    /// <summary>클리어 목표(TargetBlock) 딤 → 화면 탭 후 해당 판 플레이.</summary>
    static TutorialBeatDef GoalBeat(string beatId)
    {
        return new TutorialBeatDef
        {
            beatId = beatId,
            sceneRequirement = TutorialSceneRequirement.Game,
            phase = TutorialBeatPhase.ActionOnly,
            dialogueLines = new string[0],
            completeEventId = TutorialEventIds.TutorialNext,
            completeEventArg = string.Empty,
            highlightTargetId = MissionClearHighlightId,
            allowedActions = new[] { TutorialActionIds.TutorialNext }
        };
    }
}
