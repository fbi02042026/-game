using UnityEngine;

/// <summary>
/// 挂机页场景层（2026-12-11）—— 把战斗同款视差地面搬过来。
///
/// 主人明确：「map 下面的 1 节点就是地面，可以像战斗那种循环」。
/// 所以这里不造任何新图：直接复用挂在 map 上的 ParallaxBackground（战斗由
/// AutoGameInitializer.EnsureParallaxOnMaproot 运行时装配，挂机页没有那一步），
/// 把驱动源从 Hero.Instance 换成「舞台累计推进距离」，滚动公式与战斗一字不差。
///
/// 单一职责：只装配背景层 + 转发推进量。不碰单位、不碰演出、不碰数值。
/// </summary>
public sealed class IdleStageScenery
{
    ParallaxBackground _parallax;
    float _advance;

    public ParallaxBackground Parallax => _parallax;

    /// <summary>在挂机页根节点下装配地图视差。返回是否就绪（缺 map 直接报错，不静默）。</summary>
    public bool Build(Transform pageRoot)
    {
        if (pageRoot == null)
        {
            Debug.LogError("[IdleStageScenery] pageRoot 为空，背景未装配");
            return false;
        }

        Transform map = pageRoot.Find("map");
        if (map == null)
        {
            Debug.LogError("[IdleStageScenery] 挂机页缺 map 节点，背景未装配（检查 prefab 结构）");
            return false;
        }

        _parallax = map.GetComponent<ParallaxBackground>();
        if (_parallax == null) _parallax = map.gameObject.AddComponent<ParallaxBackground>();

        // 与战斗同口径：中景 2 / 远景 3 隐藏，只用近景「1」（拼接单元，自带镜像子图）。
        _parallax.hideMidBackLayers = true;
        _parallax.SetLayerRoot(map);
        // 推进量来源：舞台每帧 Drive 进来；同量纲（世界单位）→ 同一套 MoveLayer。
        _parallax.SetDeltaProvider(() => _advance);

        Debug.Log("[IdleStageScenery] map 视差已装配 root=" + map.name +
                  (map.GetComponent<ParallaxBackground>() != null ? "（复用已有组件）" : "（运行时新增）"));
        return true;
    }

    /// <summary>每帧由舞台传入累计推进距离（世界单位）。波间不停，停下来也不回位。</summary>
    public void Drive(float advanceWorld)
    {
        _advance = advanceWorld;
    }

    /// <summary>把背景推进量对齐到指定值（重建/重进场时用，避免跳一下）。</summary>
    public void Rebase(float advanceWorld)
    {
        _advance = advanceWorld;
    }
}
