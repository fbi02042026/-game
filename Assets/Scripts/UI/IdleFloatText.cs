using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机击杀飘字（2026-12-09 任务3）：屏幕空间 Canvas 下「抽奖币图标 +N」，0.8s 淡出。
/// <para>不复用 DamageTextSystem（世界空间 + 战斗层）、BattleUI.ShowDraftCoinGain（战斗 UI）、UIManager.ShowToast（傲娇飞字）。</para>
/// <para>锚点来自 IdleMonsterView；图标走 CommonIconSprites.Load（Resources.Load 唯一出口）；无图隐藏 + LogError。</para>
/// </summary>
public class IdleFloatText : MonoBehaviour
{
    /// <summary>同屏最多几条，超出丢最旧（2026-12-09 任务3 防刷屏）。</summary>
    const int MaxActive = 12;
    /// <summary>两次飘字最小间隔（秒，2026-12-09 任务3 节流，击杀正常 1 秒一次不会触发）。</summary>
    const float MinInterval = 0.08f;
    /// <summary>出现 0.1s 内 = 击杀检测当帧生成；淡出时长（秒）。</summary>
    const float FadeSeconds = 0.8f;
    const float FloatWidth = 120f;
    const float FloatHeight = 44f;
    const float RisePixels = 46f;

    class Entry
    {
        public GameObject go;
        public RectTransform rect;
        public CanvasGroup group;
        public float age;
        public float baseY;
    }

    readonly List<Entry> _active = new List<Entry>();
    Canvas _canvas;
    RectTransform _canvasRect;
    IdleMonsterView _view;
    long _lastKills = -1;
    float _lastSpawn = -100f;
    Sprite _coinSprite;
    bool _spriteTried;

    void Awake()
    {
        _view = GetComponent<IdleMonsterView>();
        BuildCanvas();
    }

    void BuildCanvas()
    {
        if (_canvas != null) return;
        var go = new GameObject("IdleFloatTextCanvas", typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(transform, false);
        _canvas = go.GetComponent<Canvas>();

        // 透明全屏底：避免 UICanvasSetup 在瘦屏自动垫黑底盖住挂机画面（2026-12-09 任务3）
        var bg = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(go.transform, false);
        var bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        var bgImg = bg.GetComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0f);
        bgImg.raycastTarget = false;

        UICanvasSetup.ApplyPopup(_canvas, GameConfig.UiSort.BattleHud);
        var raycaster = _canvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null) raycaster.enabled = false;   // 飘字不吃点击
        _canvasRect = _canvas.transform as RectTransform;
    }

    void Update()
    {
        if (_lastKills < 0) _lastKills = IdleBattleSimulator.TotalKills;
        long kills = IdleBattleSimulator.TotalKills;
        if (kills != _lastKills)
        {
            _lastKills = kills;
            if (IdleBattleSimulator.LastKillCoinAmount > 0) Spawn(IdleBattleSimulator.LastKillCoinAmount);
        }
        Advance();
    }

    void Spawn(long amount)
    {
        if (_canvasRect == null) return;
        if (Time.unscaledTime - _lastSpawn < MinInterval) return;
        _lastSpawn = Time.unscaledTime;
        if (_active.Count >= MaxActive)
        {
            Entry oldest = _active[0];
            _active.RemoveAt(0);
            if (oldest.go != null) Destroy(oldest.go);
        }

        int anchorCount = _view != null ? _view.AnchorCount : 0;
        var anchor = anchorCount > 0 ? _view.GetAnchor((int)(_lastKills % (long)anchorCount)) : null;
        Vector2 local;
        if (anchor != null && anchor.gameObject.activeInHierarchy)
        {
            Camera cam = _canvas.worldCamera;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, anchor.position);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, cam, out local);
            local.x += Random.Range(-14f, 14f);
        }
        else
        {
            // 没有可用怪物锚点就静默不出飘字（依赖任务2，不造新锚点）
            return;
        }

        if (!_spriteTried)
        {
            _spriteTried = true;
            _coinSprite = CommonIconSprites.Load("icon_draft_coin");
            if (_coinSprite == null)
                Debug.LogError("[IdleFloatText] 抽奖币图标取不到：UI/Art/Icons/Common/icon_draft_coin（图标隐藏，不兜底）");
        }

        var go = new GameObject("IdleCoinFloat", typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(_canvas.transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(FloatWidth, FloatHeight);
        rt.anchoredPosition = local;
        var group = go.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        if (_coinSprite != null)
        {
            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(go.transform, false);
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.pivot = new Vector2(0.5f, 0.5f);
            iconRt.anchoredPosition = new Vector2(16f, 0f);
            iconRt.sizeDelta = new Vector2(30f, 30f);
            var img = iconGo.GetComponent<Image>();
            img.sprite = _coinSprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
        }

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = new Vector2(34f, 0f);
        textRt.offsetMax = Vector2.zero;
        var text = textGo.GetComponent<Text>();
        text.font = GameFonts.GetChinese();
        text.fontSize = 22;
        text.fontStyle = FontStyle.Bold;
        text.color = new Color(1f, 0.86f, 0.35f, 1f);
        text.alignment = TextAnchor.MiddleLeft;
        text.raycastTarget = false;
        text.text = "+" + amount;

        _active.Add(new Entry { go = go, rect = rt, group = group, age = 0f, baseY = local.y });
    }

    void Advance()
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            Entry e = _active[i];
            e.age += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(e.age / FadeSeconds);
            e.group.alpha = 1f - t;
            e.rect.anchoredPosition = new Vector2(e.rect.anchoredPosition.x, e.baseY + RisePixels * t);
            if (t < 1f) continue;
            if (e.go != null) Destroy(e.go);
            _active.RemoveAt(i);
        }
    }
}
