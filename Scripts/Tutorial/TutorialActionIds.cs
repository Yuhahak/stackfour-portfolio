/// <summary>
/// 입력 게이트용 행동 ID. <see cref="TutorialDirector.IsActionAllowed"/> 에 전달합니다.
/// 형식: ActionId 또는 ActionId:arg (예: VillageEmptySlotClick:3)
/// </summary>
public static class TutorialActionIds
{
    public const string TutorialNext = "TutorialNext";

    public const string VillageEmptySlotClick = "VillageEmptySlotClick";
    public const string VillageOccupiedSlotClick = "VillageOccupiedSlotClick";
    public const string VillageDragScroll = "VillageDragScroll";
    public const string BuildShopPickBuilding = "BuildShopPickBuilding";
    public const string BuildShopConfirm = "BuildShopConfirm";
    public const string BuildShopClose = "BuildShopClose";
    public const string BuildShopCancel = "BuildShopCancel";
    public const string BuildShopOpenAuxTab = "BuildShopOpenAuxTab";
    public const string VillageConstructionSpeedup = "VillageConstructionSpeedup";
    public const string VillageProductionSpeedup = "VillageProductionSpeedup";
    public const string BuildingPanelProductionToggle = "BuildingPanelProductionToggle";
    public const string BuildingPanelHarvest = "BuildingPanelHarvest";
    public const string MainUiGameStart = "MainUiGameStart";
    public const string MainUiOpenHunger = "MainUiOpenHunger";
    /// <summary>아이템 상점 인벤 슬롯 탭(구매 예정 +1).</summary>
    public const string ItemShopPurchaseItem = "ItemShopPurchaseItem";
    public const string ItemShopCancelPurchase = "ItemShopCancelPurchase";
    public const string ItemShopClose = "ItemShopClose";
    public const string ItemShopOpenGemShop = "ItemShopOpenGemShop";
    public const string ItemShopGameStart = "ItemShopGameStart";

    public const string GamePlaceColumn = "GamePlaceColumn";
    public const string GamePickColumn = "GamePickColumn";
    /// <summary>게임 씬 한 줄 추가 버튼.</summary>
    public const string GameAddRow = "GameAddRow";

    public static string WithArg(string actionId, int arg) => $"{actionId}:{arg}";
    public static string WithArg(string actionId, string arg) => $"{actionId}:{arg}";
}
