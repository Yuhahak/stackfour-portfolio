using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 기획 문서(main_ftue) 기반 Beat 목록 생성.
/// 슬롯 ID는 chunk0 로컬 0~3 (전역 0~3). 씬 배치가 다르면 인스펙터에서 수정하세요.
/// 대사 강조는 TextMeshPro 태그(&lt;size=+5&gt;&lt;color=#FFB833&gt;…&lt;/color&gt;&lt;/size&gt;)를 직접 사용합니다.
/// </summary>
public static class TutorialSequenceMainFtueBuilder
{
    public const string SequenceId = "main_ftue";

    /// <summary>튜토 전용 슬롯 (chunkIndex=0, localSlotIndex=0~3).</summary>
    public const int SlotHouse = 0;
    public const int SlotSawmill = 1;
    public const int SlotWindmill = 2;
    public const int SlotBakery = 3;

    /// <summary>TutorialHighlightTarget.targetId 규칙: slot_0 ~ slot_3</summary>
    public static string SlotHighlightId(int slot) => $"slot_{slot}";

    const string HighlightColorHex = "#FFB833";
    const int HighlightSizePlus = 5;

    public static TutorialSequenceDef CreateSequence()
    {
        var seq = ScriptableObject.CreateInstance<TutorialSequenceDef>();
        seq.sequenceId = SequenceId;
        seq.skippable = true;
        seq.beats = BuildAllBeats();
        return seq;
    }

    /// <summary>강조 단어용 TMP 리치 텍스트 래퍼.</summary>
    static string H(string text) =>
        $"<size=+{HighlightSizePlus}><color={HighlightColorHex}>{text}</color></size>";

    public static TutorialBeatDef[] BuildAllBeats()
    {
        var list = new List<TutorialBeatDef>(64);

        // 1~4 오프닝
        list.Add(D("01_maro_hello",
            "안녕! 나는 마로야.",
            "앞으로 마을이랑 블록 퍼즐, 같이 알려줄게!"));
        list.Add(D("02_story",
            "이곳에서는 블록을 맞추고, 마을을 키우면서 꿈을 모을 수 있어."));
        list.Add(D("03_village",
            $"지금 보이는 곳이 {H("마을")}이야. 여기서 자원을 모아."));
        list.Add(D("04_house_pop",
            $"건물을 더 짓려면 {H("주민(인구)")} 이 필요해.",
            $"먼저 {H("하우스")}를 지어 주민들이 살 공간을 만들어 보자.",
            "건물을 업그레이드할 때마다 인구가 1명씩 더 필요해."));

        AddBuildFlow(list, "05_house", SlotHouse, "house", "하우스", includeProduction: false);

        list.Add(D("11_lumber_intro",
            $"이제 {H("재료를 만드는 건물")}을 지을 수 있어!"));
        AddBuildFlow(list, "12_sawmill", SlotSawmill, "sawmill", "목재소", includeProduction: true);

        list.Add(D("20_windmill_intro",
            $"이제 {H("밀")}을 만드는 풍차를 지어볼 거야.",
            "빵을 만들려면 이 밀이 필요해."));
        list.Add(A("20_hunger_open",
            "다음은 배고픔에 대해 설명해 줄게.",
            TutorialEventIds.HungerUiOpened,
            null,
            highlightTargetId: "Btn_Hungry",
            TutorialActionIds.MainUiOpenHunger));
        list.Add(D("21_hunger",
            $"아침 8시, 낮 12시, 저녁 6시에 {H("인구만큼 빵")}이 소비돼.",
            $"빵이 부족하면 마을 전체가 {H("배고픔")} 상태가 돼."));

        AddBuildFlow(list, "22_windmill", SlotWindmill, "windmill", "풍차", includeProduction: true);
        AddBuildFlow(list, "27_bakery", SlotBakery, "bakery", "제빵소", includeProduction: true);

        list.Add(D("32_basic_done",
            "기본적인 건물은 다 지어봤어! 잘했어!"));
        list.Add(D("33_aux_intro",
            $"마을에는 특별한 효과를 주는 {H("특수건물")}도 있어.",
            $"건물 상점의 {H("특수건물")} 탭에서 해금 조건을 확인할 수 있어."));
        list.Add(D("34_aux_quest",
            $"{H("특수건물")}은 {H("퀘스트")}를 깨야 해금돼."));
        list.Add(D("35_dream_shard",
            $"{H("꿈의 조각")}은 게임이나 건물 효과로 얻을 수 있어.",
            portraitId: "img_char_tutorial_3"));

        list.Add(D("36_village_finish",
            "튜토리얼 완료! 이제 마을을 키우고 스테이지에 도전해 봐!",
            scene: TutorialSceneRequirement.Any));

        return list.ToArray();
    }

    static void AddBuildFlow(
        List<TutorialBeatDef> list,
        string prefix,
        int slot,
        string buildingId,
        string displayName,
        bool includeProduction)
    {
        string slotArg = slot.ToString();
        string pickArg = buildingId;
        string nameHighlight = H(displayName);

        list.Add(D($"{prefix}_build_intro", $"{nameHighlight}를 지어보자."));
        list.Add(A($"{prefix}_empty",
            "빈 땅을 눌러 봐.",
            TutorialEventIds.VillageEmptySlotClicked,
            slotArg,
            highlightTargetId: SlotHighlightId(slot),
            AId(TutorialActionIds.VillageEmptySlotClick, slotArg)));
        list.Add(A($"{prefix}_pick",
            $"{nameHighlight}를 골라.",
            TutorialEventIds.VillageBuildShopBuildingPicked,
            pickArg,
            highlightTargetId: $"build_pick_{pickArg}",
            AId(TutorialActionIds.BuildShopPickBuilding, pickArg)));
        list.Add(A($"{prefix}_confirm",
            $"{H("건설")}을 눌러.",
            TutorialEventIds.VillageBuildConfirmed,
            slotArg,
            highlightTargetId: "btn_build_confirm",
            TutorialActionIds.BuildShopConfirm));
        list.Add(A($"{prefix}_speedup_build",
            "건설 타워를 클릭해.",
            TutorialEventIds.VillageOccupiedSlotClick,
            slotArg,
            highlightTargetId: SlotHighlightId(slot),
            AId(TutorialActionIds.VillageOccupiedSlotClick, slotArg)));
        list.Add(A($"{prefix}_speedup_confirm",
            $"{H("시간 단축")}을 써 봐!",
            TutorialEventIds.VillageConstructionSpeedup,
            slotArg,
            highlightTargetId: "btn_gold_speedup",
            AId(TutorialActionIds.VillageConstructionSpeedup, slotArg)));

        if (!includeProduction)
            return;

        list.Add(A($"{prefix}_open_panel",
            $"완성된 건물을 눌러 {H("관리")}해 봐.",
            TutorialEventIds.VillageBuildingPanelOpened,
            slotArg,
            highlightTargetId: SlotHighlightId(slot),
            AId(TutorialActionIds.VillageOccupiedSlotClick, slotArg)));
        list.Add(A($"{prefix}_start_prod",
            $"{H("생산 시작")}을 눌러.",
            TutorialEventIds.VillageProductionStarted,
            slotArg,
            highlightTargetId: GUI_BuildingPanel.TutorialProduceStartHighlightTargetId,
            TutorialActionIds.BuildingPanelProductionToggle));
        list.Add(A($"{prefix}_speedup_prod",
            $"자원이 모이면 {H("시간 단축")}으로 빨리 채우거나, {H("수확")}해 봐!",
            TutorialEventIds.VillageHarvested,
            slotArg,
            highlightTargetId: "Btn_Harvest",
            TutorialActionIds.BuildingPanelHarvest,
            AId(TutorialActionIds.VillageProductionSpeedup, slotArg)));
    }

    static TutorialBeatDef D(string beatId, string line1, string line2 = null, string line3 = null,
        TutorialSceneRequirement scene = TutorialSceneRequirement.HubLobby, string portraitId = null)
    {
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(line1)) lines.Add(line1);
        if (!string.IsNullOrEmpty(line2)) lines.Add(line2);
        if (!string.IsNullOrEmpty(line3)) lines.Add(line3);
        return new TutorialBeatDef
        {
            beatId = beatId,
            sceneRequirement = scene,
            phase = TutorialBeatPhase.DialogueOnly,
            dialogueLines = lines.ToArray(),
            portraitId = portraitId ?? string.Empty
        };
    }

    static TutorialBeatDef A(
        string beatId,
        string line1,
        string completeEventId,
        string completeEventArg,
        string highlightTargetId,
        params string[] allowedActions)
    {
        return A(beatId, line1, completeEventId, completeEventArg, TutorialSceneRequirement.HubLobby,
            highlightTargetId, allowedActions);
    }

    static TutorialBeatDef A(
        string beatId,
        string line1,
        string completeEventId,
        string completeEventArg,
        TutorialSceneRequirement scene,
        string highlightTargetId = null,
        params string[] allowedActions)
    {
        string[] lines = string.IsNullOrEmpty(line1) ? new string[0] : new[] { line1 };
        return new TutorialBeatDef
        {
            beatId = beatId,
            sceneRequirement = scene,
            phase = TutorialBeatPhase.DialogueThenAction,
            dialogueLines = lines,
            completeEventId = completeEventId ?? string.Empty,
            completeEventArg = completeEventArg ?? string.Empty,
            highlightTargetId = highlightTargetId ?? string.Empty,
            allowedActions = allowedActions ?? new string[0]
        };
    }

    static string AId(string action, string arg) => string.IsNullOrEmpty(arg) ? action : $"{action}:{arg}";
}
