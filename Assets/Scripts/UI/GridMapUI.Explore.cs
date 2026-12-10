using UnityEngine;

/// <summary>
/// GridMapUI「野外探索层」分片（2026-12-03 主人口径，参考剑与远征2）：
/// 采集散点拾取 + 游荡怪表现 + 探索度里程碑 + 单格图标重绑。
/// <para>· 星光图标运行时生成（与 GenerateDotSprite / GridIconFrame 同口径，不新增美术文件）；</para>
/// <para>· 拾取奖励全走现有出口（ResourceWallet），toast 用 Plain 口径不打断走位；</para>
/// <para>🔴 不动美术排版、不建新 UI 节点：探索度挂在时段文本同一行。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>
    /// 这一格画什么图标：游荡怪蹲着 → 精英图标；宝箱 → 不画（【2026-12-03 宝箱效果】
    /// tile 旧图标由生物层的新插画实体替代，带静立/摇晃/开启动画，开过的箱子实体消失）；其余走岔路暗示。
    /// </summary>
    GridCellKind IconKindOf(int idx)
    {
        if (_run != null && _run.WanderIconAt(idx)) return GridCellKind.Elite;
        if (_run != null && _run.Data.cells[idx].kind == GridCellKind.Chest) return GridCellKind.Walkable;   // 宝箱实体化
        if (_run == null) return GridCellKind.Walkable;   // 无图数据时给不出图标，按无图标兜底
        return HintKindOf(_run.Data, idx, _run.Data.cells[idx]);
    }

    /// <summary>探索度 0~100：迷雾已揭格数 / 全图格数（迷雾只增不减，走得多揭得多）。</summary>
    int ExplorePercent()
    {
        if (_fog == null || _run == null || _run.Data.cells.Length == 0) return 0;
        return _fog.CountExplored() * 100 / _run.Data.cells.Length;
    }

    /// <summary>
    /// 单格图标重绑唯一出口：把该格 tile 回池再让 RefreshVisibleTiles 重绑。
    /// 开箱 / 拾取 / 游荡怪挪位 / 绕开精英后调，图标立刻消失或搬家，不用等滚出视口。
    /// </summary>
    void RebindTileAt(int idx)
    {
        if (_run == null || idx < 0 || idx >= _run.Data.cells.Length) return;
        int cols = _run.Data.cols;
        int col = idx % cols;
        int row = idx / cols;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i].Col != col || _active[i].Row != row) continue;
            _active[i].Recycle();
            _pool.Add(_active[i]);
            _active.RemoveAt(i);
            _activeIndices.Remove(idx);
            break;
        }
        RefreshVisibleTiles();
    }

    /// <summary>
    /// 采集散点拾取（2026-12-08 主人拍板扩六类）：金币 49% / 体力补给包 20% / 徽记 13% /
    /// 礼物 7% / 钻石 3% / 抽奖币 8%（1~2 枚，骰子抽奖专用）。掷点源 = 格索引 + seed + 章节号派生
    /// （与宝箱同口径），同 seed 同图同奖励（礼物走 MercFavorSystem 自带随机，口径同副本）。
    /// 🔴 不弹模态窗：toast 照发即可，别打断乱逛的节奏。
    /// </summary>
    void GrantSpotReward(int idx)
    {
        if (_run == null) return;
        GridMapData data = _run.Data;
        int region = ClampRegion(GridMapDefs.RegionOf(data, idx));
        var roll = new System.Random(unchecked(idx * 397 ^ _run.Seed ^ _run.ChapterId * 7919));
        int pick = roll.Next(100);
        if (pick < 49)
        {
            int[] baseGold = { 10, 15, 22, 30, 40 };
            int gold = baseGold[region] + roll.Next(0, baseGold[region] / 2 + 1);
            // 【2026-12-08 主人「离怪近的可以好点」】生成器把靠怪(≤2格)的金币格 variant 标 1：
            // 这里金币 ×1.5，冒险靠近危险才有甜头；其余分支不受影响。
            if (data.Get(idx % data.cols, idx / data.cols).variant == 1) gold = Mathf.RoundToInt(gold * 1.5f);
            ResourceWallet.Add(ResourceWallet.ResourceType.Gold, gold, save: true, notify: true);
            string[] quips =
            {
                "草丛里抠出 " + gold + " 金币！",
                "地上捡的，别嫌少：" + gold + " 金币",
                "嘿，是钱！+" + gold,
                "路过顺手薅的：" + gold + " 金币",
            };
            UIManager.Instance?.ShowToast(quips[roll.Next(quips.Length)]);
        }
        else if (pick < 69)
        {
            int sp = 8 + roll.Next(7);
            ResourceWallet.Add(ResourceWallet.ResourceType.Stamina, sp);
            UIManager.Instance?.ShowToast("捡到个小补给包，体力 +" + sp);
        }
        else if (pick < 82)
        {
            // 徽记：6 职业等权（真源 MercGrowInventory.BadgeJobKeys），90% 普通档 / 10% 稀有档。
            string jobKey = MercGrowInventory.BadgeJobKeys[roll.Next(MercGrowInventory.BadgeJobKeys.Length)];
            string tier = roll.Next(10) == 0 ? "稀有" : "普通";
            MercGrowInventory.Add(MercGrowInventory.BadgeId(jobKey, tier), 1);
            SaveSystem.Instance?.Save();
            UIManager.Instance?.ShowToast("获得 " + jobKey + "徽记 ×1");
        }
        else if (pick < 89)
        {
            // 礼物：唯一出口 MercFavorSystem.GrantRandomGift（普通品质，toast 自己弹）。
            MercFavorSystem.GrantRandomGift(commonOnly: true);
        }
        else if (pick < 92)
        {
            // 钻石：少量 1~2 颗，走 ResourceWallet（埋点/溢出邮件/Toast 自带）。
            int dia = 1 + roll.Next(2);
            ResourceWallet.Add(ResourceWallet.ResourceType.Diamond, dia, save: true, notify: true);
        }
        else
        {
            // 【2026-12-10 主人拍板】探索币（骰子抽奖/赌坊专用）：1~2 枚，只在地图获取与使用。
            // 与挂机抽奖币 SlotCoin 分开，两边不通用。
            int coins = 1 + roll.Next(2);
            ResourceWallet.Add(ResourceWallet.ResourceType.Mileage, coins, save: true, notify: true);
            UIManager.Instance?.ShowToast("捡到 " + coins + " 枚探索币！");
        }
        _run.ConsumeCell(idx);
        RebindTileAt(idx);
    }

    /// <summary>游荡怪挪窝：旧格新格图标重画；是"逃跑"就补一句人话。</summary>
    void OnWanderRelocatedUi(int oldIdx, int newIdx, bool fled)
    {
        if (oldIdx >= 0) RebindTileAt(oldIdx);
        if (newIdx >= 0) RebindTileAt(newIdx);
        if (!fled || _run == null) return;
        string msg;
        if (_run.WanderTired) msg = "它跑不动了，蹲在那直喘气——上！";
        else if (_run.WanderFleeCount == 1) msg = "那家伙撒腿就跑，追！";
        else msg = "又跑了！堵住那头，包抄！";
        UIManager.Instance?.ShowToast(msg);
    }

    /// <summary>探索度里程碑：30% → 40 金、60% → 80 金、90% → 150 金，一次性。</summary>
    void OnExploreMilestoneUi(int gate)
    {
        int gold = gate >= 90 ? 150 : gate >= 60 ? 80 : 40;
        ResourceWallet.Add(ResourceWallet.ResourceType.Gold, gold, save: true, notify: true);
        UIManager.Instance?.ShowToast("探索度 " + gate + "%！奖励金币 ×" + gold);
    }

    /// <summary>
    /// 采集点图标：金色四角星光，64×64 运行时生成（圆点/底框同口径，不新增美术文件）。
    /// 故意比普通事件图标小一档，读作"小捡拾"，不跟宝箱/事件抢视线。
    /// </summary>
    void InitSpotIcon()
    {
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[size * size];
        float c = (size - 1) * 0.5f;
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / r;
                float dy = (y - c) / r;
                float adx = Mathf.Abs(dx);
                float ady = Mathf.Abs(dy);
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float dd = adx + ady;
                // 白心（圆核）+ 四角光芒（贴轴细、沿菱形距离衰减）
                float core = 1f - Mathf.SmoothStep(0.10f, 0.50f, d);
                float cross = 1f - Mathf.SmoothStep(0.00f, 0.13f, Mathf.Min(adx, ady));
                float fade = 1f - Mathf.SmoothStep(0.50f, 1.0f, dd);
                float a = Mathf.Max(core, cross * fade);
                Color gold = new Color(1f, 0.82f, 0.32f, a);
                Color white = new Color(1f, 0.97f, 0.86f, a);
                px[y * size + x] = Color.Lerp(gold, white, core);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        _spotIcon = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        _icons[GridCellKind.Spot] = _spotIcon;
        _iconSizes[GridCellKind.Spot] = new Vector2(52f, 52f);
    }

    Sprite _spotIcon;
}
