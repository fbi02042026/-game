using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图右侧佣兵队伍卡（2026-12-04 主人要求）：三张竖排，头像 + 名字。
/// <para>· 数据源 = SquadPresetSystem.QueueOf(SaveSystem.Data, 0)（队列1 = 万金油队）；</para>
/// <para>· 头像框与好感度左侧列表同款：MercPortraitSprites.GetHead + MercHireSession.LoadTavernCardFrame（酒馆三档卡框）；</para>
/// <para>· 【12-06 主人「去掉佣兵的血条，都是战斗结束自动回满的」】血条整段删除，不留开关；</para>
/// <para>· 挂在 GridMapHud 下（与 HUD 同层），不随地图拖拽。</para>
/// <para>· 每卡不铺黑底衬：只留 头像（含稀有度框）→ 名字 一条竖列；
///   名字可读性照 CharacterSlotUI 口径靠 Shadow 描边（0.85 alpha），不靠黑底。</para>
/// </summary>
public class GridMapSquadBar : MonoBehaviour
{
    // 【2026-12-06 主人「右侧的佣兵头像有点小」】头像 72→96，卡宽/卡高同步放大；
    // 三张卡总高 134×3+8×2=418，TopStart=170 起，底 588 仍在 1280 高屏内。
    // 【2026-12-07 主人「右侧佣兵上下之间的空隙少点」】卡高 134→122（血条删除后预留的 16px 空档收掉）、
    // 卡间距 8→4，可见空隙约 24→8px；三卡总高 122×3+4×2=374，TopStart=260 起，底 634 仍在 720 逻辑高屏内。
    const float CardW = 120f;
    const float CardH = 122f;         // 头像 96 + 2 + 名字 18 + 余量 6
    const float CardGap = 4f;
    const float RightMargin = 10f;
    // 【2026-12-06 修「位置偏上和资源条重叠」】旧值 120 落在资源条(复用大厅 TopBar，底≈132)与
    // 设置按钮(SettingsBtnTop=112、高 44 → 底=156)这一段里，第一张卡压在体力条上。
    // 下移到设置按钮底之下留余量；仍在地图视口之上。
    // 【2026-12-06 再修「设置按钮移到佣兵头像上方」】设置按钮顶已下移到 140、底 184；抽奖币行
    // (GridMapHud.GambleCoinRow) 按 SettingsBtnTop 跟随，占 220~248。卡片顶从 170 下移到 260
    // （避开抽奖币行留 12px），三卡总高 418 → 底 678，仍在 720 逻辑高屏内。
    const float TopStart = 260f;
    const float AvatarSize = 96f;
    // 【2026-12-06】头像按好感左侧列表口径缩进卡框内，露出稀有度卡框的边（普通银/稀有蓝/传奇金）
    const float PortraitScale = 0.78f;
    const float NameH = 18f;
    const float RefreshInterval = 0.5f;

    readonly List<Card> _cards = new List<Card>();

    class Card
    {
        public Transform root;
        public Image avatarHost;
        // 【2026-12-06 主人要求「右侧佣兵头像框跟好感度左侧列表统一」】
        // 好感列表口径：头像图 + 酒馆三档卡框（MercHireSession.LoadTavernCardFrame），
        // 取代战斗 HUD 的 199×96 横条框（该框配 72 方头像只会露细边、不像列表卡）。
        public Image portrait;
        public Image frame;
        public Text nameText;
        public string hireId;
    }

    /// <summary>在 parent 下创建右侧三张佣兵卡。</summary>
    public static GridMapSquadBar Create(Transform parent)
    {
        var go = new GameObject("GridMapSquadBar", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-RightMargin, -TopStart);
        rt.sizeDelta = new Vector2(CardW, CardH * 3 + CardGap * 2);
        var bar = go.AddComponent<GridMapSquadBar>();
        bar.Build();
        go.SetActive(false);
        return bar;
    }

    void Build()
    {
        for (int i = 0; i < 3; i++)
        {
            var card = new Card();
            card.root = new GameObject("Card" + i, typeof(RectTransform)).transform;
            card.root.SetParent(transform, false);
            var crt = (RectTransform)card.root;
            crt.anchorMin = crt.anchorMax = new Vector2(0f, 1f);
            crt.pivot = new Vector2(0f, 1f);
            crt.anchoredPosition = new Vector2(0f, -(i * (CardH + CardGap)));
            crt.sizeDelta = new Vector2(CardW, CardH);

            // 【2026-12-05 主人拍板「佣兵头像下面不要那个黑色底了」】整段 Bg 半透黑底衬已删除。
            // 卡内只留两件：头像（含稀有度框）→ 名字，全部 anchor/pivot = (0.5,1)、x=0 居中成一条竖列。
            // 分隔靠 CardGap 与头像框自身的轮廓，不加底板。

            // 头像（战斗 HUD 口径：头像图 + 稀有度佣兵框）
            var avGo = new GameObject("Avatar", typeof(RectTransform), typeof(Image));
            avGo.transform.SetParent(card.root, false);
            var avRt = (RectTransform)avGo.transform;
            // 🔴 2026-12-05 修正：锚点已是 (0.5,1)，x 必须写 0 才居中；
            // 旧代码写 CardW*0.5 = 50 让头像整体右偏 50px、右缘出卡 36px（就是「跑出屏幕」的根因）。
            avRt.anchorMin = avRt.anchorMax = new Vector2(0.5f, 1f);
            avRt.pivot = new Vector2(0.5f, 1f);
            avRt.anchoredPosition = new Vector2(0f, -2f);
            avRt.sizeDelta = new Vector2(AvatarSize, AvatarSize);
            card.avatarHost = avGo.GetComponent<Image>();
            // Image 无 sprite 时会画一块纯白方形（截图里头像外那圈白底就是它），清成透明
            // 才能露出下面换成酒馆卡框后的稀有度边框；射线保留，子节点不受影响。
            card.avatarHost.color = Color.clear;
            card.avatarHost.raycastTarget = true;

            // 头像图：MercPortraitSprites 统一出口（与战斗槽同一张图）
            var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
            portraitGo.transform.SetParent(avGo.transform, false);
            var pRt = (RectTransform)portraitGo.transform;
            pRt.anchorMin = Vector2.zero; pRt.anchorMax = Vector2.one;
            pRt.offsetMin = Vector2.zero; pRt.offsetMax = Vector2.zero;
            pRt.localScale = Vector3.one * PortraitScale;   // 缩进卡框内，露出稀有度边框
            card.portrait = portraitGo.GetComponent<Image>();
            card.portrait.preserveAspect = true;
            card.portrait.raycastTarget = false;

            // 佣兵框：好感度左侧列表同一出口（酒馆普通银/稀有蓝/传奇金三档卡框，204×248）
            var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image));
            frameGo.transform.SetParent(avGo.transform, false);
            var fRt = (RectTransform)frameGo.transform;
            fRt.anchorMin = Vector2.zero; fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero; fRt.offsetMax = Vector2.zero;
            card.frame = frameGo.GetComponent<Image>();
            // 好感列表行是 109×108 近方卡框把 204×248 原图拉伸铺满；这里同一口径（96×96），
            // 不再用战斗 HUD 的 199×96 横条框（那个缩到方节点只剩细边，跟列表卡不是一套视觉）。
            card.frame.preserveAspect = false;
            card.frame.raycastTarget = false;
            // 🔴 卡框图自带灰色人形剪影占位（与好感列表同一张底图）；头像节点压在框之上，
            // 真实头像盖住中央剪影，边缘只露卡框与少量暗底（同好感列表行的观感）。
            portraitGo.transform.SetAsLastSibling();

            // 名字：紧贴头像下沿，带 Shadow 描边（没黑底也读得清，照 CharacterSlotUI 口径）
            // 【12-06 血条删除】旧 y=-112 是「头像 2+96 → 血条 2+10 → 再 +2」；血条删掉后上移到 -100。
            var nameGo = new GameObject("Name", typeof(RectTransform), typeof(Text));
            nameGo.transform.SetParent(card.root, false);
            var nameRt = (RectTransform)nameGo.transform;
            nameRt.anchorMin = nameRt.anchorMax = new Vector2(0.5f, 1f);
            nameRt.pivot = new Vector2(0.5f, 1f);
            nameRt.anchoredPosition = new Vector2(0f, -100f);
            nameRt.sizeDelta = new Vector2(CardW - 4f, NameH);
            card.nameText = nameGo.GetComponent<Text>();
            card.nameText.font = GameFonts.GetChinese();
            card.nameText.fontSize = 14;
            card.nameText.alignment = TextAnchor.MiddleCenter;
            card.nameText.color = new Color(0.98f, 0.96f, 0.88f);
            card.nameText.raycastTarget = false;
            // 【2026-12-05】去掉黑底后名字直接压在地图背景上，必须靠描边压住杂色（与战斗 HUD 同款）
            if (nameGo.GetComponent<Shadow>() == null)
            {
                var sh = nameGo.AddComponent<Shadow>();
                sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
                sh.effectDistance = new Vector2(1f, -1f);
            }

            _cards.Add(card);
        }
    }

    public void Show()
    {
        Refresh();
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    float _nextRefresh;

    void Update()
    {
        if (!gameObject.activeSelf) return;
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        var data = SaveSystem.Instance?.Data;
        if (data == null) return;

        var queue = SquadPresetSystem.QueueOf(data, 0);
        for (int i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            bool hasMerc = queue != null && i < queue.Count && !string.IsNullOrEmpty(queue[i]);
            card.root.gameObject.SetActive(hasMerc);
            if (!hasMerc) continue;

            string hireId = queue[i];
            if (hireId != card.hireId)
            {
                card.hireId = hireId;
                // 【2026-12-06】与好感度左侧列表同款：头像图 + 酒馆三档卡框
                var head = MercPortraitSprites.GetHead(hireId);
                if (head == null) Debug.LogError("[GridMapSquadBar] 头像图取不到：" + hireId + "（不兜底）");
                card.portrait.sprite = head;
                MercRosterDefs.Def def;
                var rarity = MercRosterDefs.TryGetByHireId(hireId, out def)
                    ? def.Rarity : MercRosterDefs.MercRarity.Common;
                card.frame.sprite = MercHireSession.LoadTavernCardFrame(rarity);
                if (card.frame.sprite == null) Debug.LogError("[GridMapSquadBar] 酒馆卡框取不到：" + rarity + "（不兜底）");
                card.nameText.text = MercRosterDefs.GetJobName(hireId);
            }
        }
    }
}
