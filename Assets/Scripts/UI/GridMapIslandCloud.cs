using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图「岛外云」渲染层：岛外格（groundKind=Void）铺云，云位略低于格心，
/// 使地块压在云上半部分，形成"云托着浮空岛"的视觉效果（2026-12-08 主人要求）。
/// <para>· 挂在 _content 下、LayerGround 之前——先画云再画地块，地块才能压在云上；</para>
/// <para>· 只实例化视口内的 Void 格，滚出回池； raycastTarget=false 不拦点击；</para>
/// <para>· 云图复用 grid_fog_cloud，尺寸略大于单格以盖缝，alpha 比区域锁云淡；</para>
/// <para>· 云位 = 格心 + 固定下沉偏移（CloudSinkY），让地块底部自然"坐"在云里。</para>
/// </summary>
public class GridMapIslandCloud : MonoBehaviour
{
    const string SpritePath = "UI/Art/格子地图/grid_fog_cloud";

    /// <summary>云图缩放：1.1 = 略大于 256，让相邻云团重叠盖缝。</summary>
    const float CloudScale = 1.1f;
    /// <summary>云整体不透明度：比区域锁云（0.8）淡，更像远景云海。</summary>
    const float CloudAlpha = 0.55f;
    /// <summary>云相对格心的下沉量（px）：云在地块下方，地块底部坐进云里。</summary>
    const float CloudSinkY = -45f;
    /// <summary>整层极缓慢横向漂移幅度（px，正弦有界）。</summary>
    const float DriftAmp = 8f;
    /// <summary>漂移周期（秒）。</summary>
    const float DriftPeriod = 48f;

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
    Sprite _sprite;
    bool _spriteTried;
    float _time;

    /// <summary>由 GridMapUI.Build 调用：在 _content 下建独立层，位置在地面层之前。</summary>
    public static GridMapIslandCloud Create(RectTransform content, int siblingIndex)
    {
        var go = new GameObject("LayerIslandCloud", typeof(RectTransform), typeof(GridMapIslandCloud));
        go.transform.SetParent(content, false);
        int max = content != null ? content.childCount - 1 : -1;
        if (siblingIndex >= 0 && siblingIndex <= max)
            go.transform.SetSiblingIndex(siblingIndex);
        var c = go.GetComponent<GridMapIslandCloud>();
        c._layer = (RectTransform)go.transform;
        return c;
    }

    void LoadSprite()
    {
        if (_spriteTried) return;
        _spriteTried = true;
        _sprite = Resources.Load<Sprite>(SpritePath);
        if (_sprite == null) Debug.LogError("[GridMapIslandCloud] 缺云图: " + SpritePath);
    }

    /// <summary>整盘清空（换章 / 重进图必须先做）。</summary>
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
            var go = new GameObject("IslandCloud", typeof(RectTransform), typeof(Image));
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
    /// 清掉「不再是 Void / 已出视口」的云节点回池。
    /// <paramref name="inView"/> 按格心判断是否仍在视口内（由 GridMapUI 传入当前 bounds）。
    /// </summary>
    public void Sweep(System.Func<int, bool> isVoid, System.Func<int, int, bool> inView,
        int cellCount, int cols)
    {
        if (isVoid == null) return;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            CloudUnit u = _active[i];
            int idx = u.Row * cols + u.Col;
            bool keep = idx >= 0 && idx < cellCount && isVoid(idx)
                        && (inView == null || inView(u.Col, u.Row));
            if (keep) continue;
            u.Node.gameObject.SetActive(false);
            _pool.Add(u);
            _active.RemoveAt(i);
            _byCell.Remove(idx);
        }
    }

    /// <summary>给单个 Void 格确保有一朵云。</summary>
    public void EnsureForCell(int col, int row, int cellIndex, Vector2 center)
    {
        LoadSprite();
        if (_sprite == null) return;
        CloudUnit u;
        if (_byCell.TryGetValue(cellIndex, out u))
        {
            u.BasePos = center + new Vector2(0f, CloudSinkY);
            return;
        }
        u = Acquire();
        u.Col = col;
        u.Row = row;
        u.BasePos = center + new Vector2(0f, CloudSinkY);
        u.Img.sprite = _sprite;
        float size = GridMapTile.SourceSize * CloudScale;
        u.Node.sizeDelta = new Vector2(size, size);
        ApplyUnit(u, 0f);
        _active.Add(u);
        _byCell[cellIndex] = u;
    }

    void ApplyUnit(CloudUnit u, float t)
    {
        float drift = Mathf.Sin(t * Mathf.PI * 2f / DriftPeriod) * DriftAmp;
        u.Node.anchoredPosition = u.BasePos + new Vector2(drift, 0f);
    }

    void Update()
    {
        if (_active.Count == 0) return;
        _time += Time.deltaTime;
        for (int i = 0; i < _active.Count; i++) ApplyUnit(_active[i], _time);
    }

    void OnDestroy()
    {
        ResetAll();
    }
}
