using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机宝箱按钮（2026-12-09 三段标志流转 UI）。
/// <para>· 显示宝箱进度条 + 当前轮内标志按钮（免费 / 看广告 / 钻石加速）；</para>
/// <para>· 标志流转：免费按钮 → 免费领过后变「看广告」→ 广告加速后变「钻石」→ 钻石加速后回免费；</para>
/// <para>· 进度满 + 当前标志 = 按钮可点；进度未满 = 进度条可见、按钮灰。</para>
/// </summary>
public class IdleChestButton : MonoBehaviour
{
    const float RefreshInterval = 0.5f;
    const int BarH = 8;
    const float BtnW = 120f;
    const float BtnH = 40f;

    Image _progressBar;
    Image _progressFill;
    Button _stageBtn;
    Text _stageLabel;
    float _timer;
    bool _built;

    /// <summary>代码生成挂机宝箱按钮到 parent。</summary>
    public static IdleChestButton Create(Transform parent)
    {
        var go = new GameObject("IdleChestButton", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 160f);
        rt.sizeDelta = new Vector2(BtnW + 16f, BtnH + BarH + 8f);

        var bar = go.AddComponent<IdleChestButton>();
        bar.Build();
        return bar;
    }

    void Build()
    {
        if (_built) return;
        _built = true;

        // 进度条底
        var barGo = new GameObject("ProgressBar", typeof(RectTransform), typeof(Image));
        barGo.transform.SetParent(transform, false);
        var barRt = barGo.GetComponent<RectTransform>();
        barRt.anchorMin = new Vector2(0f, 1f);
        barRt.anchorMax = new Vector2(1f, 1f);
        barRt.pivot = new Vector2(0.5f, 1f);
        barRt.offsetMin = new Vector2(0f, -BarH - 4f);
        barRt.offsetMax = Vector2.zero;
        _progressBar = barGo.GetComponent<Image>();
        _progressBar.color = new Color(0.15f, 0.12f, 0.08f, 0.9f);
        _progressBar.type = Image.Type.Filled;
        _progressBar.fillMethod = Image.FillMethod.Horizontal;
        _progressBar.fillOrigin = (int)Image.OriginHorizontal.Left;

        // 进度条填充（用同一个 Image 的 fillAmount，不需要子节点）
        // _progressBar.fillAmount 直接控制

        // 按钮
        var btnGo = new GameObject("StageButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(transform, false);
        var btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = new Vector2(0f, 0f);
        btnRt.anchorMax = new Vector2(1f, 1f);
        btnRt.offsetMin = new Vector2(0f, 0f);
        btnRt.offsetMax = new Vector2(0f, -BarH - 4f);
        var btnImg = btnGo.GetComponent<Image>();
        btnImg.color = new Color(0.2f, 0.16f, 0.08f, 0.95f);

        // 按钮文字
        var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelGo.transform.SetParent(btnGo.transform, false);
        var labelRt = labelGo.GetComponent<RectTransform>();
        labelRt.anchorMin = Vector2.zero;
        labelRt.anchorMax = Vector2.one;
        labelRt.offsetMin = Vector2.zero;
        labelRt.offsetMax = Vector2.zero;
        _stageLabel = labelGo.GetComponent<Text>();
        _stageLabel.font = GameFonts.GetChinese();
        _stageLabel.fontSize = 16;
        _stageLabel.fontStyle = FontStyle.Bold;
        _stageLabel.color = new Color(1f, 0.9f, 0.5f);
        _stageLabel.alignment = TextAnchor.MiddleCenter;
        _stageLabel.raycastTarget = false;

        _stageBtn = btnGo.GetComponent<Button>();
        _stageBtn.onClick.AddListener(OnStageClicked);

        _timer = RefreshInterval;
    }

    void Update()
    {
        _timer -= Time.unscaledDeltaTime;
        if (_timer > 0f) return;
        _timer = RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        if (_progressBar == null || _stageLabel == null) return;

        float progress = IdleChestSystem.Progress;
        _progressBar.fillAmount = Mathf.Clamp01(progress / IdleConfig.ChestProgressMax);

        var stage = IdleChestSystem.CurrentStage;
        bool canClaim = IdleChestSystem.CanClaim;
        string label;
        bool enabled;

        switch (stage)
        {
            case IdleChestSystem.ChestClaimStage.Free:
                label = canClaim ? "免费领取" : "宝箱充能中…";
                enabled = canClaim;
                break;
            case IdleChestSystem.ChestClaimStage.Ad:
                label = "看广告加速";
                enabled = true;
                break;
            case IdleChestSystem.ChestClaimStage.Diamond:
                label = "钻石加速 ×" + IdleChestSystem.DiamondAccelPrice;
                enabled = true;
                break;
            default:
                label = "宝箱";
                enabled = false;
                break;
        }

        _stageLabel.text = label;
        _stageBtn.interactable = enabled;
    }

    void OnStageClicked()
    {
        var stage = IdleChestSystem.CurrentStage;
        switch (stage)
        {
            case IdleChestSystem.ChestClaimStage.Free:
                var result = IdleChestSystem.TryClaimFree();
                if (result == null)
                    UIManager.Instance?.ShowToast("宝箱还没满，再等等", true);
                break;

            case IdleChestSystem.ChestClaimStage.Ad:
                IdleChestSystem.TryClaimAd("idle_chest", null);
                break;

            case IdleChestSystem.ChestClaimStage.Diamond:
                IdleChestSystem.TryClaimDiamond("挂机宝箱加速",
                    "加速 1 次 = 挂机 4 小时收集量，进度直接拉满", null);
                break;
        }
    }
}
