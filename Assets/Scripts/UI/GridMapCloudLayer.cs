using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图「飘动的云」（2026-12-03 主人要求）。
/// <para>· 屏幕空间装饰层：挂在 Viewport 下、Content 之后——压在地图之上、被 Viewport 的
///   RectMask2D 裁在地图区内、又在 HUD 之下（HUD 是 root 的后续兄弟节点）；</para>
/// <para>· 云 1~2 朵只在<b>屏幕上十分之一</b>的高度带内飘（2026-12-06 主人：「天上的飘动云怎么跑到屏幕下面了，
///   我不是说只有屏幕上十分之一的位置吗」——当日整屏分布是误改，已收回）；
///   <b>云不必完整在屏内</b>（2026-12-03 主人：可以只露一部分——可探出屏顶 / 屏边）；云间防挤：槽位+抖动+与已有云保持半宽和+60px；</para>
/// <para>· 纵深分档：偶序近（大而实）、奇序远（小而淡）；速度带收窄（有的快有的慢、整体节奏一致）；</para>
/// <para>· <b>云影 = 云的附属投影</b>（2026-12-03 主人：方向必须与云一致）：每朵云 ShadowPerCloud 个
///   影子，位置恒 = 云位置 + 固定偏移（出生随机、终身不变），与云同速同向移动；偏移量大
///   （纵向 -280~-1000）→ 影子可落到屏幕中部任意位置；纯黑半透剪影（只用云图当形状）；</para>
/// <para>· 开关由数据表驱动：chapter_theme_map 表 clouds 列（off=无云），GridMapUI.Show 调
///   SetEnabled 按章开关，换章即生效；</para>
/// <para>· 所有 Image raycastTarget=false；图走 Resources.Load（56 字符 guid 口径）缺图 LogError；
///   整层随 GridMapUI root 显隐：进战斗 / 收起地图自动停，零额外状态。</para>
/// </summary>
public class GridMapCloudLayer : MonoBehaviour
{
    const string Dir = "UI/Art/格子地图/cloud/";

    /// <summary>云素材池（云本体按序取前 N 朵）。</summary>
    static readonly string[] CloudNames =
    {
        "grid_cloud_01", "grid_cloud_02", "grid_cloud_03",
        "grid_cloud_04", "grid_cloud_05", "grid_cloud_06",
    };
    static readonly float[] CloudWidths = { 230f, 225f, 155f, 215f, 175f, 130f };

    // ── 数量（2026-12-03 主人拍板：云 1~2 朵；影子跟云，每朵 2 个）────
    /// <summary>云本体数量。【2026-12-07 主人「周边的云可以多点」】2→4。</summary>
    const int CloudCount = 4;
    /// <summary>每朵云的影子数（影子 = 云的投影，方向与云一致）。</summary>
    const int ShadowPerCloud = 2;

    // ── 观感参数（调观感只动这几个数）─────────────────────────────
    /// <summary>
    /// 云影不透明度（染黑）。2026-12-03 拍板 0.32，2026-12-04 主人反馈"没看到云的阴影"：
    /// 地图底是近黑（Dim 0.04/0.05/0.08 + 章节虚化背景），0.32 纯黑半透叠上去几乎看不出 →
    /// 提到 0.5 增加对比度；若仍看不到看诊断日志判断是没铺还是太淡。
    /// </summary>
    const float ShadowAlpha = 0.5f;
    /// <summary>云影纵向压扁（贴地透视感）。</summary>
    const float ShadowSquash = 0.72f;
    /// <summary>影子宽 = 宿主云宽 × 此范围（投影透视：影子比云小）。</summary>
    const float ShadowWMinK = 0.55f;   const float ShadowWMaxK = 0.9f;
    /// <summary>影子相对云的横向偏移范围（px，随机可左可右）。</summary>
    const float ShadowDx = 180f;
    /// <summary>影子纵向落点带（相对视口中心 ×vh）：上=云带下方，下=近屏底（部分出屏也行）。</summary>
    const float ShadowYTopRatio = 0.33f;   const float ShadowYBottomRatio = -0.47f;
    /// <summary>云上下浮动时影子只跟一部分（有高度差的感觉）。</summary>
    const float ShadowBobDamp = 0.35f;

    // ── 云带与节奏 ────────────────────────────────────────────────
    /// <summary>
    /// 云带纵向范围（相对视口中心，×vh）：只在屏幕顶部上 1/10 带内。
    /// 【2026-12-06 主人反馈「天上的飘动云怎么跑到屏幕下面了，我不是说只有屏幕上十分之一的位置吗」】
    /// 当日曾误扩成整屏（0.50 ~ -0.42），云铺到地图下方 → 收回：下缘钳回 0.40（上 1/10 线）。
    /// </summary>
    const float CloudYTopRatio = 0.50f;      // 上缘：可探出屏顶（云不必完整在屏内）
    const float CloudYBottomRatio = 0.40f;  // 下缘：上 1/10 线——云只出现在屏幕顶部十分之一
    const float CloudAlphaMin = 0.88f;
    const float CloudAlphaMax = 0.98f;
    /// <summary>回绕时完全出屏的额外余量（px）。</summary>
    const float WrapMargin = 60f;

    class CloudUnit
    {
        public RectTransform Node;
        public CloudUnit Host;            // 非空 = 影子：位置恒 = 宿主云位置 + 固定偏移（方向与云一致）
        public float AttachDx, AttachDy;  // 影子相对宿主的偏移（出生随机、终身不变）
        public float Width;               // 云体实际宽（影子按它取比例）
        public float BaseX, BaseY;
        public float Speed, BobAmp, BobFreq, Phase;
        public float HalfW;
    }

    static GridMapCloudLayer _instance;
    readonly List<CloudUnit> _units = new List<CloudUnit>();
    RectTransform _host;
    Transform _shadowRoot, _cloudRoot;
    System.Random _rng;
    Sprite[] _sprites;
    bool _inited;
    float _time;

    /// <summary>建云层（GridMapUI.Build 期调用）：必须在 Content 之后建（后建后画，压在地图上）。默认关，Show 按章开。</summary>
    public static void Create(RectTransform viewport)
    {
        if (viewport == null) return;
        var existing = viewport.Find("CloudLayer");
        if (existing != null) { _instance = existing.GetComponent<GridMapCloudLayer>(); return; }   // 幂等
        var go = new GameObject("CloudLayer", typeof(RectTransform), typeof(GridMapCloudLayer));
        go.transform.SetParent(viewport, false);
        _instance = go.GetComponent<GridMapCloudLayer>();
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        go.SetActive(false);   // 默认关：GridMapUI.Show 按章开关（chapter_theme_map 表 clouds 列）
    }

    /// <summary>按章开关云层（GridMapUI.Show 调）：chapter_theme_map 表 clouds 列驱动，off=无云。</summary>
    public static void SetEnabled(bool on)
    {
        if (_instance == null) return;   // 未建层 / 已销毁：忽略
        _instance.gameObject.SetActive(on);
    }

    /// <summary>首次 Update 且 rect 就绪后才铺云（Build 期 RectTransform 可能还没算尺寸）。</summary>
    void OnInit()
    {
        _host = (RectTransform)transform;
        _rng = new System.Random(20261203);
        _shadowRoot = MakeContainer("CloudShadows");   // 先建先画：影子永远在云体下面
        _cloudRoot = MakeContainer("CloudBodies");

        _sprites = new Sprite[CloudNames.Length];
        bool any = false;
        for (int i = 0; i < CloudNames.Length; i++)
        {
            _sprites[i] = Resources.Load<Sprite>(Dir + CloudNames[i]);
            if (_sprites[i] == null) Debug.LogError("[GridMapCloudLayer] 缺云图: " + Dir + CloudNames[i]);
            else any = true;
        }
        if (!any) return;   // 一张都没有：LogError 已喊，保持空层并停更

        float vw = _host.rect.width, vh = _host.rect.height;
        // 云 + 每朵云的附属影子（影子容器先建先画，绘制顺序天然在云体之下）
        for (int i = 0; i < CloudCount && _sprites[i % CloudNames.Length] != null; i++)
        {
            CloudUnit cloud = SpawnCloud(_sprites[i % CloudNames.Length], CloudWidths[i % CloudNames.Length], vw, vh, i);
            _units.Add(cloud);
            for (int s = 0; s < ShadowPerCloud; s++)
                _units.Add(SpawnShadow(cloud, _sprites[(i + s + 1) % CloudNames.Length], vw, vh, i * 10 + s));
        }
        if (_units.Count > 0) _inited = true;
        // 【2026-12-04 诊断】确认云层真的铺开、云本体/阴影节点数量与位置（"没看到阴影"排查）
        int shadowCount = 0, bodyCount = 0;
        for (int i = 0; i < _units.Count; i++)
        {
            if (_units[i].Host != null) shadowCount++; else bodyCount++;
        }
        Debug.Log($"[GridMapCloud] 铺云完成 rect={vw:F0}x{vh:F0} 云={bodyCount} 影={shadowCount} shadowAlpha={ShadowAlpha:0.00}");
    }

    Transform MakeContainer(string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return go.transform;
    }

    CloudUnit SpawnCloud(Sprite sp, float baseWidth, float vw, float vh, int seed)
    {
        // 纵深分档（2026-12-03 主人：有的近有的远）：偶序近（大而实）、奇序远（小而淡）
        float depth = seed % 2 == 0 ? Rand(1.0f, 1.2f) : Rand(0.72f, 0.9f);
        float rw = baseWidth * depth;
        float rh = rw * sp.rect.height / Mathf.Max(1f, sp.rect.width);
        float sizeT = Mathf.InverseLerp(130f, 230f, baseWidth);
        // 速度带收窄（2026-12-03 主人：有的快有的慢，但整体速度差不多）
        float speed = Mathf.Lerp(16f, 26f, sizeT) * Rand(0.9f, 1.1f);
        float alpha = Mathf.Lerp(CloudAlphaMin, CloudAlphaMax, sizeT);

        var u = new CloudUnit();
        u.Node = MakeImage(_cloudRoot, "Cloud_" + seed, sp, new Vector2(rw, rh), new Color(1f, 1f, 1f, alpha));
        u.Width = rw;
        u.Speed = speed;
        u.BobAmp = Rand(4f, 9f);
        u.BobFreq = Rand(0.4f, 0.7f);
        u.Phase = Rand(0f, Mathf.PI * 2f);
        u.HalfW = rw * 0.5f;
        u.BaseY = RandCloudBandY(vh, rh * 0.5f);
        // 槽位+抖动（基于 seed 均分屏宽）
        float slot = (seed + 0.5f) / CloudCount;
        u.BaseX = (slot + Rand(-0.12f, 0.12f) - 0.5f) * vw;
        // 防挤：与已有云保持 半宽和+60px，近了直接推开（2026-12-03 主人：云不要挤到一起）
        for (int j = 0; j < _units.Count; j++)
        {
            if (_units[j].Host != null) continue;   // 只和云比，影子不管
            float gap = u.HalfW + _units[j].HalfW + 60f;
            if (Mathf.Abs(u.BaseX - _units[j].BaseX) < gap)
                u.BaseX = _units[j].BaseX + gap * (u.BaseX >= _units[j].BaseX ? 1f : -1f);
        }
        // 允许半朵出屏（2026-12-03 主人：云不必完整在屏内，可以只露一部分）
        u.BaseX = Mathf.Clamp(u.BaseX, -vw * 0.5f - u.HalfW * 0.5f, vw * 0.5f + u.HalfW * 0.5f);
        Apply(u, 0f);
        return u;
    }

    /// <summary>云影（宿主云的附属投影）：位置恒 = 云位置 + 固定偏移，与云同速同向；偏移大 → 影子可落到屏中任意位置。</summary>
    CloudUnit SpawnShadow(CloudUnit host, Sprite sp, float vw, float vh, int seed)
    {
        float rw = host.Width * Rand(ShadowWMinK, ShadowWMaxK);
        float rh = rw * sp.rect.height / Mathf.Max(1f, sp.rect.width) * ShadowSquash;

        var u = new CloudUnit();
        u.Host = host;
        u.Node = MakeImage(_shadowRoot, "CloudShadow_" + seed, sp,
            new Vector2(rw, rh), new Color(0f, 0f, 0f, ShadowAlpha));
        u.HalfW = rw * 0.5f;
        u.AttachDx = Rand(-ShadowDx, ShadowDx);
        // 影子纵向落点直接在散布带里随机（上=云带下方、下=近屏底），反推相对云的固定偏移
        float targetY = Rand(vh * ShadowYBottomRatio, Mathf.Max(vh * ShadowYBottomRatio + 1f, vh * ShadowYTopRatio));
        u.AttachDy = targetY - host.BaseY;
        Apply(u, 0f);
        return u;
    }

    /// <summary>
    /// 云中心 y 取值：只在上 1/10 带（CloudYBottomRatio×vh ~ CloudYTopRatio×vh + 半高×0.4 上探屏顶；
    /// 云不必完整在屏内，可以只露一部分）。
    /// </summary>
    float RandCloudBandY(float vh, float halfH)
    {
        float top = vh * CloudYTopRatio + halfH * 0.4f;   // 探出屏顶：最多露约三成下摆在屏内
        float bottom = vh * CloudYBottomRatio;
        return Rand(bottom, Mathf.Max(bottom + 1f, top));
    }

    float Rand(float min, float max)
    {
        return min + (float)_rng.NextDouble() * (max - min);
    }

    static RectTransform MakeImage(Transform parent, string name, Sprite sp, Vector2 size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sp;
        img.color = color;
        img.raycastTarget = false;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        return rt;
    }

    /// <summary>云回绕进场：重掷云带高度与浮动节奏（影子随宿主自动跟随，不用管）。</summary>
    void Reroll(CloudUnit u)
    {
        float vh = _host.rect.height;
        u.BaseY = RandCloudBandY(vh, u.Node.rect.height * 0.5f);
        u.Phase = Rand(0f, Mathf.PI * 2f);
        u.BobAmp = Rand(4f, 9f);
    }

    void Apply(CloudUnit u, float t)
    {
        if (u.Host != null)
        {
            // 影子：位置 = 宿主云位置 + 固定偏移（同速同向，方向恒与云一致）
            float hostBob = Mathf.Sin(t * u.Host.BobFreq + u.Host.Phase) * u.Host.BobAmp;
            u.Node.anchoredPosition = new Vector2(
                u.Host.BaseX + u.AttachDx,
                u.Host.BaseY + u.AttachDy + hostBob * ShadowBobDamp);
            return;
        }
        float bob = Mathf.Sin(t * u.BobFreq + u.Phase) * u.BobAmp;
        u.Node.anchoredPosition = new Vector2(u.BaseX, u.BaseY + bob);
    }

    void Update()
    {
        if (_host == null) _host = (RectTransform)transform;
        if (!_inited)
        {
            if (_host.rect.width < 1f) return;   // 等 rect 就绪再铺云
            OnInit();
            if (!_inited) { enabled = false; return; }   // 全缺图：LogError 已喊，停更
            return;
        }

        float dt = Time.deltaTime;
        _time += dt;
        float halfVw = _host.rect.width * 0.5f;
        for (int i = 0; i < _units.Count; i++)
        {
            CloudUnit u = _units[i];
            if (u.Host != null) { Apply(u, _time); continue; }   // 影子不独立推进：随宿主派生
            u.BaseX += u.Speed * dt;
            if (u.BaseX - u.HalfW > halfVw + WrapMargin)
            {
                u.BaseX = -halfVw - u.HalfW - WrapMargin;
                Reroll(u);
            }
            Apply(u, _time);
        }
    }
}
