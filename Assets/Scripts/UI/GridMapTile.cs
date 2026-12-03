using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 格子地图的单个格子节点（轻量 Image 组合，由 GridMapUI 池化复用）。
/// <para>· 源图 256×256，菱形中心在源图 (128,133)；根节点中心相对格心抬高 5px，使菱形中心落在格心；</para>
/// <para>· 🔴 2026-12-02 分层渲染：Ground / Block(装饰) / Icon(事件图标) / Fog(迷雾) 分挂四个层容器；</para>
/// <para>  层间固定顺序（地面<装饰<图标<迷雾），层内按 col+row 排序——前排地面不再截断后排装饰根部；</para>
/// <para>· 🔴 Blocked 格不画任何事件图标；迷雾遮罩是每格一块，按状态直接切色不闪烁。</para>
/// </summary>
public class GridMapTile : MonoBehaviour, IPointerClickHandler
{
    public const float SourceSize = 256f;
    /// <summary>菱心在源图纵轴的位置（自顶向下）；地面与遮挡共用它算根节点抬升，勿改。</summary>
    public const float DiamondCenterY = 133f;
    /// <summary>
    /// 遮挡层相对地面的上移量（px）。地块素材自带厚度，装饰按同图幅叠会整体偏低 11~20px，
    /// 2026-12-02 主人复测定为 26（装饰最下像素与地块对齐后再上抬 26px，正好）。只影响遮挡，不影响地块。
    /// </summary>
    public const float BlockLift = 26f;
    public const float IconHeight = 82f;
    public const float IconMaxWidth = 122f;

    GridMapUI _owner;
    Image _ground;
    Image _block;
    Image _icon;
    Image _iconBg;
    RectTransform _iconBgRt;
    Image _fog;
    Image _highlight;
    RectTransform _iconRt;
    RectTransform _blockRt;
    RectTransform _fogRt;

    int _col = -1;
    int _row = -1;

    public int Col { get { return _col; } }
    public int Row { get { return _row; } }
    public RectTransform Root { get; private set; }

    public static GridMapTile Create(Transform groundParent, Transform blockParent,
        Transform iconParent, Transform fogParent, GridMapUI owner)
    {
        var go = new GameObject("GridTile", typeof(RectTransform));
        go.transform.SetParent(groundParent, false);
        var tile = go.AddComponent<GridMapTile>();
        tile._owner = owner;
        tile.Root = go.GetComponent<RectTransform>();
        tile.Root.anchorMin = tile.Root.anchorMax = new Vector2(0.5f, 0.5f);
        tile.Root.pivot = new Vector2(0.5f, 0.5f);
        tile.Root.sizeDelta = new Vector2(SourceSize, SourceSize);

        // Ground 留在 tile 节点下（父级是 LayerGround）：它是唯一 raycast 热区，
        // 点击才能冒泡到本组件的 OnPointerClick；移到别的层会断点击。
        tile._ground = tile.MakeImage(go.transform, "Ground", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._ground.raycastTarget = true;

        // 🔴 2026-12-02 分层：装饰 / 图标 / 迷雾各挂独立层容器，层间固定顺序，
        //    前排地面不再截断后排装饰根部。坐标在 Bind 里按 tileCenter 写绝对位置。
        tile._block = tile.MakeImage(blockParent, "Block", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._blockRt = tile._block.rectTransform;

        // 底框先建（先绘制）、图标再压上去：事件图标垫一张米白圆角贴纸。
        tile._iconBg = tile.MakeImage(iconParent, "IconBg", Vector2.zero,
            new Vector2(IconHeight + GridIconFrame.Pad * 2f, IconHeight + GridIconFrame.Pad * 2f));
        tile._iconBgRt = tile._iconBg.rectTransform;
        tile._iconBg.sprite = GridIconFrame.Sprite;
        tile._iconBg.type = Image.Type.Sliced;

        tile._icon = tile.MakeImage(iconParent, "Icon", Vector2.zero, new Vector2(IconHeight, IconHeight));
        tile._iconRt = tile._icon.rectTransform;
        tile._iconRt.pivot = new Vector2(0.5f, 0f); // 底边中点 = 格心 + (0, +10)

        // 迷雾独立顶层：盖住装饰 / 图标（装饰格上只会出现迷雾、天气）。
        tile._fog = tile.MakeImage(fogParent, "Fog", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._fogRt = tile._fog.rectTransform;

        // 高亮留在地面层：任务目标格一定可走、无装饰遮挡。
        tile._highlight = tile.MakeImage(go.transform, "Highlight", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._highlight.color = new Color(1f, 0.9f, 0.3f, 0f);
        tile._highlight.enabled = false;

        return tile;
    }

    Image MakeImage(Transform parent, string name, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.enabled = false;
        return img;
    }

    /// <summary>把池中取出的节点绑到某一格。blockScale：树 0.80 / 石 0.86 / 其余 1。</summary>
    public void Bind(int col, int row, Vector2 tileCenter, GridCell cell,
        Sprite ground, Sprite block, float blockScale, Sprite icon, Vector2 iconSize, GridFogState fog)
    {
        _col = col;
        _row = row;
        // 图幅中心(128) → 菱心(DiamondCenterY) 的差值，让菱心正好落在格心。
        // 🔴 分层后各层容器与 _content 同坐标系，分挂的节点要写「相对 content 中心」的绝对位置。
        Vector2 basePos = tileCenter + new Vector2(0f, DiamondCenterY - SourceSize * 0.5f);
        Root.anchoredPosition = basePos;
        if (_blockRt != null) _blockRt.anchoredPosition = basePos + new Vector2(0f, BlockLift);
        if (_fogRt != null) _fogRt.anchoredPosition = basePos;
        gameObject.SetActive(true);

        if (_ground != null)
        {
            _ground.sprite = ground;
            _ground.enabled = ground != null;
            // 🔴 不可走格压暗到 72%，一眼分清哪能走
            _ground.color = cell.kind == GridCellKind.Blocked
                ? new Color(0.72f, 0.72f, 0.72f, 1f)
                : Color.white;
        }

        if (_block != null)
        {
            _block.sprite = block;
            _block.enabled = block != null;
            float s = blockScale <= 0f ? 1f : blockScale;
            _blockRt.localScale = new Vector3(s, s, 1f);
        }

        if (_icon != null)
        {
            // 🔴 阻挡格一个事件图标都不许放
            bool show = cell.kind != GridCellKind.Blocked && icon != null;
            _icon.sprite = icon;
            _icon.enabled = show;
            if (show)
            {
                _iconRt.sizeDelta = iconSize;
                _iconRt.anchoredPosition = basePos + new Vector2(0f, 5f);
                _icon.color = cell.consumed ? new Color(0.55f, 0.55f, 0.55f, 1f) : Color.white;
            }
        }

        if (_iconBg != null)
        {
            // 底框 = 图标尺寸四周各外扩 Pad，中心对齐图标；没图标的格（含阻挡格）一律不画
            bool showBg = cell.kind != GridCellKind.Blocked && icon != null;
            _iconBg.enabled = showBg;
            if (showBg)
            {
                _iconBgRt.sizeDelta = new Vector2(iconSize.x + GridIconFrame.Pad * 2f,
                                                  iconSize.y + GridIconFrame.Pad * 2f);
                _iconBgRt.anchoredPosition = basePos + new Vector2(0f, 5f + iconSize.y * 0.5f);
            }
        }

        if (_highlight != null) _highlight.enabled = false;
        ApplyFog(fog);
    }

    public void ApplyFog(GridFogState state)
    {
        if (_fog == null) return;
        if (state == GridFogState.Visible)
        {
            _fog.enabled = false;
            return;
        }
        _fog.enabled = true;
        _fog.color = state == GridFogState.Hidden
            ? new Color(0.02f, 0.02f, 0.04f, 0.94f)
            : new Color(0f, 0f, 0f, 0.45f); // 已探索·视野外：暗化 45%
    }

    public void ApplyConsumed(bool consumed)
    {
        if (_icon == null || !_icon.enabled) return;
        _icon.color = consumed ? new Color(0.55f, 0.55f, 0.55f, 1f) : Color.white;
    }

    /// <summary>选中任务的目标格脉冲高亮（alpha 由 GridMapUI.Update 每帧给）。</summary>
    public void ApplyQuestHighlight(bool on, float alpha)
    {
        if (_highlight == null) return;
        _highlight.enabled = on;
        if (on) _highlight.color = new Color(1f, 0.9f, 0.3f, Mathf.Clamp01(alpha) * 0.75f);
    }

    /// <summary>回收到池：解除绑定并隐藏，不销毁节点。</summary>
    public void Recycle()
    {
        _col = -1;
        _row = -1;
        if (_ground != null) _ground.enabled = false;
        if (_block != null) _block.enabled = false;
        if (_icon != null) _icon.enabled = false;
        if (_iconBg != null) _iconBg.enabled = false;
        if (_fog != null) _fog.enabled = false;
        if (_highlight != null) _highlight.enabled = false;
        gameObject.SetActive(false);
    }

    // 🔴 层内排序出口：各方法只在自己的层容器里调，不跨层；GridMapUI.SortTilesByLayer 统一调度。
    public void SiblingLastGround() { if (Root != null) Root.SetAsLastSibling(); }
    public void SiblingLastBlock() { if (_blockRt != null) _blockRt.SetAsLastSibling(); }
    public void SiblingLastIcon()
    {
        if (_iconBgRt != null) _iconBgRt.SetAsLastSibling(); // 底框先画
        if (_iconRt != null) _iconRt.SetAsLastSibling();     // 图标压在底框上
    }
    public void SiblingLastFog() { if (_fogRt != null) _fogRt.SetAsLastSibling(); }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (_col < 0 || _row < 0) return;
        if (_owner != null) _owner.OnTileClicked(_col, _row);
    }
}
