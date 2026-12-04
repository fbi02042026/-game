using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图右侧佣兵队伍卡（2026-12-04 主人要求）：三张竖排，头像 + 名字 + 血条。
/// <para>· 数据源 = SquadPresetSystem.QueueOf(SaveSystem.Data, 0)（队列1 = 万金油队）；</para>
/// <para>· 头像复用 AvatarNodeUI.Apply（mask+icon+kuang 三件套），佣兵头像走 MercPortraitSprites.GetHead；</para>
/// <para>· 血条复用 Resources/UI/Art/battle/血条底 + 血条（Image.fillAmount），格子地图非战斗态全满；</para>
/// <para>· 挂在 GridMapHud 下（与 HUD 同层），不随地图拖拽。</para>
/// </summary>
public class GridMapSquadBar : MonoBehaviour
{
    const float CardW = 110f;
    const float CardH = 130f;
    const float CardGap = 8f;
    const float RightMargin = 12f;
    const float TopStart = 144f;   // 顶条 132 + 12 间距
    const float AvatarSize = 80f;
    const float HpBarW = 100f;
    const float HpBarH = 12f;
    const float NameH = 20f;
    const float RefreshInterval = 0.5f;

    Sprite _hpBgSprite;
    Sprite _hpFillSprite;
    readonly List<Card> _cards = new List<Card>();

    class Card
    {
        public Transform root;
        public Image avatarHost;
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

            // 半透底衬
            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(card.root, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bgImg = bg.GetComponent<Image>();
            bgImg.color = new Color(0f, 0f, 0f, 0.55f);
            bgImg.raycastTarget = false;

            // 头像（AvatarNodeUI 三件套 host）
            var avGo = new GameObject("Avatar", typeof(RectTransform), typeof(Image));
            avGo.transform.SetParent(card.root, false);
            var avRt = (RectTransform)avGo.transform;
            avRt.anchorMin = avRt.anchorMax = new Vector2(0.5f, 1f);
            avRt.pivot = new Vector2(0.5f, 1f);
            avRt.anchoredPosition = new Vector2(CardW * 0.5f, -8f);
            avRt.sizeDelta = new Vector2(AvatarSize, AvatarSize);
            card.avatarHost = avGo.GetComponent<Image>();
            card.avatarHost.raycastTarget = true;

            // 名字
            var nameGo = new GameObject("Name", typeof(RectTransform), typeof(Text));
            nameGo.transform.SetParent(card.root, false);
            var nameRt = (RectTransform)nameGo.transform;
            nameRt.anchorMin = nameRt.anchorMax = new Vector2(0.5f, 0f);
            nameRt.pivot = new Vector2(0.5f, 0f);
            nameRt.anchoredPosition = new Vector2(CardW * 0.5f, 6f);
            nameRt.sizeDelta = new Vector2(CardW - 8f, NameH);
            card.nameText = nameGo.GetComponent<Text>();
            card.nameText.font = GameFonts.GetChinese();
            card.nameText.fontSize = 16;
            card.nameText.alignment = TextAnchor.MiddleCenter;
            card.nameText.color = new Color(0.98f, 0.96f, 0.88f);
            card.nameText.raycastTarget = false;

            // 血条底
            var hpBgGo = new GameObject("HpBg", typeof(RectTransform), typeof(Image));
            hpBgGo.transform.SetParent(card.root, false);
            var hpBgRt = (RectTransform)hpBgGo.transform;
            hpBgRt.anchorMin = hpBgRt.anchorMax = new Vector2(0.5f, 0f);
            hpBgRt.pivot = new Vector2(0.5f, 0f);
            hpBgRt.anchoredPosition = new Vector2(CardW * 0.5f, 32f);
            hpBgRt.sizeDelta = new Vector2(HpBarW, HpBarH);
            card.hpBg = hpBgGo.GetComponent<Image>();
            card.hpBg.sprite = _hpBgSprite;
            card.hpBg.type = Image.Type.Simple;
            card.hpBg.color = Color.white;
            card.hpBg.raycastTarget = false;

            // 血条前景
            var hpFillGo = new GameObject("HpFill", typeof(RectTransform), typeof(Image));
            hpFillGo.transform.SetParent(card.root, false);
            var hpFillRt = (RectTransform)hpFillGo.transform;
            hpFillRt.anchorMin = hpFillRt.anchorMax = new Vector2(0f, 0f);
            hpFillRt.pivot = new Vector2(0f, 0.5f);
            hpFillRt.anchoredPosition = new Vector2(0f, 16f);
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
                AvatarNodeUI.Apply(card.avatarHost, hireId);
                card.nameText.text = MercRosterDefs.GetJobName(hireId);
            }

            // 格子地图非战斗态：全员满血
            if (card.hpFill != null) card.hpFill.fillAmount = 1f;
        }
    }
}
