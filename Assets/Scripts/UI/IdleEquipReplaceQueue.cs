using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机抽装备「替换 / 直接装备」判定 + 替换弹窗排队（2026-12-11 主人拍板）。
/// <para>触发：挂机两个抽装备成功分支入队一件待处理装备（此时装备已由 ItemGrantSystem 入池=穿上）。</para>
/// <para>判定：按当前职业从 legacyEquipPool 找同槽记录；<b>只有新件</b>=空槽→已穿上不弹窗；</para>
/// <para><b>同槽还有旧件</b>（新件之前那件）→ 排队弹对比窗：替换=移除旧件折金币（新件留），不换=移除新件折金币（旧件留）。</para>
/// <para>弹窗一个一个弹：串行处理队列，前一个关闭才处理下一个。纯代码生成、不改 prefab。</para>
/// <para>单一职责：只做「装备栏同槽判定 + 对比弹窗 + 折金币移除」，不碰抽奖扣费/保底（IdleDrawSystem）、
/// 不碰入池（ItemGrantSystem）—— 那些是各自唯一出口。</para>
/// </summary>
public class IdleEquipReplaceQueue : MonoBehaviour
{
    public static IdleEquipReplaceQueue Instance { get; private set; }

    const int SortOrder = GameConfig.UiSort.TownPopup;   // 900：挂机弹窗层，低于 Toast

    // 面板尺寸（720×1280 基准）
    const float PanelW = 500f;
    const float PanelH = 420f;
    const float CardW = 190f;
    const float CardH = 240f;
    const float IconSize = 108f;
    const float BtnW = 180f;
    const float BtnH = 64f;

    class Pending
    {
        public EquipmentData freshRec;   // 新件在池里的持久记录（引用定位，删不错）
        public EquipmentData oldRec;     // 同槽旧件（新件之前那件）；null=空槽
        public EquipInstance fresh;      // 还原出来只用于对比显示
        public EquipInstance old;
    }

    readonly Queue<Pending> _queue = new Queue<Pending>();
    bool _showing;
    Canvas _canvas;
    GameObject _dialog;

    void Awake()
    {
        Instance = this;
        BuildCanvas();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void BuildCanvas()
    {
        if (_canvas != null) return;
        var go = new GameObject("IdleEquipReplaceCanvas", typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(transform, false);
        _canvas = go.GetComponent<Canvas>();
        UICanvasSetup.ApplyPopup(_canvas, SortOrder);
        // 保留 raycaster：对比窗要能点「替换 / 不换」
    }

    /// <summary>入队一件待判定装备，由抽装备成功分支调用。</summary>
    public static void Enqueue(EquipInstance fresh)
    {
        if (fresh == null || Instance == null) return;
        Instance.EnqueueInternal(fresh);
    }

    void EnqueueInternal(EquipInstance fresh)
    {
        var data = SaveSystem.Instance?.Data;
        var pool = data != null ? data.legacyEquipPool : null;
        if (pool == null)
        {
            Debug.LogError("[IdleEquipReplaceQueue] 存档池为空，替换判定中止");
            return;
        }

        int job = (int)PlayerJobDefs.GetSelected();
        var slot = WeaponLoadoutRules.ResolveLogicalSlot(fresh);

        // 从池尾往前找同职业、同槽的记录：新件（刚入池，必是最近一条）+ 它之前的旧件
        EquipmentData freshRec = null, oldRec = null;
        for (int i = pool.Count - 1; i >= 0; i--)
        {
            var rec = pool[i];
            if (rec == null || rec.job != job) continue;
            var inst = PersistentEquipConverter.FromPersistent(rec);
            if (inst == null) continue;
            if (WeaponLoadoutRules.ResolveLogicalSlot(inst) != slot) continue;
            if (freshRec == null)
                freshRec = rec;          // 最近一条同槽 = 新件
            else
            {
                oldRec = rec;            // 再往前一条同槽 = 旧件（当前穿戴）
                break;
            }
        }

        if (freshRec == null)
        {
            Debug.LogError("[IdleEquipReplaceQueue] 新件未在装备栏池中找到（" + (fresh.templateId ?? "?")
                           + "），替换判定中止（不兜底）");
            return;
        }

        var p = new Pending { freshRec = freshRec, fresh = fresh, oldRec = oldRec };
        if (oldRec != null)
            p.old = PersistentEquipConverter.FromPersistent(oldRec);

        // 空槽（无旧件）：新件已在池=已穿上，不弹窗
        if (p.old == null)
        {
            Debug.Log("[IdleEquipReplaceQueue] 空槽直接穿上：" + (fresh.equipName ?? fresh.templateId));
            return;
        }

        _queue.Enqueue(p);
        Pump();
    }

    void Pump()
    {
        if (_showing || _queue.Count == 0) return;
        _showing = true;
        ShowCompare(_queue.Dequeue());
    }

    void ShowCompare(Pending p)
    {
        // 前面的队列项可能已改池 → 处理前确认两条记录都还在；缺任一条就不再弹窗
        if (IndexOfPool(p.freshRec) < 0)
        {
            Debug.LogError("[IdleEquipReplaceQueue] 新件已不在池（" + (p.fresh.templateId ?? "?") + "），跳过该条对比");
            EndOne();
            return;
        }
        if (IndexOfPool(p.oldRec) < 0)
        {
            // 旧件已被前面的队列项移除 → 新件就是当前穿戴，不再弹窗
            EndOne();
            return;
        }

        var root = new GameObject("IdleEquipReplaceDialog", typeof(RectTransform));
        root.transform.SetParent(_canvas.transform, false);
        var rootRt = root.transform as RectTransform;
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.one;
        rootRt.offsetMin = rootRt.offsetMax = Vector2.zero;

        // 全屏遮罩（root 子节点，随 root 一起销毁，不累积）
        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image));
        dimGo.transform.SetParent(root.transform, false);
        var drt = dimGo.transform as RectTransform;
        drt.anchorMin = Vector2.zero;
        drt.anchorMax = Vector2.one;
        drt.offsetMin = drt.offsetMax = Vector2.zero;
        var dimg = dimGo.GetComponent<Image>();
        dimg.color = new Color(0f, 0f, 0f, 0.45f);
        dimg.raycastTarget = true;

        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(root.transform, false);
        var prt = panel.transform as RectTransform;
        prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0.5f);
        prt.pivot = new Vector2(0.5f, 0.5f);
        prt.sizeDelta = new Vector2(PanelW, PanelH);
        var pimg = panel.GetComponent<Image>();
        pimg.color = new Color(0.10f, 0.09f, 0.07f, 0.97f);
        pimg.raycastTarget = true;

        MakeText(prt, "Title", new Vector2(0f, 162f), new Vector2(460f, 44f),
            24, new Color(1f, 0.92f, 0.72f, 1f), "拾到装备 · 是否替换", TextAnchor.MiddleCenter);
        string verdict = EquipCompare.Verdict(p.fresh, p.old);
        Color verdictColor = EquipCompare.NewBetter(p.fresh, p.old)
            ? RarityPalette.PowerGain : RarityPalette.PowerLoss;
        MakeText(prt, "Verdict", new Vector2(0f, 118f), new Vector2(460f, 36f),
            19, verdictColor, verdict, TextAnchor.MiddleCenter);

        MakeCard(prt, "当前穿戴", p.old, new Vector2(-116f, -18f));
        MakeCard(prt, "新拾到", p.fresh, new Vector2(116f, -18f));

        MakeButton(prt, "ReplaceBtn", new Vector2(-104f, -174f),
            "替换", new Color(0.24f, 0.52f, 0.30f, 1f), () => OnChoose(p, true));
        MakeButton(prt, "KeepBtn", new Vector2(104f, -174f),
            "不换（折金币）", new Color(0.42f, 0.32f, 0.20f, 1f), () => OnChoose(p, false));
        _dialog = root;
    }

    void OnChoose(Pending p, bool replace)
    {
        var data = SaveSystem.Instance?.Data;
        var pool = data != null ? data.legacyEquipPool : null;

        if (replace)
        {
            // 替换：移除旧件（折金币），新件留池=穿戴
            int idx = IndexOfPool(p.oldRec);
            if (idx >= 0 && pool != null)
            {
                int gold = PersistentEquipConverter.ScrapPersistent(idx);
                UIManager.Instance?.ShowToast("已替换，旧件折金币 +" + Mathf.Max(0, gold), true);
            }
            else
                Debug.LogError("[IdleEquipReplaceQueue] 替换：旧件已不在池，未移除");
        }
        else
        {
            // 不换：移除新件（折金币），旧件留池=穿戴
            int idx = IndexOfPool(p.freshRec);
            if (idx >= 0 && pool != null)
            {
                int gold = PersistentEquipConverter.ScrapPersistent(idx);
                UIManager.Instance?.ShowToast("保留当前装备，新件折金币 +" + Mathf.Max(0, gold), true);
            }
            else
                Debug.LogError("[IdleEquipReplaceQueue] 不换：新件已不在池，未移除");
        }
        EndOne();
    }

    void EndOne()
    {
        if (_dialog != null)
        {
            Destroy(_dialog);
            _dialog = null;
        }
        _showing = false;
        Pump();
    }

    /// <summary>按对象引用在池里定位索引（同模板多件也不会删错）。</summary>
    int IndexOfPool(EquipmentData rec)
    {
        if (rec == null) return -1;
        var pool = SaveSystem.Instance?.Data?.legacyEquipPool;
        if (pool == null) return -1;
        for (int i = 0; i < pool.Count; i++)
            if (ReferenceEquals(pool[i], rec)) return i;
        return -1;
    }

    void MakeCard(RectTransform parent, string caption, EquipInstance eq, Vector2 pos)
    {
        var card = new GameObject("Card_" + caption, typeof(RectTransform), typeof(Image));
        card.transform.SetParent(parent, false);
        var crt = card.transform as RectTransform;
        crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.pivot = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = pos;
        crt.sizeDelta = new Vector2(CardW, CardH);
        var cimg = card.GetComponent<Image>();
        cimg.color = new Color(0.16f, 0.14f, 0.11f, 1f);
        cimg.raycastTarget = false;

        MakeText(crt, "Caption", new Vector2(0f, 96f), new Vector2(CardW - 12f, 32f),
            18, new Color(0.85f, 0.82f, 0.74f, 1f), caption, TextAnchor.MiddleCenter);

        var sprite = EquipIcons.Resolve(eq);
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(crt, false);
        var irt = iconGo.transform as RectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
        irt.pivot = new Vector2(0.5f, 0.5f);
        irt.anchoredPosition = new Vector2(0f, 20f);
        irt.sizeDelta = new Vector2(IconSize, IconSize);
        var iimg = iconGo.GetComponent<Image>();
        iimg.sprite = sprite;
        iimg.preserveAspect = true;
        iimg.raycastTarget = false;
        if (sprite == null)
            Debug.LogError("[IdleEquipReplaceQueue] 对比窗图标取不到：" + (eq != null ? eq.templateId : "?"));

        string name = eq != null && !string.IsNullOrEmpty(eq.equipName) ? eq.equipName : (eq != null ? eq.templateId : "装备");
        Color qc = eq != null ? RarityPalette.Get(eq.rarity) : RarityPalette.Common;
        MakeText(crt, "Name", new Vector2(0f, -48f), new Vector2(CardW - 12f, 40f),
            17, qc, name, TextAnchor.MiddleCenter);
        int score = EquipCompare.Score(eq);
        MakeText(crt, "Score", new Vector2(0f, -86f), new Vector2(CardW - 12f, 34f),
            15, new Color(0.75f, 0.75f, 0.75f, 1f), "强弱分 " + score, TextAnchor.MiddleCenter);
    }

    Text MakeText(RectTransform parent, string name, Vector2 pos, Vector2 size, int fontSize, Color color, string content, TextAnchor align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.transform as RectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var t = go.GetComponent<Text>();
        t.font = GameFonts.GetChinese();
        t.fontSize = fontSize;
        t.fontStyle = FontStyle.Bold;
        t.color = color;
        t.alignment = align;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.raycastTarget = false;
        t.text = content;
        return t;
    }

    Button MakeButton(RectTransform parent, string name, Vector2 pos, string label, Color color, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.transform as RectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(BtnW, BtnH);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = true;
        var btn = go.GetComponent<Button>();
        btn.onClick.AddListener(onClick);
        MakeText(rt, "Label", Vector2.zero, new Vector2(BtnW - 8f, BtnH - 4f),
            19, Color.white, label, TextAnchor.MiddleCenter);
        return btn;
    }
}
