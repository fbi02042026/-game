using UnityEngine;

/// <summary>
/// 格子地图双指缩放（2026-12-06 主人要求「加一个双指缩放地图的功能，大概缩到三分之一大小」）。
/// <para>· 直接读 <see cref="Input.touchCount"/>（不走 EventSystem 拖拽回调），两指捏合缩放 _content；</para>
/// <para>· 缩放真源仍是 _content.localScale（<see cref="ContentScale()"/> 读它），
///   RefreshVisibleTiles / ClampContent / CenterOnPlayer 全部按它反算——本文件只改这一个值，
///   再按两指中点锚把中点下的地块钉在手指下（缩放不跑位）；</para>
/// <para>· 范围 [MinPinchScale, MaxPinchScale]：默认视角 1.5 → 最小 0.5（≈缩到三分之一）；
///   捏合期间吞掉单指拖拽（OnBeginDrag/OnDrag 查 _pinchActive）与点格（OnTileClicked 查时间戳）；</para>
/// <para>· 整图拉远到最小时一屏装得下更多区域，配合 §8「一屏格数」口径，不改任何池化逻辑。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>最小缩放：默认视角的 0.65 倍（2026-12-06 主人「不能把地图拉太远」，从 1/3 收紧）。</summary>
    const float MinPinchScale = DefaultContentScale * 0.65f;
    /// <summary>最大缩放：允许放大看细节，1.6 倍默认视角封顶。</summary>
    const float MaxPinchScale = DefaultContentScale * 1.6f;

    bool _pinchActive;
    float _pinchStartDist;        // 起始两指间距（px）
    float _pinchStartScale;       // 起始 content 缩放
    Vector2 _pinchStartMid;       // 起始两指中点（viewport 局部坐标）
    Vector2 _pinchStartPos;       // 起始 content anchoredPosition
    float _pinchEndedAt = -10f;   // 双指抬起时间戳（unscaled）：之后短时间吞点格，防误触

    /// <summary>每帧驱动（Update 顶部调用）：两指在 → 捏合缩放；手指少于两个 → 收尾。</summary>
    void TickPinch()
    {
        if (_content == null || _viewport == null) return;
        if (Input.touchCount < 2)
        {
            if (_pinchActive) EndPinch();
            return;
        }
        if (!_pinchActive) StartPinch();
        ApplyPinch();
    }

    void StartPinch()
    {
        _pinchStartDist = TouchDistance();
        if (_pinchStartDist < 1f) return;   // 两指重合（刚按下）：等下一帧再定基准
        _pinchStartScale = ContentScale();
        _pinchStartPos = _content.anchoredPosition;
        _pinchStartMid = TouchMidViewport();
        _pinchActive = true;
        _dragging = false;   // 捏合期间不跑单指拖拽
    }

    void ApplyPinch()
    {
        float dist = TouchDistance();
        if (dist < 1f || _pinchStartDist < 1f) return;
        float target = Mathf.Clamp(_pinchStartScale * dist / _pinchStartDist, MinPinchScale, MaxPinchScale);
        if (Mathf.Abs(target - ContentScale()) < 0.001f) return;
        Vector2 mid = TouchMidViewport();

        // 锚定：起始中点下的地块（content 坐标）钉在当前中点下 → 缩放以两指中心为不动点
        //   content 点 c = (mid0 - ap0) / s0；新位移 ap' = mid - c * s'
        Vector2 c = (_pinchStartMid - _pinchStartPos) / _pinchStartScale;
        _content.localScale = new Vector3(target, target, 1f);
        _content.anchoredPosition = mid - c * target;

        ClampContent();
        RefreshVisibleTiles();
    }

    void EndPinch()
    {
        _pinchActive = false;
        _pinchEndedAt = Time.unscaledTime;   // 250ms 内吞点格：两指快速点按不该触发走格
    }

    /// <summary>两指间距（px）。不足两指返回 0。</summary>
    static float TouchDistance()
    {
        if (Input.touchCount < 2) return 0f;
        return Vector2.Distance(Input.GetTouch(0).position, Input.GetTouch(1).position);
    }

    /// <summary>两指中点 → viewport 局部坐标（Overlay 相机传 null）。</summary>
    Vector2 TouchMidViewport()
    {
        Vector2 midScreen = (Input.GetTouch(0).position + Input.GetTouch(1).position) * 0.5f;
        Camera cam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
        Vector2 local;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, midScreen, cam, out local))
            return local;
        return Vector2.zero;   // 极端取不到（节点未就绪）：退到视口中心，锚点略偏但不跑飞
    }
}
