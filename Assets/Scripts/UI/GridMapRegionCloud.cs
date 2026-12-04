using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图「区域锁云遮挡」渲染层（2026-12-04 主人拍板落地）。
/// <para>· 未解锁区域：不画事件图标/底框（由 GridMapTile 侧藏），只留地块 + 阻挡，再叠一层云雾；</para>
/// <para>· 云按格心放置，用主人调好尺寸的整张图（256×256 图幅），alpha×0.8（80% 不透，透出地形轮廓）；</para>
/// <para>· 🔴 无缝：图四边全透明、云团只占 64%，单格放会露缝 → 每格云放大到 &gt; 格距(2×StepX=238 / 2×StepY=130)
///   让相邻云团重叠盖缝；实测放大倍数 CloudScale 取 1.15（图幅 256 → 294 &gt; 238）。</para>
/// <para>· 动态 A「缓漂 + 错落」（主人 12-04 选）：整层缓慢右移 + 逐行正弦上下浮动，云不死板；</para>
/// <para>· 挂 _content 下独立层容器，只实例化视口内的锁区格，滚出即回池；raycastTarget=false 不拦点击。</para>
/// </summary>
public class GridMapRegionCloud : MonoBehaviour
{
    const string SpritePath = "UI/Art/格子地图/grid_fog_cloud";

    /// <summary>云图放大倍数：让相邻云团重叠无缝（256×1.15≈294 &gt; 横向格距 238）。</summary>
    const float CloudScale = 1.15f;
    /// <summary>云整体显示不透明度：80% 不透（主人拍板），透出下层地形轮廓。</summary>
    const float CloudAlpha = 0.8f;

    // ── A 缓漂 + 错落 参数（调动态只动这几个数）──
    /// <summary>整层横向漂移速度（content 单位/秒，缓慢）。</summary>
    const float DriftSpeed = 7f;
    /// <summary>逐行上下浮动幅度（content 单位）。</summary>
    const float BobAmplitude = 7f;
    /// <summary>逐行浮动的相位间隔（相邻 row 错开，形成错落）。</summary>
    const float BobRowPhase = 0.8f;
    /// <summary>浮动角速度。</summary>
    const float BobFreq = 1.2f;

    class CloudUnit
    {
        public RectTransform Node;
        public Image Img;
        public int Col, Row;
        public Vector2 BasePos;
    }

    readonly List<CloudUnit> _active = new List<CloudUnit>();
    readonly List<CloudUnit> _pool = new List<CloudUnit>();
    readonly Dictionary<int, CloudUnit> _byCell = new Dictionary<int, CloudUnit>();
    RectTransform _layer;
    RectTransform _host;
    Sprite _sprite;
    float _time;
    bool _spriteTried;

    /// <summary>由 GridMapUI.Build 调用：在 _content 下建独立层（压在图标之上、棋子之下）。</summary>
    public static GridMapRegionCloud Create(RectTransform content, int siblingIndex)
    {
        var go = new GameObject("LayerRegionCloud", typeof(RectTransform), typeof(GridMapRegionCloud));
        go.transform.SetParent(content, false);
        int max = content != null ? content.childCount - 1 : -1;
        if (siblingIndex >= 0 && siblingIndex <= max)
            go.transform.SetSiblingIndex(siblingIndex);
        var c = go.GetComponent<GridMapRegionCloud>();
        c._host = (RectTransform)go.transform;
        c._layer = c._host;
        return c;
    }

    void LoadSprite()
    {
        if (_spriteTried) return;
        _spriteTried = true;
        _sprite = Resources.Load<Sprite>(SpritePath);
        if (_sprite == null) Debug.LogError("[GridMapRegionCloud] 缺云图: " + SpritePath);
    }

    /// <summary>整盘清空（换章 / 重进图必须先做：旧节点按旧格心绑定）。</summary>
    public void ResetAll()
    {
        for (int i = 0; i < _active.Count; i++)
        {
            _active[i].Node.gameObject.SetActive(false);
            _pool.Add(_active[i]);
        }
        _active.Clear();
        _byCell.Clear();
    }

    CloudUnit Acquire()
    {
        CloudUnit u;
        if (_pool.Count > 0)
        {
            int last = _pool.Count - 1;
            u = _pool[last];
            _pool.RemoveAt(last);
        }
        else
        {
            var go = new GameObject("RegionCloud", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_layer, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            img.color = new Color(1f, 1f, 1f, CloudAlpha);
            u = new CloudUnit { Node = rt, Img = img };
        }
        u.Node.gameObject.SetActive(true);
        return u;
    }

    /// <summary>
    /// 清掉「不再锁区 / 已出视口」的云节点回池。GridMapUI 每帧先调本方法，
    /// 再对视口内锁区格逐个 <see cref="EnsureForCell"/>；全程只碰视口内节点。
    /// </summary>
    public void Sweep(System.Func<int, bool> isCellLocked, int cellCount, int cols)
    {
        if (isCellLocked == null) return;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            CloudUnit u = _active[i];
            int idx = u.Row * cols + u.Col;
            bool keep = idx >= 0 && idx < cellCount && isCellLocked(idx);
            if (keep) continue;
            u.Node.gameObject.SetActive(false);
            _pool.Add(u);
            _active.RemoveAt(i);
            _byCell.Remove(idx);
        }
    }

    /// <summary>本帧是否已有可见锁区格（= 是否值得 Tick）。</summary>
    public bool HasActive { get { return _active.Count > 0; } }

    /// <summary>给单个可见锁区格确保有一朵云（GridMapUI.RefreshVisibleTiles 逐格调）。</summary>
    public void EnsureForCell(int col, int row, int cellIndex, Vector2 center)
    {
        if (_sprite == null) return;
        CloudUnit u;
        if (_byCell.TryGetValue(cellIndex, out u))
        {
            u.BasePos = center;
            return;
        }
        u = Acquire();
        u.Col = col;
        u.Row = row;
        u.BasePos = center;
        u.Img.sprite = _sprite;
        float size = GridMapTile.SourceSize * CloudScale;
        u.Node.sizeDelta = new Vector2(size, size);
        ApplyUnit(u, 0f);
        _active.Add(u);
        _byCell[cellIndex] = u;
    }

    /// <summary>逐帧 A 缓漂 + 错落：整层右移 + 逐行正弦浮动。</summary>
    public void Tick(float dt)
    {
        if (_active.Count == 0) return;
        _time += dt;
        for (int i = 0; i < _active.Count; i++) ApplyUnit(_active[i], _time);
    }

    void ApplyUnit(CloudUnit u, float t)
    {
        float drift = DriftSpeed * t;
        float bob = Mathf.Sin(t * BobFreq + u.Row * BobRowPhase) * BobAmplitude;
        u.Node.anchoredPosition = u.BasePos + new Vector2(drift, bob);
    }

    void OnDestroy()
    {
        ResetAll();
    }
}
