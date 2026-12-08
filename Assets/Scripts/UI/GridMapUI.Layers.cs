using UnityEngine;

/// <summary>
/// 格子地图的分层容器：地面 / 装饰 / 图标 / 迷雾各挂独立 RectTransform，
/// 层间用固定兄弟顺序（层内仍按 col+row 深度排序），
/// 使装饰整层压在地面之上——前排地面不再截断后排装饰的根部（2026-12-02 主人示例图口径）。
/// <para>🔴 点击热区 Ground 仍留在 GridTile 节点下（父级是 LayerGround），
/// 这样 PointerClick 仍能冒泡到 GridMapTile；装饰 / 图标 / 迷雾移到各自层后 raycastTarget=false，不拦点击。</para>
/// <para>🔴 圆点层（LayerDots）在 Icon 与 Actor 之间：路径圆点贴地不压棋子；角色层（LayerActor）挂玩家棋子。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>【2026-12-08 主人「云托着地块」】岛外云：挂在 content 最底层、地面层之前。</summary>
    GridMapIslandCloud _islandCloud;
    RectTransform _groundLayer;
    RectTransform _blockLayer;
    RectTransform _iconLayer;
    /// <summary>【2026-12-07 地块小怪】可见怪层：在小生物之上、迷雾之下（雾层天然压暗/遮住未探索格）。</summary>
    RectTransform _monsterLayer;
    RectTransform _dotLayer;
    RectTransform _actorLayer;
    RectTransform _fogLayer;

    /// <summary>在 _content 下按 岛外云→地面→装饰→图标→迷雾→圆点→角色 的顺序建层；点击标记层随后置最上。
    /// 【2026-12-06 主人反馈「移动的时候的路线还是没有」】圆点层移到迷雾层之上：
    /// 原顺序圆点在迷雾下方，前方未探索格的圆点被迷雾遮住看不见。</summary>
    void BuildLayerContainers()
    {
        _islandCloud = GridMapIslandCloud.Create(_content, 0);   // 最底层：先画云，再画地块
        _groundLayer = MakeLayer("LayerGround");
        _blockLayer = MakeLayer("LayerBlock");
        _iconLayer = MakeLayer("LayerIcon");
        _critterLayer = MakeLayer("LayerCritter");   // 【2026-12-03 小生物】图标之上、圆点之下：贴地跑动不压棋子
        _monsterLayer = MakeLayer("LayerMonster");   // 【2026-12-07 地块小怪】小生物之上、迷雾之下
        _fogLayer = MakeLayer("LayerFog");
        _dotLayer = MakeLayer("LayerDots");
        _actorLayer = MakeLayer("LayerActor");
    }

    RectTransform MakeLayer(string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(_content, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;
        return rt;
    }

    /// <summary>层内按 (col+row) 升序排：同层内前排压后排；层间顺序由建层顺序固定，不再混排。</summary>
    void SortTilesByLayer()
    {
        _active.Sort(SortByDepth);
        for (int i = 0; i < _active.Count; i++) _active[i].SiblingLastGround();
        for (int i = 0; i < _active.Count; i++) _active[i].SiblingLastBlock();
        for (int i = 0; i < _active.Count; i++) _active[i].SiblingLastIcon();
        for (int i = 0; i < _active.Count; i++) _active[i].SiblingLastFog();
    }
}
