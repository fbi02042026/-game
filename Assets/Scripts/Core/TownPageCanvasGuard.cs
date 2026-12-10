using UnityEngine;

/// <summary>
/// 【2026-12-10 加载/层级优化】把嵌进大厅子页里的嵌套 Canvas 压平为父 Canvas 的普通层级。
/// 单一职责：只改 Canvas.overrideSorting，不动节点、不动美术、不动 prefab。
///
/// 背景：BattleUI_New 根 Canvas 由 TownPageCanvas 在嵌套时销毁，但内部仍有 5 个
/// overrideSorting=1 的嵌套 Canvas（SkillUI 955 / SkillUI1 955 / BossBar 950 /
/// BackpackPanel 20 / MercJoinBanner 995）。主大厅 Canvas 的 sortingOrder=0，
/// TownSharedChrome.RaiseSharedChrome 只做 SetAsLastSibling，压不过这些 override。
/// 关掉 overrideSorting 后它们继承父 Canvas，底栏作为后出现的兄弟节点自然盖在上面。
/// </summary>
public static class TownPageCanvasGuard
{
    /// <summary>只处理本页自身的嵌套 Canvas；根 Canvas 由 TownPageCanvas 负责，不在此处理。</summary>
    public static void FlattenNestedCanvases(GameObject pageRoot)
    {
        if (pageRoot == null) return;

        var canvases = pageRoot.GetComponentsInChildren<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
        {
            var canvas = canvases[i];
            if (canvas == null || canvas.transform == pageRoot.transform) continue;
            if (!canvas.overrideSorting) continue;
            canvas.overrideSorting = false;
        }
    }
}
