using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机击杀飘字（2026-12-09 任务3，2026-12-10 去 4 图标片改造）：屏幕空间 Canvas 下「抽奖币图标 +N」，0.8s 淡出。
/// <para>不复用 DamageTextSystem（世界空间 + 战斗层）、BattleUI.ShowDraftCoinGain（战斗 UI）、UIManager.ShowToast（傲娇飞字）。</para>
/// <para>落点改为舞台 RawImage（IdleStageView）区域内随机点，不再依赖 IdleMonsterView 的 4 个 Image 锚点；
/// 图标走 CommonIconSprites.Load（Resources.Load 唯一出口）；无图隐藏 + LogError。</para>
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
    // 舞台 Rect 还没建好时的兜底落点（与 IdleDriver 里 IdleStageView 的布局一致）
    const float FallbackStageY = -210f;
    const float FallbackHalfW = 160f;
    const float FallbackHalfH = 120f;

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
    RectTransform _stageRect;
    int _lastWaveVersion = -1;
    float _lastSpawn = -100f;
    Sprite _coinSprite;
    bool _spriteTried;

    void Awake()
    {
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
        // 【2026-12-11 打一波抽一次】飘字触发源从「击杀数变化」改成「波结算版本号」：
        // 抽奖币不再每秒发，只在波末一次性发一抽的量，侦测节奏必须跟着改成按波。
        if (_lastWaveVersion < 0) _lastWaveVersion = IdleBattleSimulator.WaveSettledVersion;
        int ver = IdleBattleSimulator.WaveSettledVersion;
        if (ver != _lastWaveVersion)
        {
            _lastWaveVersion = ver;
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

        Vector2 local = RandomStagePointLocal();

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

    /// <summary>
    /// 从舞台 RawImage（IdleStageView）区域取随机点，转成飘字 Canvas 本地坐标。
    /// 注意：IdleFloatText 由 IdleDriver.Awake 先于 SetupBattleStage 挂载，Awake 时舞台 Rect 尚未生成，
    /// 因此这里惰性查找（首次 Spawn 时舞台已存在）。
    /// </summary>
    Vector2 RandomStagePointLocal()
    {
        Camera cam = _canvas != null ? _canvas.worldCamera : null;
        RectTransform stage = _stageRect;
        if (stage == null)
        {
            var tf = transform.Find("IdleStageView");
            if (tf != null) stage = tf.GetComponent<RectTransform>();
            _stageRect = stage;
        }
        if (stage == null || _canvasRect == null)
            return new Vector2(Random.Range(-FallbackHalfW, FallbackHalfW),
                               FallbackStageY + Random.Range(-FallbackHalfH, FallbackHalfH));

        Vector3[] corners = new Vector3[4];
        stage.GetWorldCorners(corners);
        Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]); // 左下
        Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]); // 右上
        float minX = Mathf.Min(bl.x, tr.x), maxX = Mathf.Max(bl.x, tr.x);
        float minY = Mathf.Min(bl.y, tr.y), maxY = Mathf.Max(bl.y, tr.y);
        Vector2 screen = new Vector2(Random.Range(minX, maxX), Random.Range(minY, maxY));
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, cam, out Vector2 local);
        local.x += Random.Range(-14f, 14f);
        return local;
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
