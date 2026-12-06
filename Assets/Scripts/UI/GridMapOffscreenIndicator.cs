using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图「玩家出屏指示」（2026-12-06 主人要求）：玩家走到视口外时，
/// 在视口边缘贴一张玩家头像 + 一支指向玩家真实位置的箭头；玩家回到屏内自动隐藏。
/// <para>· 挂 Viewport 下（content 的兄弟），用 viewport 局部坐标，不随 content 拖拽/缩放移动；</para>
/// <para>· 资源走 Resources.Load 路径（UI/Art/头像指示/），缺图 LogError 不兜底；</para>
/// <para>· 走路不自动回中后玩家可能出屏，本组件是配套指示，不改镜头行为。</para>
/// </summary>
public class GridMapOffscreenIndicator : MonoBehaviour
{
    const string AvatarPath = "UI/Art/头像指示/所在头像";
    const string ArrowPath = "UI/Art/头像指示/箭头";

    const float AvatarW = 124f;
    const float AvatarH = 140f;
    const float ArrowW = 46f;
    const float ArrowH = 49f;
    /// <summary>箭头中心离头像中心的距离（沿指向玩家方向，贴在头像外侧）。</summary>
    const float ArrowOffset = 62f;
    /// <summary>头像中心离视口边缘的最小距离，保证头像完整留在屏内。</summary>
    const float EdgeInset = 74f;

    RectTransform _root;
    RectTransform _avatarRt;
    RectTransform _arrowRt;

    /// <summary>在 Viewport 下建指示器（content 的兄弟节点）。</summary>
    public static GridMapOffscreenIndicator Create(Transform viewport)
    {
        var go = new GameObject("OffscreenIndicator", typeof(RectTransform));
        go.transform.SetParent(viewport, false);
        var ind = go.AddComponent<GridMapOffscreenIndicator>();
        ind.Build();
        return ind;
    }

    void Build()
    {
        _root = GetComponent<RectTransform>();
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.pivot = new Vector2(0.5f, 0.5f);
        _root.sizeDelta = Vector2.zero;
        _root.anchoredPosition = Vector2.zero;

        _avatarRt = MakeImage("Avatar", AvatarW, AvatarH, AvatarPath).rectTransform;
        _arrowRt = MakeImage("Arrow", ArrowW, ArrowH, ArrowPath).rectTransform;
        gameObject.SetActive(false);   // 玩家在屏内时整层关
    }

    Image MakeImage(string name, float w, float h, string path)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(_root, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.sprite = Resources.Load<Sprite>(path);
        if (img.sprite == null) Debug.LogError("[GridMapOffscreenIndicator] 缺图: " + path);
        img.raycastTarget = false;
        return img;
    }

    /// <summary>
    /// 每帧调用：playerLocal = 玩家在 viewport 局部坐标的位置（content.anchoredPosition + 格心×scale）。
    /// </summary>
    public void Tick(Vector2 playerLocal, float vpW, float vpH)
    {
        float limX = Mathf.Max(10f, vpW * 0.5f - EdgeInset);
        float limY = Mathf.Max(10f, vpH * 0.5f - EdgeInset);
        bool outside = Mathf.Abs(playerLocal.x) > limX || Mathf.Abs(playerLocal.y) > limY;
        if (gameObject.activeSelf != outside) gameObject.SetActive(outside);
        if (!outside) return;

        // 贴边点：把玩家位置钳到内缩矩形边界
        Vector2 edge = new Vector2(Mathf.Clamp(playerLocal.x, -limX, limX),
                                   Mathf.Clamp(playerLocal.y, -limY, limY));
        Vector2 dir = playerLocal - edge;
        if (dir.sqrMagnitude < 0.01f) dir = new Vector2(0f, playerLocal.y > 0f ? 1f : -1f);
        dir.Normalize();

        _avatarRt.anchoredPosition = edge;
        Vector2 arrowPos = edge + dir * ArrowOffset;
        arrowPos.x = Mathf.Clamp(arrowPos.x, -vpW * 0.5f + ArrowW * 0.5f, vpW * 0.5f - ArrowW * 0.5f);
        arrowPos.y = Mathf.Clamp(arrowPos.y, -vpH * 0.5f + ArrowH * 0.5f, vpH * 0.5f - ArrowH * 0.5f);
        _arrowRt.anchoredPosition = arrowPos;
        // 箭头素材尖端朝下（-Y）：把 -Y 旋到 dir，z = atan2(dir.x, -dir.y)
        _arrowRt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(dir.x, -dir.y) * Mathf.Rad2Deg);
    }
}
