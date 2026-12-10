using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 【2026-12-10】「挂机中」美术字图动画（一个组件统管全部位移，避免多组件同时写 y 打架）。
/// <para>· 挂机循环：逐字上浮再回落，错峰形成波浪（PortraitIdleMotion 同款 TwoPi 范式）。</para>
/// <para>· 退场（进战斗）：每个字图按自身位置朝对应边飞散消失——上部往上、下部往下，
///   叠加横向漂移形成四边散开；飞出后 badge 才 SetActive(false)。</para>
/// <para>· 进场（回挂机）：从各自飞出的方向聚合回来，错峰顺序与退场相反，带回弹。</para>
/// <para>所有参数 Inspector 可调；不改 prefab、不写死子图名字。</para>
/// </summary>
[DisallowMultipleComponent]
public class IdleBobbingAnim : MonoBehaviour
{
    [Header("挂机循环：逐字上浮")]
    [Min(0f)] public float bobPixels = 8f;
    [Min(0.1f)] public float bobPeriod = 1.8f;
    [Range(0f, 1f)] public float phaseStep = 0.16f;

    [Header("退场/进场：四边散开")]
    [Min(0f)] public float scatterPixels = 110f;
    [Min(0.1f)] public float scatterPeriod = 0.4f;
    [Min(0f)] public float scatterStagger = 0.045f;
    [Range(0f, 1f)] public float lateralFactor = 0.4f;

    enum Mode { Idle, Out, Hidden, In }
    Mode _mode;

    struct Item
    {
        public RectTransform rt;
        public Image img;
        public float baseX, baseY, baseAlpha;
        public float loopPhase;
        public float dirX, dirY;   // 归一化散开方向：上部 dirY=+1，下部 dirY=-1
        public float delayOut, delayIn;
    }

    Item[] _items;
    float _centerX, _halfW;
    float _time, _modeTime;
    bool _wantIntro;

    void Awake() { Rebuild(); }

    void OnEnable()
    {
        // 退场结束 SetActive(false) 时 OnDisable 已 Restore 基准，这里采到的是干净值。
        Rebuild();
        _time = 0f;
        if (_wantIntro)
        {
            _wantIntro = false;
            StartIn();
        }
        else
        {
            _mode = Mode.Idle;
            ApplyIdle(0f);
        }
    }

    void OnDisable() { Restore(); }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (_mode == Mode.Idle)
        {
            _time += dt;
            ApplyIdle(_time);
        }
        else if (_mode == Mode.Out)
        {
            _modeTime += dt;
            ApplyScatter(_modeTime, false);
            if (_modeTime >= TotalScatterTime())
            {
                _mode = Mode.Hidden;
                gameObject.SetActive(false); // 触发 OnDisable → Restore
            }
        }
        else if (_mode == Mode.In)
        {
            _modeTime += dt;
            ApplyScatter(_modeTime, true);
            if (_modeTime >= TotalScatterTime())
            {
                _mode = Mode.Idle;
                _time = 0f;
                ApplyIdle(0f);
            }
        }
    }

    float TotalScatterTime()
    {
        int n = _items != null ? _items.Length : 1;
        return scatterPeriod + Mathf.Max(0, n - 1) * scatterStagger;
    }

    /// <summary>外部：进战斗，播散开消失；播完才隐藏 badge。不在这里 Rebuild（循环已把 y 抬高，会污染基准）。</summary>
    public void PlayOut()
    {
        if (_items == null || _mode == Mode.Out || _mode == Mode.Hidden) return;
        StartOut();
    }

    /// <summary>外部：回挂机，播聚合回来。badge 已隐藏则先激活并借 OnEnable 触发进场；退场中途打断则直接播。</summary>
    public void PlayIn()
    {
        if (_items == null || _mode == Mode.In || _mode == Mode.Idle) return;
        if (!gameObject.activeSelf)
        {
            _wantIntro = true;
            gameObject.SetActive(true); // OnEnable 看到 _wantIntro 播进场
        }
        else
        {
            StartIn();
        }
    }

    void StartOut()
    {
        _mode = Mode.Out;
        _modeTime = 0f;
        ApplyScatter(0f, false);
    }

    void StartIn()
    {
        _mode = Mode.In;
        _modeTime = 0f;
        ApplyScatter(0f, true);
    }

    /// <summary>运行时挂到「挂机中」节点；不手动 Rebuild，靠 Awake/OnEnable 采干净基准。</summary>
    public static IdleBobbingAnim EnsureOn(Transform node)
    {
        if (node == null) return null;
        var anim = node.GetComponent<IdleBobbingAnim>();
        if (anim == null) anim = node.gameObject.AddComponent<IdleBobbingAnim>();
        return anim;
    }

    /// <summary>重采子图基准 + 分配散开方向/错峰相位（幂等）。</summary>
    public void Rebuild()
    {
        int n = transform.childCount;
        _items = new Item[n];
        float sumX = 0f, sumY = 0f;
        for (int i = 0; i < n; i++)
        {
            var rt = transform.GetChild(i) as RectTransform;
            var p = rt != null ? rt.anchoredPosition : Vector2.zero;
            sumX += p.x;
            sumY += p.y;
        }
        _centerX = n > 0 ? sumX / n : 0f;
        float centerY = n > 0 ? sumY / n : 0f;
        _halfW = 1f;
        for (int i = 0; i < n; i++)
        {
            var rt = transform.GetChild(i) as RectTransform;
            var p = rt != null ? rt.anchoredPosition : Vector2.zero;
            _halfW = Mathf.Max(_halfW, Mathf.Abs(p.x - _centerX));
        }
        for (int i = 0; i < n; i++)
        {
            var rt = transform.GetChild(i) as RectTransform;
            var p = rt != null ? rt.anchoredPosition : Vector2.zero;
            var img = rt != null ? rt.GetComponent<Image>() : null;
            // 上部往上、下部往下；横向按离中心远近漂移，形成四边散开。
            float dx = Mathf.Clamp((p.x - _centerX) / _halfW, -1f, 1f) * lateralFactor;
            float dy = p.y >= centerY ? 1f : -1f;
            var dir = new Vector2(dx, dy).normalized;
            _items[i] = new Item
            {
                rt = rt,
                img = img,
                baseX = p.x,
                baseY = p.y,
                baseAlpha = img != null ? img.color.a : 1f,
                loopPhase = Mathf.Repeat(i * phaseStep, 1f),
                dirX = dir.x,
                dirY = dir.y,
                delayOut = i * scatterStagger,
                delayIn = (n - 1 - i) * scatterStagger
            };
        }
    }

    void ApplyIdle(float time)
    {
        if (_items == null) return;
        for (int i = 0; i < _items.Length; i++)
        {
            var it = _items[i];
            if (it.rt == null) continue;
            float wave = 0.5f - 0.5f * Mathf.Cos(TwoPi(time, bobPeriod, it.loopPhase));
            var p = it.rt.anchoredPosition;
            p.y = it.baseY + wave * bobPixels;
            it.rt.anchoredPosition = p;
        }
    }

    /// <summary>incoming=false 退场：0→1 飞出+淡出；incoming=true 进场：1→0 回位+淡入（回弹）。</summary>
    void ApplyScatter(float time, bool incoming)
    {
        if (_items == null) return;
        for (int i = 0; i < _items.Length; i++)
        {
            var it = _items[i];
            if (it.rt == null) continue;
            float delay = incoming ? it.delayIn : it.delayOut;
            float d = Mathf.Clamp01((time - delay) / Mathf.Max(0.01f, scatterPeriod));
            float e = incoming ? EaseOutBack(d) : EaseOutCubic(d);
            float k = incoming ? 1f - e : e; // 退场 0→1；进场 1→0（穿过 0 后回弹）
            var p = it.rt.anchoredPosition;
            p.x = it.baseX + it.dirX * scatterPixels * k;
            p.y = it.baseY + it.dirY * scatterPixels * k;
            it.rt.anchoredPosition = p;
            if (it.img != null)
            {
                float a = incoming ? Mathf.Clamp01(d * 1.6f) : 1f - EaseOutCubic(d);
                var c = it.img.color;
                c.a = it.baseAlpha * a;
                it.img.color = c;
            }
        }
    }

    void Restore()
    {
        if (_items == null) return;
        for (int i = 0; i < _items.Length; i++)
        {
            var it = _items[i];
            if (it.rt == null) continue;
            it.rt.anchoredPosition = new Vector2(it.baseX, it.baseY);
            if (it.img != null)
            {
                var c = it.img.color;
                c.a = it.baseAlpha;
                it.img.color = c;
            }
        }
    }

    static float TwoPi(float time, float period, float phase01)
    {
        return (time / period + phase01) * Mathf.PI * 2f;
    }

    static float EaseOutCubic(float t)
    {
        float u = 1f - t;
        return 1f - u * u * u;
    }

    static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }
}
