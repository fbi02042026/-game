using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 冒险界面状态机（2026-12-09 主人拍板口径）。
/// 单一职责：管理「挂机 ↔ 战斗」两态的界面切换——
/// · 挂机态：map 在 y=220，战斗面板隐藏，5 入口 + 两侧玩法可见
/// · 战斗态：map 升到 y=700；战斗面板**同幅跟着升**（与 map 一起上移，2026-12-10 主人拍板）；
///          5 入口 + 两侧玩法**反向同幅往下**（滑出屏幕，不被 map 盖住）
/// · 战斗结束：上层弹 BattleSettlementUI（下一关 / 返回）；点返回才回落回挂机态
/// 节点全部 Inspector 指定，不改预制体结构。
/// </summary>
public class AdventureBattleStateDriver : MonoBehaviour
{
    [Header("状态节点（Inspector 指定）")]
    [Tooltip("战斗地图节点：挂机 y=220 / 战斗 y=700")]
    [SerializeField] RectTransform _map;
    [Tooltip("下面的战斗面板（角色栏/技能栏/装备栏容器）：与 map 同幅升降，挂机隐藏")]
    [SerializeField] RectTransform _battlePanel;
    [Tooltip("5 入口 + 两侧玩法按钮：与 map 反向同幅移动（map 升它们降）")]
    [SerializeField] List<RectTransform> _chromeNodes = new List<RectTransform>();
    [Tooltip("下一关按钮（挂机态主行动键）")]
    [SerializeField] Button _nextStageBtn;

    [Header("位置常量（主人 2026-12-09 定）")]
    [SerializeField] float _mapYIdle = 220f;
    [SerializeField] float _mapYBattle = 700f;
    [SerializeField] float _moveDuration = 0.35f;

    /// <summary>进入战斗态时触发（上层接起局）。</summary>
    public event System.Action OnBattleStarted;
    /// <summary>回到挂机态时触发（上层接复位/挂机恢复）。</summary>
    public event System.Action OnReturnedIdle;
    /// <summary>战斗结束要弹结算弹窗（上层接 BattleSettlementUI.Show，返回回调=ReturnIdle）。</summary>
    public event System.Action<System.Action> OnBattleFinished;

    bool _battle;
    Coroutine _move;

    void Start()
    {
        // 【2026-12-10 主人拍板】挂机态 map Y 固定 200。_mapYIdle 是 SerializeField，
        // 预制体里序列化的旧值（220）会压过代码默认值，这里运行时强制覆盖，不动预制体。
        _mapYIdle = 200f;
        if (_nextStageBtn != null)
            _nextStageBtn.onClick.AddListener(EnterBattle);
        SetIdleImmediate();
    }

    /// <summary>点「下一关」：界面升战斗态。</summary>
    public void EnterBattle()
    {
        if (_battle) return;
        _battle = true;
        StartMove();
        OnBattleStarted?.Invoke();
    }

    /// <summary>战斗结束通知（由上层接 BattleSettlementUI 后调用本方法弹返回回调）。</summary>
    public void NotifyBattleFinished() => OnBattleFinished?.Invoke(ReturnIdle);

    /// <summary>点结算弹窗「返回」：整体降回挂机态。</summary>
    public void ReturnIdle()
    {
        if (!_battle) return;
        _battle = false;
        StartMove();
        OnReturnedIdle?.Invoke();
    }

    /// <summary>直接置挂机态（无动画，进界面初始化用）。</summary>
    void SetIdleImmediate()
    {
        _battle = false;
        if (_map != null) _map.anchoredPosition = new Vector2(0f, _mapYIdle);
        if (_battlePanel != null)
        {
            // 【2026-12-10 主人拍板】挂机态面板归底 y=0 并隐藏；开战随 map 同幅上移。
            _battlePanelStart = new Vector2(0f, 0f);
            _battlePanel.gameObject.SetActive(false);
        }
        for (int i = 0; i < _chromeNodes.Count; i++)
        {
            if (_chromeNodes[i] == null) continue;
            _chromeStarts[_chromeNodes[i]] = _chromeNodes[i].anchoredPosition;
            _chromeNodes[i].gameObject.SetActive(true);
        }
    }

    readonly Dictionary<RectTransform, Vector2> _chromeStarts = new Dictionary<RectTransform, Vector2>();
    Vector2 _battlePanelStart;

    void StartMove()
    {
        if (_move != null) StopCoroutine(_move);
        _move = StartCoroutine(MoveRoutine());
    }

    /// <summary>map 升 Δ、战斗面板同幅升 Δ、5 入口+两侧玩法降 Δ（反向同幅）。</summary>
    IEnumerator MoveRoutine()
    {
        if (_map == null) yield break;

        Vector2 from = _map.anchoredPosition;
        float targetY = _battle ? _mapYBattle : _mapYIdle;
        float delta = targetY - from.y;

        if (_battlePanel != null)
        {
            // 【2026-12-10 主人拍板】开战显示、随 map 同幅上移；回挂机隐藏。
            _battlePanel.gameObject.SetActive(_battle);
        }
        var chromeStarts = new Dictionary<RectTransform, Vector2>();
        for (int i = 0; i < _chromeNodes.Count; i++)
        {
            if (_chromeNodes[i] == null) continue;
            chromeStarts[_chromeNodes[i]] = _chromeNodes[i].anchoredPosition;
            _chromeNodes[i].gameObject.SetActive(true);
        }

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / Mathf.Max(0.01f, _moveDuration);
            float e = EaseOutCubic(t);
            _map.anchoredPosition = new Vector2(from.x, from.y + delta * e);
            if (_battlePanel != null)
                _battlePanel.anchoredPosition = _battlePanelStart + new Vector2(0f, delta * e);
            foreach (var kv in chromeStarts)
                kv.Key.anchoredPosition = kv.Value + new Vector2(0f, -delta * e);
            yield return null;
        }

        _map.anchoredPosition = new Vector2(from.x, targetY);
        if (_battlePanel != null)
            _battlePanel.anchoredPosition = _battlePanelStart + new Vector2(0f, delta);
        foreach (var kv in chromeStarts)
            kv.Key.anchoredPosition = kv.Value + new Vector2(0f, -delta);

        _move = null;
    }

    static float EaseOutCubic(float t) => 1f - (1f - t) * (1f - t) * (1f - t);
}
