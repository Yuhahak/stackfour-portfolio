using System;

/// <summary>
/// 튜토리얼 완료 조건용 이벤트 버스. 게임 코드는 <see cref="Raise"/> 한 줄만 호출합니다.
/// </summary>
public static class TutorialEvents
{
    public readonly struct TutorialEventArgs
    {
        public readonly string EventId;
        public readonly string Arg;

        public TutorialEventArgs(string eventId, string arg)
        {
            EventId = eventId ?? string.Empty;
            Arg = arg ?? string.Empty;
        }
    }

    public static event Action<TutorialEventArgs> OnRaised;

    public static bool HasSubscribers => OnRaised != null;

    /// <summary>튜토리얼이 비활성일 때는 구독자가 없으면 호출 비용을 줄입니다.</summary>
    public static void Raise(string eventId, string arg = null)
    {
        if (!TutorialDirector.IsRunning && !HasSubscribers)
            return;

        OnRaised?.Invoke(new TutorialEventArgs(eventId, arg));
    }

    public static void Raise(string eventId, int arg) => Raise(eventId, arg.ToString());
}
