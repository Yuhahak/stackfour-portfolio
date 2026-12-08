/// <summary>
/// <see cref="TutorialEvents.Raise"/> 에 사용하는 이벤트 ID 상수.
/// 완료 조건·allowedActions 문자열과 동일하게 맞춥니다.
/// </summary>
public static class TutorialEventIds
{
    public const string TutorialNext = "TutorialNext";
    public const string TutorialSkipped = "TutorialSkipped";

    // 마을
    /// <summary>메인 UI 배고픔(식량) 버튼으로 배고픔 팝업을 연 직후.</summary>
    public const string HungerUiOpened = "HungerUiOpened";
    public const string VillageEmptySlotClicked = "VillageEmptySlotClicked";
    /// <summary>건설 중 점유 슬롯 클릭(시간 단축 팝업 진입 등).</summary>
    public const string VillageOccupiedSlotClick = "VillageOccupiedSlotClick";
    public const string VillageBuildingPanelOpened = "VillageBuildingPanelOpened";
    public const string VillageBuildShopOpened = "VillageBuildShopOpened";
    public const string VillageBuildConfirmed = "VillageBuildConfirmed";
    public const string VillageConstructionCompleted = "VillageConstructionCompleted";
    public const string VillageProductionStarted = "VillageProductionStarted";
    public const string VillageHarvested = "VillageHarvested";
    public const string VillageBuildShopBuildingPicked = "VillageBuildShopBuildingPicked";
    public const string VillageBuildShopAuxTabOpened = "VillageBuildShopAuxTabOpened";
    /// <summary>건설 시간 단축 적용 완료(골드/광고 등).</summary>
    public const string VillageConstructionSpeedup = "VillageConstructionSpeedup";
    public const string VillageConstructionSpeedupUsed = "VillageConstructionSpeedupUsed";
    public const string VillageProductionSpeedupUsed = "VillageProductionSpeedupUsed";

    // 로비 → 아이템 상점 → 게임
    public const string MainUiGameStart = "MainUiGameStart";
    public const string ItemShopOpened = "ItemShopOpened";
    /// <summary>아이템 상점에서 유료 슬롯 구매 예정 +1(보석 차감 성공) 시.</summary>
    public const string ItemShopItemPurchased = "ItemShopItemPurchased";
    /// <summary>아이템 상점에서 구매 예정 1개 취소(보석 환불) 시.</summary>
    public const string ItemShopItemPurchaseCancelled = "ItemShopItemPurchaseCancelled";
    public const string ItemShopGameStart = "ItemShopGameStart";

    // 블록 게임
    public const string GameStageStarted = "GameStageStarted";
    public const string GamePickColumn = "GamePickColumn";
    public const string GameColumnPlaced = "GameColumnPlaced";
    public const string GameMatchOccurred = "GameMatchOccurred";
    /// <summary>게임 씬 한 줄 추가 버튼으로 예정 줄 1줄을 넣은 직후.</summary>
    public const string GameAddRowPressed = "GameAddRowPressed";
    public const string GameStageCleared = "GameStageCleared";

    // 씬
    public const string SceneLoaded = "SceneLoaded";
}
