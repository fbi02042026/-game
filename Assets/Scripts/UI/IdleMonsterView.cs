using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机怪物视图（2026-12-09 任务2）：纯代码生成，不改 prefab、不新增场景节点结构。
/// <para>数据源 = ConfigManager.GetWaveMonsterPool(当前章, 挂机层数)（2026-12-09 任务5：层数轴替代章内关号），过滤 Boss 与精英；</para>
/// <para>图源 = AdventureUI.LoadMonsterSprite（现有 Resources.Load 唯一出口），缺图静默隐藏 + LogError。</para>
/// <para>同时给 IdleFloatText 提供怪物锚点；不依赖战斗相机。</para>
/// </summary>
public class IdleMonsterView : MonoBehaviour
{
    /// <summary>最多展示几只（按层数取池子前几只）。2026-12-09 任务2 固定值。</summary>
    const int MaxShow = 4;
    /// <summary>图标横向间距 / 尺寸（屏幕 UI 像素，2026-12-09 任务2）。</summary>
    const float Spacing = 120f;
    const float IconSize = 96f;

    readonly List<RectTransform> _anchors = new List<RectTransform>();
    readonly List<Image> _images = new List<Image>();
    int _lastChapter = -1;
    int _lastLayer = -1;
    bool _built;

    /// <summary>挂机飘字取锚点；索引越界返回 null（无怪就静默不出飘字）。</summary>
    public RectTransform GetAnchor(int index)
    {
        if (index < 0 || index >= _anchors.Count) return null;
        return _anchors[index];
    }

    public int AnchorCount => _anchors.Count;

    void Awake()
    {
        BuildIfNeeded();
        Refresh();
    }

    void BuildIfNeeded()
    {
        if (_built) return;
        _built = true;
        // 代码生成挂机怪物图标槽（父节点 = IdleDriver 所在物体，运行时 AddComponent，不落 prefab）
        for (int i = 0; i < MaxShow; i++)
        {
            var go = new GameObject("IdleMonster_" + i, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2((i - (MaxShow - 1) * 0.5f) * Spacing, -150f);
            rt.sizeDelta = new Vector2(IconSize, IconSize);
            var img = go.GetComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            go.SetActive(false);
            _anchors.Add(rt);
            _images.Add(img);
        }
    }

    /// <summary>章节或挂机层数变化才重建图标，避免每秒刷 UI；由 IdleDriver.Update 调用。</summary>
    public void TickRefresh()
    {
        int chapter = MainQuestSystem.CurrentChapter();
        // 【2026-12-09 任务5】怪物池取参从「章内关号」改为挂机层数（独立轴，不喂主线进度）
        int layer = IdleLayerDefs.LayerOf(IdleBattleSimulator.TotalKills);
        if (chapter == _lastChapter && layer == _lastLayer) return;
        _lastChapter = chapter;
        _lastLayer = layer;
        Refresh();
    }

    /// <summary>按挂机层数刷新怪物图（池子按 minWave 排序，取前几只）。</summary>
    public void Refresh()
    {
        BuildIfNeeded();
        var cfg = ConfigManager.Instance;
        if (cfg == null)
        {
            Debug.LogError("[IdleMonsterView] ConfigManager 为空，怪物图不显示（不兜底）");
            HideAll();
            return;
        }

        int chapter = MainQuestSystem.CurrentChapter();
        // 【2026-12-09 任务5】层数轴：击杀推进层数（TotalKills / KillsPerLayer）；取池按每章 10 关循环映射回章内关号 0..9，池子恒非空
        int layer = IdleLayerDefs.LayerOf(IdleBattleSimulator.TotalKills);
        var pool = cfg.GetWaveMonsterPool(chapter, layer % GameConfig.STAGES_PER_CHAPTER);
        int shown = 0;
        if (pool != null)
        {
            for (int i = 0; i < pool.Count && shown < MaxShow; i++)
            {
                var m = pool[i];
                // 【2026-12-09 任务2 口径上报】MonsterConfig 没有 isElite 字段（Config/MonsterConfig.cs:9-35），
                // 精英是关卡/波次属性（ActProgressionDefs.TypeOfStage），怪物表里无怪物级精英标记；
                // 故按「非 Boss 标记 + 非 Boss 精灵编号（10/11/12）」过滤，不另造精英字段。
                if (m == null || m.isBoss || m.spriteIndex >= GameConfig.BOSS_SPRITE_START) continue;
                Sprite sp = AdventureUI.LoadMonsterSprite(m);
                if (sp == null)
                {
                    Debug.LogError("[IdleMonsterView] 怪物图缺失：" + (m.id ?? "?") + "，已隐藏该槽（不兜底）");
                    continue;
                }
                _images[shown].sprite = sp;
                _images[shown].color = Color.white;
                _anchors[shown].gameObject.SetActive(true);
                shown++;
            }
        }
        for (int i = shown; i < MaxShow; i++) _anchors[i].gameObject.SetActive(false);
    }

    void HideAll()
    {
        for (int i = 0; i < _anchors.Count; i++) _anchors[i].gameObject.SetActive(false);
    }
}
