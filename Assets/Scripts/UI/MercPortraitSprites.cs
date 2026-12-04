using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// 佣兵头像/立绘统一加载：H001~H024、C001~C004、player，以及剧情 NPC（前台/会长）。
/// 头像唯一加载点 Resources/Icons/MercHead、立绘唯一加载点 Resources/Icons/MercStand
///（2026-12-04 去重，两处 Art 暂存区均已删，编辑器回退一并去掉）。
/// </summary>
public static class MercPortraitSprites
{
    static readonly Dictionary<string, Sprite> HeadCache = new Dictionary<string, Sprite>();
    static readonly Dictionary<string, Sprite> StandCache = new Dictionary<string, Sprite>();

    // 【2026-10-23 主人拍板】ID 解析（NormalizeHireId / ResolveHireId / 别名表）已收口到
    // MercRosterDefs，本类只负责按 hireId 取图，不再自己解析 —— 别在这里补第二份。

    public static Sprite GetHead(string hireIdOrAssetId)
    {
        string hireId = MercRosterDefs.ResolveHireId(hireIdOrAssetId) ?? hireIdOrAssetId;
        if (string.IsNullOrEmpty(hireId)) return null;
        if (HeadCache.TryGetValue(hireId, out var cached) && cached != null)
            return cached;

        // 【2026-12-04 头像去重】头像唯一加载点 = Resources/UI/Icons/MercHead（原 Art/UI/Icons/佣兵头像
        // 暂存区已删，编辑器回退一并去掉）。缺图露白框报错，不回退美术源。
        Sprite sp = LoadFromResources(ContentPaths.Icons.MercHead, hireId);
        if (sp == null)
            DeviceParity.ReportMissing(ContentPaths.Icons.MercHead + "/" + hireId, "佣兵头像");
        if (sp != null)
            HeadCache[hireId] = sp;
        return sp;
    }

    public static Sprite GetStand(string hireIdOrAssetId)
    {
        string hireId = MercRosterDefs.ResolveHireId(hireIdOrAssetId) ?? MercRosterDefs.NormalizeHireId(hireIdOrAssetId) ?? hireIdOrAssetId;
        if (string.IsNullOrEmpty(hireId)) return null;
        if (StandCache.TryGetValue(hireId, out var cached) && cached != null)
            return cached;

        // 【2026-12-04 立绘去重】立绘唯一加载点 = Resources/UI/Icons/MercStand（原 Art/UI/Icons/佣兵立绘
        // 暂存区已删，编辑器回退一并去掉）。缺图露白框报错，不回退美术源。
        Sprite sp = null;
        // 老板娘专属立绘在 Resources/Art/UI/Tavern/，不在 MercStand 目录（2026-10-15 接上）
        if (sp == null && hireId == "landlady")
            sp = LoadFromResources("UI/Art/Tavern", "酒吧老板娘");
        if (sp == null)
            sp = LoadFromResources(ContentPaths.Icons.MercStand, hireId);
        if (sp == null)
            DeviceParity.ReportMissing(
                hireId == "landlady" ? "UI/Art/Tavern/酒吧老板娘" : ContentPaths.Icons.MercStand + "/" + hireId,
                "佣兵立绘");
        if (sp != null)
            StandCache[hireId] = sp;
        return sp;
    }

    public static void ClearCache()
    {
        HeadCache.Clear();
        StandCache.Clear();
    }

    static Sprite LoadFromResources(string folder, string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        string path = folder + "/" + id;
        var sp = Resources.Load<Sprite>(path);
        if (sp != null) return sp;
        var all = Resources.LoadAll<Sprite>(path);
        if (all != null && all.Length > 0) return all[0];
        var tex = Resources.Load<Texture2D>(path);
        return SpriteFromTexture(tex, id);
    }

    static Sprite SpriteFromTexture(Texture2D tex, string name)
    {
        if (tex == null || tex.width < 2 || tex.height < 2) return null;
        var made = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        made.name = name;
        return made;
    }

}
