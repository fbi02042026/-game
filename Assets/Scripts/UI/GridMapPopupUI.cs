using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图三套弹窗的运行时出口（2026-12-05 主人拍板「方式 B · Editor 生成 prefab」）：
/// prefab 由 GridMapPopupBuilder 生成到 Resources/Prefabs/Town/，本类按路径实例化，
/// **只填文案/图标/回调与内容自适应长高**——排版真值全在 prefab（铁律 20：代码不写布局尺寸）。
/// <para>· <see cref="ShowQuest"/> 任务卡（Story/SideQuest 点击弹，绿「前往」）；</para>
/// <para>· <see cref="ShowLeader"/> 首领确认窗（精英/Boss/可选/必打，灰「关闭」+橙「过去打」，非战斗变体文案「过去看看」）；</para>
/// <para>· <see cref="ShowScroll"/> 卷轴告知窗（事件/商店/休息等踩上告知，金对勾钮）。</para>
/// <para>层级 GameConfig.UiSort.TownConfirm(910)；点暗底/关闭钮 = 关窗；主按钮 = 先关窗再回调（与 StaminaConfirmPopup 同序）。</para>
/// 🔴 prefab 未生成（主人还没跑菜单）时退回 StaminaConfirmPopup 通用窗保证流程不中断，并 LogError 喊出来（铁律 14）。
/// </summary>
public static class GridMapPopupUI
{
    const string QuestCardPath = "Prefabs/Town/GridMapQuestCard";
    const string LeaderPath = "Prefabs/Town/GridMapLeaderConfirm";
    const string ScrollPath = "Prefabs/Town/GridMapScrollNotice";

    // 素材资源目录（弹窗素材 guid 为团结签发的 56 字符串，prefab 引用必 Missing——
    // 铁律 16：56 字符一律不管，运行时按路径加载赋图，不依赖 prefab sprite 引用）
    const string ArtDir = "UI/Art/格子地图/弹窗/";

    /// <summary>节点名 → 素材文件名（不含扩展名）。Spawn 后按此表路径加载赋图。</summary>
    static readonly System.Collections.Generic.Dictionary<string, string> ArtByNode = new()
    {
        { "Top", "popup_panel_top" }, { "Mid", "popup_panel_mid" }, { "Bottom", "popup_panel_bottom" },
        { "CloseX", "popup_close_x" }, { "Ribbon", "popup_title_ribbon" },
        { "Divider", "popup_divider_line" },
        { "BtnGo", "popup_btn_green" }, { "BtnClose", "popup_btn_gray" },
        { "BtnFight", "popup_btn_orange" }, { "BtnCheck", "popup_btn_gold" },
        { "Check", "popup_check" }, { "AvatarFrame", "popup_event_frame" },
        { "ScrollBody", "popup_scroll_body" }, { "BadgeAlert", "popup_badge_alert" },
        { "EventFrame", "popup_event_frame" },
    };

    // 内容自适应：正文默认按 2 行排版（prefab 里 Body 高 68），行数变了只长高、元素不挤压
    const float QuestBodyDefaultH = 68f;
    const float LeaderBodyDefaultH = 68f;
    const float ScrollBodyDefaultH = 62f;
    const float QuestPanelMinH = 440f;
    const float LeaderPanelMinH = 560f;
    const float ScrollMinH = 300f;

    /// <summary>任务卡：title ≤6 字、body ≤2 行×14 字；stones/gold 为 0 时奖励行显示里程碑说明。</summary>
    public static void ShowQuest(string title, string body, int stones, int gold, Action onGo = null)
    {
        var go = Spawn(QuestCardPath, "GridMapQuestCard");
        if (go == null)
        {
            StaminaConfirmPopup.ShowNotice(title, body, "知道了", onGo);
            return;
        }
        var t = FindText(go, "Title"); if (t != null) t.text = title ?? "";
        var b = FindText(go, "Body"); if (b != null) b.text = body ?? "";
        var r = FindText(go, "Reward");
        if (r != null)
        {
            r.text = stones > 0 || gold > 0
                ? "<color=#F8D570>奖励：</color><color=#E7E4EF>"
                  + (stones > 0 ? "天赋石 ×" + stones + "　" : "")
                  + (gold > 0 ? "金币 ×" + gold : "")
                  + "</color>"
                : "奖励：随章节里程碑里程序释放";
        }
        FitToBody(go, "Panel", "Mid", "Body", "Divider", "Reward", b,
                  QuestBodyDefaultH, QuestPanelMinH);
        Wire(go, null);
        WirePrimary(go, "BtnGo", onGo);
    }

    /// <summary>
    /// 首领确认窗：isBattle=true 显示战力行 + 「过去打」；false 隐藏战力行 + 「过去看看」。
    /// powerText = 玩家战力数字串（"3400"）；null/空 = 不显示战力行。
    /// icon = 首领/精英头像（Events 图标），null 时隐藏头像槽。
    /// </summary>
    public static void ShowLeader(string title, string body, string powerText, Sprite icon,
        bool isBattle, Action onFight = null, Action onClose = null)
    {
        var go = Spawn(LeaderPath, "GridMapLeaderConfirm");
        if (go == null)
        {
            StaminaConfirmPopup.ShowChoice(title, body, isBattle ? "过去打" : "过去看看", "先不去",
                onFight, onClose);
            return;
        }
        var t = FindText(go, "Title"); if (t != null) t.text = title ?? "";
        var b = FindText(go, "Body"); if (b != null) b.text = body ?? "";
        var p = FindText(go, "Power");
        if (p != null)
        {
            bool show = !string.IsNullOrEmpty(powerText);
            p.gameObject.SetActive(show);
            if (show)
                p.text = "<color=#F9D878>当前战力 </color><color=#E7E4EF>" + powerText + "</color>";
        }
        var frame = UiFind.Deep(go.transform, "AvatarFrame")?.gameObject;
        if (frame != null) frame.SetActive(icon != null);
        var avatar = UiFind.Deep(go.transform, "Avatar")?.GetComponent<Image>();
        if (avatar != null)
        {
            avatar.sprite = icon;
            avatar.preserveAspect = true;
        }
        FitToBody(go, "Panel", "Mid", "Body", "Divider", "Power", b,
                  LeaderBodyDefaultH, LeaderPanelMinH);
        var btnFight = FindBtn(go, "BtnFight");
        if (btnFight != null)
        {
            var lf = btnFight.transform.Find("Label")?.GetComponent<Text>();
            if (lf != null) lf.text = isBattle ? "过去打" : "过去看看";
        }
        Wire(go, onClose);
        WirePrimary(go, "BtnFight", onFight);
    }

    /// <summary>卷轴告知窗：title/body 文案 + 事件图（icon 为 null 时隐藏图槽）。单金对勾钮 = 知道了。</summary>
    public static void ShowScroll(string title, string body, Sprite icon, Action onClose = null)
    {
        var go = Spawn(ScrollPath, "GridMapScrollNotice");
        if (go == null)
        {
            StaminaConfirmPopup.ShowNotice(title, body, "知道了", onClose);
            return;
        }
        var t = FindText(go, "Title"); if (t != null) t.text = title ?? "";
        var b = FindText(go, "Body"); if (b != null) b.text = body ?? "";
        var frame = UiFind.Deep(go.transform, "EventFrame")?.gameObject;
        if (frame != null) frame.SetActive(icon != null);
        var evtIcon = UiFind.Deep(go.transform, "EventIcon")?.GetComponent<Image>();
        if (evtIcon != null)
        {
            evtIcon.sprite = icon;
            evtIcon.preserveAspect = true;
        }
        FitToBody(go, "Scroll", null, "Body", null, null, b,
                  ScrollBodyDefaultH, ScrollMinH);
        Wire(go, onClose);
        WirePrimary(go, "BtnCheck", onClose);
    }

    // ================================================================
    // 内部
    // ================================================================

    /// <summary>
    /// 通用开窗：实例化 prefab → 套弹窗 Canvas 规范 → 接线（暗底=关窗、主按钮=先关窗再回调）。
    /// 返回 null = prefab 缺失（调用方已 LogError，走退回流程）。
    /// </summary>
    static GameObject Spawn(string path, string name)
    {
        var prefab = Resources.Load<GameObject>(path);
        if (prefab == null)
        {
            Debug.LogError("[GridMapPopupUI] 找不到弹窗预制体 Resources/" + path +
                           "——请先在 Unity 跑 Tools/格子地图/生成弹窗预制体（一次性，生成后禁重跑）。");
            return null;
        }
        var go = UnityEngine.Object.Instantiate(prefab);
        go.name = name;
        var canvas = go.GetComponent<Canvas>();
        if (canvas != null) UICanvasSetup.RefreshPopup(canvas, GameConfig.UiSort.TownConfirm);
        ApplyArt(go);   // 素材 guid 是 56 字符串，prefab 引用必 Missing——按节点名路径加载赋图（铁律 16）
        return go;
    }

    /// <summary>
    /// 按节点名把素材路径加载赋给 Image（唯一赋图出口）。
    /// prefab 里序列化的 sprite 引用对 56 字符 guid 素材全部失效，运行时必须路径覆盖。
    /// Image.type（Sliced 九宫格）随 prefab 序列化保留，加载的 sprite 自带 meta 里的 border。
    /// </summary>
    static void ApplyArt(GameObject go)
    {
        var images = go.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++)
        {
            var img = images[i];
            if (img == null) continue;
            if (!ArtByNode.TryGetValue(img.gameObject.name, out var file)) continue;
            var sprite = Resources.Load<Sprite>(ArtDir + file);
            if (sprite == null)
            {
                Debug.LogError("[GridMapPopupUI] 找不到弹窗素材 Resources/" + ArtDir + file + "（节点 " + img.gameObject.name + "）");
                continue;
            }
            img.sprite = sprite;
        }
    }

    /// <summary>接线唯一出口：Dim / 副按钮（首领窗「关闭」）= 关窗 + onClose。</summary>
    static void Wire(GameObject go, Action onClose)
    {
        var dim = UiFind.Deep(go.transform, "Dim")?.GetComponent<Button>();
        if (dim != null)
            dim.onClick.AddListener(() => { UnityEngine.Object.Destroy(go); onClose?.Invoke(); });

        var secondary = FindBtn(go, "BtnClose");
        if (secondary != null)
            secondary.onClick.AddListener(() => { UnityEngine.Object.Destroy(go); onClose?.Invoke(); });
    }

    /// <summary>主按钮接线（「前往」/「过去打」/金对勾）：先关窗再回调（与 StaminaConfirmPopup 同序）。</summary>
    static void WirePrimary(GameObject go, string btnName, Action onPrimary)
    {
        var btn = FindBtn(go, btnName);
        if (btn != null)
            btn.onClick.AddListener(() => { UnityEngine.Object.Destroy(go); onPrimary?.Invoke(); });
    }

    /// <summary>
    /// 内容自适应唯一出口（纵向排版口径，铁律 20「纵向 y 排版可留」）：
    /// 正文行数比 prefab 默认 2 行多/少时：容器只长高/收紧（Mid 同步）、其后的元素整体平移，
    /// 按钮走底锚自动跟随；标题/正文/徽章等顶锚元素不动。
    /// panelName="Scroll" 时无 Mid（卷轴底图自身 Sliced 纵拉）。
    /// </summary>
    static void FitToBody(GameObject go, string panelName, string midName,
        string bodyName, string after1, string after2, Text body,
        float bodyDefaultH, float minH)
    {
        if (body == null) return;
        var panel = go.transform.Find(panelName) as RectTransform;
        if (panel == null) return;
        Canvas.ForceUpdateCanvases();
        float shift = body.preferredHeight - bodyDefaultH;
        if (Mathf.Abs(shift) < 1f) return;

        var size = panel.sizeDelta;
        size.y = Mathf.Max(minH, size.y + shift);
        panel.sizeDelta = size;

        if (midName != null)
        {
            var mid = panel.Find(midName) as RectTransform;
            if (mid != null)
            {
                var midSize = mid.sizeDelta;
                midSize.y = panel.sizeDelta.y - 154f;   // 106 顶带 + 48 底带
                mid.sizeDelta = midSize;
                mid.anchoredPosition = new Vector2(0f, -(106f + midSize.y * 0.5f));
            }
        }
        ShiftDown(panel, after1, shift);
        ShiftDown(panel, after2, shift);
    }

    static void ShiftDown(RectTransform panel, string name, float shift)
    {
        if (string.IsNullOrEmpty(name)) return;
        var rt = panel.Find(name) as RectTransform;
        if (rt == null) return;
        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, rt.anchoredPosition.y - shift);
    }

    static Text FindText(GameObject go, string name)
        => UiFind.Deep(go.transform, name)?.GetComponent<Text>();

    static Button FindBtn(GameObject go, string name)
        => UiFind.Deep(go.transform, name)?.GetComponent<Button>();
}
