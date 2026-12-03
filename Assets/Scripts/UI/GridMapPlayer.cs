using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图上的玩家棋子：站在 Actor 层（地面/装饰/图标之上、迷雾之下），
/// 位置跟随 GridMapRun.CurCol/CurRow，尺寸 = 地块的一半（2026-12-02 主人要求）。
/// <para>· 素材复用现有 UI/Icons/MercStand/player.png（正面全身立绘、透明底），缺图 LogError 不兜底；</para>
/// <para>· 只负责显示与平滑移动，不改任何领域数据、不处理点击（点击热区仍在 GridMapTile.Ground）。</para>
/// </summary>
public class GridMapPlayer : MonoBehaviour
{
    /// <summary>棋子高度 = 地块源尺寸的一半（地块 256 → 128）。</summary>
    public const float Height = 128f;
    /// <summary>脚下相对格心的抬升：素材是全身像，底边对齐格心即站进格子。</summary>
    const float FootOffsetY = 0f;
    /// <summary>走路时位置插值速度（越大跟得越紧）；格子本身按 0.2s/步跳，棋子做视觉平滑。</summary>
    const float FollowLerp = 14f;

    Image _img;
    RectTransform _rt;
    Vector2 _target;
    bool _snap;

    public static GridMapPlayer Create(Transform parent)
    {
        var go = new GameObject("PlayerPiece", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var p = go.AddComponent<GridMapPlayer>();
        p._rt = go.GetComponent<RectTransform>();
        p._rt.anchorMin = p._rt.anchorMax = new Vector2(0.5f, 0.5f);
        p._rt.pivot = new Vector2(0.5f, 0f); // 底边中点 = 脚下落点，便于贴格心
        p._rt.sizeDelta = new Vector2(Height, Height);
        p._img = go.GetComponent<Image>();
        p._img.raycastTarget = false;        // 不拦地面点击
        var sp = Resources.Load<Sprite>("UI/Icons/MercStand/player");
        if (sp == null) Debug.LogError("[GridMapPlayer] 缺图: UI/Icons/MercStand/player.png，玩家棋子将不可见");
        p._img.sprite = sp;
        p._img.enabled = sp != null;
        go.SetActive(false);
        return p;
    }

    /// <summary>每帧调用：把棋子位置朝目标格插值；首帧或传送直接就位（不拖影）。</summary>
    public void Tick(Vector2 tileCenter, float dt)
    {
        _target = tileCenter + new Vector2(0f, FootOffsetY);
        if (_snap)
        {
            _rt.anchoredPosition = _target;
            _snap = false;
        }
        else
        {
            float t = 1f - Mathf.Exp(-FollowLerp * Mathf.Max(0f, dt));
            _rt.anchoredPosition = Vector2.Lerp(_rt.anchoredPosition, _target, t);
        }
    }

    public void Show() { gameObject.SetActive(true); }
    public void Hide() { gameObject.SetActive(false); }

    /// <summary>换章 / 传送 / 首次进图：下一帧直接落位，不从旧坐标滑过来。</summary>
    public void SnapNextTick() { _snap = true; }
}
