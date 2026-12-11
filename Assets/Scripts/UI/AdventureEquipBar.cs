using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 冒险页「常驻装备栏」——绑定主人手摆在 BattleUI_New 预制体根下的 <c>changzhuzhuangbei</c> 节点
/// （战斗同款 6 槽：主手/副手/头/胸/手/脚，各带 ItemIcon + Text 部位名）。
///
/// <para>与 <see cref="CharacterEquipBar"/> 同数据口径：局外真源 = <c>SaveData.legacyEquipPool</c>
/// （带出件，按当前职业过滤、同槽取最后一件），没带出的槽回退该职业起步套
/// （<c>PlayerJobDefs.CreateStarterEquipForDisplay</c>，主手/副手）。只读展示，不写背包。</para>
///
/// <para>绑定照战斗 <c>BindEquipQuickSlots</c> 口径：抓槽位节点、记下美术占位图（空槽还原）、
/// ItemIcon 层填装备图标。不碰预制体文件。槽下「Text (Legacy)」部位名运行时隐藏
/// （战斗 EquipQuickSlotUI / 角色页同口径）。</para>
///
/// <para>刷新时机：<see cref="AdventureBattlePage.ShowPage"/> 每次开页刷一次
/// （带出装备 / 邮件领装后重开页即见最新）。不做点击交互（详情弹窗属角色页口径，是否要主人另拍）。</para>
public static class AdventureEquipBar
{
    struct SlotDef { public string name; public EquipSlotType slot; }

    static readonly SlotDef[] SlotDefs =
    {
        new SlotDef { name = "主手", slot = EquipSlotType.MainHand },
        new SlotDef { name = "副手", slot = EquipSlotType.OffHand },
        new SlotDef { name = "头",   slot = EquipSlotType.Head },
        new SlotDef { name = "胸",   slot = EquipSlotType.Chest },
        new SlotDef { name = "手",   slot = EquipSlotType.Hands },
        new SlotDef { name = "脚",   slot = EquipSlotType.Feet },
    };

    class SlotView
    {
        public Transform root;
        public EquipSlotType slot;  // 该视图对应的槽位（缺槽时 _slots 与 SlotDefs 不再按下标对齐）
        public Image icon;         // 图标层（美术 ItemIcon 子节点，回退槽自身 Image）
        public Sprite placeholder; // 美术占位图（空槽还原）
    }

    static readonly List<SlotView> _slots = new List<SlotView>();
    static bool _bound;

    /// <summary>开页时调用：绑定（幂等）+ 按当前职业刷一次装备。</summary>
    public static void EnsureInPage(Transform pageRoot)
    {
        if (pageRoot == null) return;
        if (!_bound) Bind(pageRoot);
        Refresh();
    }

    static void Bind(Transform pageRoot)
    {
        _slots.Clear();
        var bar = UiFind.Deep(pageRoot, "changzhuzhuangbei");
        if (bar == null)
        {
            Debug.LogError("[AdventureEquipBar] 找不到 changzhuzhuangbei 节点，常驻装备栏未绑定（请核对节点名）");
            return;
        }

        for (int i = 0; i < SlotDefs.Length; i++)
        {
            var t = UiFind.Deep(bar, SlotDefs[i].name);
            if (t == null)
            {
                Debug.LogError($"[AdventureEquipBar] changzhuzhuangbei 下找不到槽「{SlotDefs[i].name}」，该槽未绑定");
                continue;
            }

            var view = new SlotView { root = t, slot = SlotDefs[i].slot };
            view.icon = ResolveSlotIcon(t);
            view.placeholder = view.icon != null ? view.icon.sprite : null;

            // 槽下「Text (Legacy)」部位名运行时隐藏（战斗 / 角色页同口径，不动预制体）
            for (int c = 0; c < t.childCount; c++)
            {
                var child = t.GetChild(c);
                if (child.name == "Text (Legacy)")
                {
                    var label = child.GetComponent<Text>();
                    if (label != null) label.gameObject.SetActive(false);
                }
            }
            _slots.Add(view);
        }
        _bound = true;
    }

    /// <summary>照战斗 ResolveSlotIcon：优先美术摆的 ItemIcon/icon/Icon 子节点，回退槽自身 Image。</summary>
    static Image ResolveSlotIcon(Transform slotRoot)
    {
        if (slotRoot == null) return null;
        for (int i = 0; i < slotRoot.childCount; i++)
        {
            var c = slotRoot.GetChild(i);
            if (c.name.Equals("ItemIcon", System.StringComparison.OrdinalIgnoreCase)
                || c.name.Equals("icon", System.StringComparison.OrdinalIgnoreCase)
                || c.name.Equals("Icon", System.StringComparison.OrdinalIgnoreCase))
            {
                var img = c.GetComponent<Image>();
                if (img != null)
                {
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                    return img;
                }
            }
        }
        return slotRoot.GetComponent<Image>();
    }

    /// <summary>当前职业带出的穿戴件，按 6 槽归位（只读）。同槽多件取最后一件，与进战注入一致。</summary>
    static Dictionary<EquipSlotType, EquipInstance> BuildPersistentSlots()
    {
        var map = new Dictionary<EquipSlotType, EquipInstance>();
        var pool = SaveSystem.Instance?.Data?.legacyEquipPool;
        if (pool == null) return map;
        int jobInt = (int)PlayerJobDefs.GetSelected();
        for (int i = 0; i < pool.Count; i++)
        {
            var rec = pool[i];
            if (rec == null || rec.job != jobInt) continue;
            var inst = PersistentEquipConverter.FromPersistent(rec);
            if (inst == null) continue;   // 还原失败已由转换器 LogError，跳过该件
            map[WeaponLoadoutRules.ResolveLogicalSlot(inst)] = inst;
        }
        return map;
    }

    static void Refresh()
    {
        if (!_bound || _slots.Count == 0) return;
        var persistent = BuildPersistentSlots();
        var kit = GetStarterKit();

        for (int i = 0; i < _slots.Count; i++)
        {
            var sv = _slots[i];
            EquipInstance eq = null;
            if (!persistent.TryGetValue(sv.slot, out eq) || eq == null)
                eq = sv.slot == EquipSlotType.MainHand ? kit[0]
                   : sv.slot == EquipSlotType.OffHand ? kit[1]
                   : null;   // 起步无护甲 → 头/胸/手/脚空槽
            BindSlot(sv, eq);
        }
    }

    /// <summary>当前职业起步套缓存（主手/副手，副手仅剑盾有盾）——与角色页同一唯一出口。</summary>
    static EquipInstance[] _kitCache;
    static PlayerJobId _kitJob;
    static EquipInstance[] GetStarterKit()
    {
        var job = PlayerJobDefs.GetSelected();
        if (_kitCache != null && _kitJob == job) return _kitCache;
        var arr = new EquipInstance[2];
        arr[0] = PlayerJobDefs.CreateStarterEquipForDisplay(job, offHand: false);
        arr[1] = PlayerJobDefs.CreateStarterEquipForDisplay(job, offHand: true);
        _kitCache = arr;
        _kitJob = job;
        return arr;
    }

    /// <summary>照 EquipQuickSlotUI.Bind 口径：有装上 icon；空槽还原占位图。</summary>
    static void BindSlot(SlotView sv, EquipInstance item)
    {
        if (sv.icon == null) return;
        bool has = item != null;
        if (has)
        {
            item.template?.ResolveIcon();
            if (item.icon == null && item.template != null)
                item.icon = item.template.icon ?? EquipIcons.Get(item.template.iconFileName);
        }
        bool showIcon = has && item.icon != null;
        sv.icon.gameObject.SetActive(true);
        sv.icon.preserveAspect = true;
        sv.icon.sprite = showIcon ? item.icon : sv.placeholder;
        sv.icon.enabled = sv.icon.sprite != null;
    }
}
