/// <summary>
/// 게임/UI 코드에서 튜토리얼 입력 차단·이벤트 발행을 한곳에서 호출하기 위한 헬퍼.
/// </summary>
public static class TutorialGate
{
    /// <summary>튜토리얼 행동 단계에서 이 행동이 허용되지 않으면 true(호출 측에서 return).</summary>
    public static bool TryBlock(string actionId, string arg = null)
    {
        var director = TutorialDirector.Instance;
        if (director == null || !director.IsWaitingForPlayerAction)
            return false;
        if (director.IsActionAllowed(actionId, arg))
            return false;

        director.NotifyBlockedAction(actionId, arg);
        return true;
    }

    public static bool TryBlock(string actionId, int arg) => TryBlock(actionId, arg.ToString());

    public static void RaiseIfRunning(string eventId, string arg = null)
    {
        if (!TutorialDirector.IsRunning)
            return;
        TutorialEvents.Raise(eventId, arg);
    }

    public static void RaiseIfRunning(string eventId, int arg) => RaiseIfRunning(eventId, arg.ToString());
}
