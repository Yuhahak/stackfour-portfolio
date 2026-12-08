using UnityEngine;

/// <summary>
/// 딤에서 "뚫릴 구멍" 위치. UI 버튼이면 이 컴포넌트를 버튼에 붙이고 UiRect 사용.
/// Beat.highlightTargetId 와 targetId 를 같게 맞춥니다.
/// </summary>
[DisallowMultipleComponent]
public class TutorialHighlightTarget : MonoBehaviour
{
    public enum TargetKind
    {
        UiRect = 0,
        WorldTransform = 1,
    }

    [Tooltip("Beat.highlightTargetId 와 동일한 문자열")]
    public string targetId;

    public TargetKind kind = TargetKind.UiRect;

    [Tooltip("UiRect: 뚫을 버튼/패널 Rect (비우면 이 오브젝트)")]
    public RectTransform uiRect;

    [Header("UiRect — 딤 구멍")]
    [Tooltip("uiRect.rect.size 미러(읽기용). 딤 크기는 uiRect 레이아웃을 따릅니다.")]
    public Vector2 uiHoleSizePixels;

    [Tooltip("구멍 위치 보정(스크린 픽셀). X=오른쪽, Y=위")]
    public Vector2 screenOffsetPixels;

    [Header("WorldTransform 전용")]
    [Tooltip("WorldTransform 일 때만 사용. UiRect에서는 무시합니다.")]
    public Transform worldTarget;

    [Tooltip("WorldTransform 일 때 화면상 박스 크기(픽셀)")]
    public Vector2 worldScreenSize = new Vector2(120f, 120f);

    [Tooltip("하이라이트 구멍 패딩(픽셀)")]
    public float paddingPixels = 12f;

    [Tooltip("체크 시 매 프레임 uiRect 위치·크기 추적")]
    public bool trackPositionEachFrame;

    readonly Vector3[] _corners = new Vector3[4];

    public float PaddingPixels => Mathf.Max(0f, paddingPixels);
    public Vector2 ScreenOffsetPixels => screenOffsetPixels;
    public bool TrackPositionEachFrame => trackPositionEachFrame;

    public void MirrorUiRectSizeToInspector()
    {
        var rt = uiRect != null ? uiRect : transform as RectTransform;
        if (rt == null)
            return;
        uiHoleSizePixels = rt.rect.size;
    }

    public bool TryGetScreenRect(Camera cam, out Rect screenRect)
    {
        screenRect = default;
        if (string.IsNullOrEmpty(targetId))
            return false;

        if (kind == TargetKind.UiRect)
        {
            var rt = uiRect != null ? uiRect : transform as RectTransform;
            if (rt == null)
                return false;

            rt.GetWorldCorners(_corners);
            float xMin = _corners[0].x;
            float yMin = _corners[0].y;
            float xMax = _corners[2].x;
            float yMax = _corners[2].y;
            screenRect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            ApplyScreenOffset(ref screenRect);
            return screenRect.width > 1f && screenRect.height > 1f;
        }

        if (worldTarget == null)
            return false;

        if (cam == null)
            cam = Camera.main;
        if (cam == null)
            return false;

        Vector3 sp = cam.WorldToScreenPoint(worldTarget.position);
        if (sp.z < 0f)
            return false;

        float hw = worldScreenSize.x * 0.5f;
        float hh = worldScreenSize.y * 0.5f;
        screenRect = new Rect(sp.x - hw, sp.y - hh, worldScreenSize.x, worldScreenSize.y);
        ApplyScreenOffset(ref screenRect);
        return true;
    }

    void LateUpdate()
    {
        if (!Application.isPlaying || !trackPositionEachFrame || kind != TargetKind.UiRect)
            return;

        MirrorUiRectSizeToInspector();
    }

    void ApplyScreenOffset(ref Rect screenRect)
    {
        if (screenOffsetPixels == Vector2.zero)
            return;
        screenRect.x += screenOffsetPixels.x;
        screenRect.y += screenOffsetPixels.y;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (string.IsNullOrEmpty(targetId))
            targetId = gameObject.name;
    }
#endif
}
