using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图右侧佣兵队伍卡（2026-12-04 主人要求）：三张竖排，头像 + 名字 + 血条。
/// <para>· 数据源 = SquadPresetSystem.QueueOf(SaveSystem.Data, 0)（队列1 = 万金油队）；</para>
/// <para>· 头像复用战斗 HUD 口径：MercPortraitSprites.GetHead + MercHireSession.LoadPortraitFrame（稀有度框）；</para>
/// <para>· 血条复用 Resources/UI/Art/battle/血条底 + 血条（Image.fillAmount），格子地图非战斗态全满；</para>
/// <para>· 挂在 GridMapHud 下（与 HUD 同层），不随地图拖拽。</para>
/// <para>· 【2026-12-05 主人拍板「佣兵头像下面不要那个黑色底了，直接就是头像和血条」】
///   去掉每卡的 Bg 半透黑底衬，只留 头像（含稀有度框）→ 血条 → 名字 一条竖列；
///   名字可读性照 CharacterSlotUI 口径靠 Shadow 描边（0.85 alpha），不靠黑底。
///   参考同类游戏队伍栏：头像为主体、血条紧贴头像下沿、宽度＝头像宽，视觉成一列。</para>
/// </summary>
public class GridMapSquadBar : MonoBehaviour
{
    const float CardW = 100f;
    const float CardH = 106f;         // 头像 72 + 2 + 血条 10 + 2 + 名字 18 + 余量 2
    const float CardGap = 6f;
    const float RightMargin = 10f;
    const float TopStart = 120f;   // 顶条之下、地图视口之上
    const float AvatarSize = 72f;
    const float HpBarW = 72f;         // = 头像宽，成一条竖列
    const float HpBarH = 10f;
    const float NameH = 18f;
    const float RefreshInterval = 0.5f;

    Sprite _hpBgSprite;
    Sprite _hpFillSprite;
    readonly List<Card> _cards = new List<Card>();

    class Card
    {
        public Transform root;
        public Image avatarHost;
        // 【2026-12-04 主人拍板「右侧佣兵头像复用佣兵框，不要用头像框」】
        // 战斗 HUD 口径：头像图 + 稀有度佣兵框（MercHireSession.LoadPortraitFrame），
        // 取代 AvatarNodeUI 的 mask+icon+kuang 头像框三件套。
        public Image portrait;
        public Image frame;
        public Text nameText;
        public Image hpBg;
        public Image hpFill;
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
        _hpBgSprite = Resources.Load<Sprite>("UI/Art/battle/血条底");
        _hpFillSprite = Resources.Load<Sprite>("UI/Art/battle/血条");
        if (_hpBgSprite == null) Debug.LogError("[GridMapSquadBar] 缺图: UI/Art/battle/血条底（不兜底）");
        if (_hpFillSprite == null) Debug.LogError("[GridMapSquadBar] 缺图: UI/Art/battle/血条（不兜底）");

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
            // 卡内只留三件：头像（含稀有度框）→ 血条 → 名字，全部 anchor/pivot = (0.5,1)、x=0 居中成一条竖列。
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
            card.avatarHost.raycastTarget = true;

            // 头像图：MercPortraitSprites 统一出口（与战斗槽同一张图）
            var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
            portraitGo.transform.SetParent(avGo.transform, false);
            var pRt = (RectTransform)portraitGo.transform;
            pRt.anchorMin = Vector2.zero; pRt.anchorMax = Vector2.one;
            pRt.offsetMin = Vector2.zero; pRt.offsetMax = Vector2.zero;
            card.portrait = portraitGo.GetComponent<Image>();
            card.portrait.preserveAspect = true;
            card.portrait.raycastTarget = false;

            // 佣兵框：战斗 HUD 同一出口（普通/稀有/史诗三档），盖在头像之上
            var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image));
            frameGo.transform.SetParent(avGo.transform, false);
            var fRt = (RectTransform)frameGo.transform;
            fRt.anchorMin = Vector2.zero; fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero; fRt.offsetMax = Vector2.zero;
            card.frame = frameGo.GetComponent<Image>();
            card.frame.preserveAspect = false;   // 同 CharacterSlotUI.SetFrame：填满框、不 preserveAspect
            card.frame.raycastTarget = false;

            // 名字：头像 → 血条 之下，带 Shadow 描边（没黑底也读得清，照 CharacterSlotUI 口径）
            var nameGo = new GameObject("Name", typeof(RectTransform), typeof(Text));
            nameGo.transform.SetParent(card.root, false);
            var nameRt = (RectTransform)nameGo.transform;
            nameRt.anchorMin = nameRt.anchorMax = new Vector2(0.5f, 1f);
            nameRt.pivot = new Vector2(0.5f, 1f);
            nameRt.anchoredPosition = new Vector2(0f, -88f);   // 头像 2+72 → 血条 2+10 → 再 +2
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

            // 血条底：紧贴头像下沿，宽度 = 头像宽
            var hpBgGo = new GameObject("HpBg", typeof(RectTransform), typeof(Image));
            hpBgGo.transform.SetParent(card.root, false);
            var hpBgRt = (RectTransform)hpBgGo.transform;
            hpBgRt.anchorMin = hpBgRt.anchorMax = new Vector2(0.5f, 1f);
            hpBgRt.pivot = new Vector2(0.5f, 1f);
            hpBgRt.anchoredPosition = new Vector2(0f, -76f);   // 头像 2+72 → +2
            hpBgRt.sizeDelta = new Vector2(HpBarW, HpBarH);
            card.hpBg = hpBgGo.GetComponent<Image>();
            card.hpBg.sprite = _hpBgSprite;
            card.hpBg.type = Image.Type.Simple;
            card.hpBg.color = Color.white;
            card.hpBg.raycastTarget = false;

            // 血条前景：与底同 rect 重叠
            // 🔴 2026-12-05 修正：旧代码底在 y=32、填充在 y=16，且 x 锚点不同 → 底与填充错位 16px。
            var hpFillGo = new GameObject("HpFill", typeof(RectTransform), typeof(Image));
            hpFillGo.transform.SetParent(card.root, false);
            var hpFillRt = (RectTransform)hpFillGo.transform;
            hpFillRt.anchorMin = hpFillRt.anchorMax = new Vector2(0.5f, 1f);
            hpFillRt.pivot = new Vector2(0.5f, 1f);
            hpFillRt.anchoredPosition = new Vector2(0f, -76f);
            hpFillRt.sizeDelta = new Vector2(HpBarW, HpBarH);
            card.hpFill = hpFillGo.GetComponent<Image>();
            card.hpFill.sprite = _hpFillSprite;
            card.hpFill.type = Image.Type.Filled;
            card.hpFill.fillMethod = Image.FillMethod.Horizontal;
            card.hpFill.fillAmount = 1f;
            card.hpFill.color = new Color(0.9f, 0.2f, 0.15f);
            card.hpFill.raycastTarget = false;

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
                // 【2026-12-04】复用战斗 HUD 口径：头像图 + 稀有度佣兵框，不再用 AvatarNodeUI 头像框
                var head = MercPortraitSprites.GetHead(hireId);
                if (head == null) Debug.LogError("[GridMapSquadBar] 头像图取不到：" + hireId + "（不兜底）");
                card.portrait.sprite = head;
                MercRosterDefs.Def def;
                var rarity = MercRosterDefs.TryGetByHireId(hireId, out def)
                    ? def.Rarity : MercRosterDefs.MercRarity.Common;
                card.frame.sprite = MercHireSession.LoadPortraitFrame(rarity);
                if (card.frame.sprite == null) Debug.LogError("[GridMapSquadBar] 佣兵框取不到：" + rarity + "（不兜底）");
                card.nameText.text = MercRosterDefs.GetJobName(hireId);
            }

            // 格子地图非战斗态：全员满血
            if (card.hpFill != null) card.hpFill.fillAmount = 1f;
        }
    }
}
