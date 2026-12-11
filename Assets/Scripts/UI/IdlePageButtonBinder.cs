using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机页按钮接线（2026-12-09 主人「又加了抽装备按钮和挂机宝箱按钮 接上」）。
/// <para>单一职责：按名字在 BattleUI_New 下找「挂机宝箱」「BtnEquip」两个按钮节点，</para>
/// <para>补 Button 组件（主人摆的只有 RectTransform），接点击逻辑。</para>
/// <para>· 挂机宝箱 → 实例化主人新摆的《挂机奖励Popup》弹窗（图标网格5个一行、自适应，收取走 Claim 弹获得 toast）；</para>
/// <para>· BtnEquip → 调 RiftEquipGenerator 生成一件装备 + ItemGrantSystem 入仓库。</para>
/// <para>· 【2026-12-10】prefab 美术节点「挂机中」「关卡」：前者逐字上浮动画，后者接真关号；挂机态显示，战斗态隐藏。</para>
/// </summary>
public class IdlePageButtonBinder : MonoBehaviour
{
    const string ChestNode = "挂机宝箱";
    const string EquipNode = "BtnEquip";
    // 【2026-12-09 主人「抽奖按钮是不是没接代码」】右下角「抽奖」节点（prefab 里只有 RectTransform）。
    const string DrawNode = "抽奖";

    Button _chestBtn;
    Button _equipBtn;
    Button _drawBtn;
    Text _drawCostText;   // 「抽奖」节点下 BtnEquip/Cost：prefab 写死 10000，运行时刷 IdleDrawSystem.DrawCost 真值
    IdleRewardPopup _chestPopup;
    // 【2026-12-10】改绑 prefab 主人新摆的美术节点，不再代码 new 文字（避免两套并存）。
    GameObject _idleBadge;      // 「挂机中」节点（4 字 + 3 点的逐字图）
    IdleBobbingAnim _idleAnim;  // 挂机中逐字上浮 + 四边散开/聚合动画
    GameObject _stageBadge;     // 「关卡」节点
    Text _stageText;            // 「关卡」节点下的 Text (Legacy)
    AdventureBattleStateDriver _driver;

    // 【2026-12-10】节点名来自 prefab（主人摆的位置即真值，代码不再改坐标）。
    const string IdleBadgeNode = "挂机中";
    const string StageBadgeNode = "关卡";

    void Start()
    {
        FindAndWire();
        BindIdleBadge();
        BindStageBadge();
        HookStateDriver();
    }

    void FindAndWire()
    {
        // 挂机宝箱按钮
        var chestTf = FindDeep(transform, ChestNode);
        if (chestTf != null)
        {
            _chestBtn = chestTf.GetComponent<Button>() ?? chestTf.gameObject.AddComponent<Button>();
            _chestBtn.onClick.AddListener(OnChestClicked);
        }
        else
        {
            Debug.LogError("[IdlePageButtonBinder] 找不到「" + ChestNode + "」按钮节点（不兜底）");
        }

        // 抽装备按钮
        var equipTf = FindDeep(transform, EquipNode);
        if (equipTf != null)
        {
            _equipBtn = equipTf.GetComponent<Button>() ?? equipTf.gameObject.AddComponent<Button>();
            _equipBtn.onClick.AddListener(OnEquipClicked);
        }
        else
        {
            Debug.LogError("[IdlePageButtonBinder] 找不到「" + EquipNode + "」按钮节点（不兜底）");
        }

        // 抽奖按钮：接挂机抽奖唯一出口 IdleDrawSystem.Draw() + toast 反馈。
        var drawTf = FindDeep(transform, DrawNode);
        if (drawTf != null)
        {
            _drawBtn = drawTf.GetComponent<Button>() ?? drawTf.gameObject.AddComponent<Button>();
            _drawBtn.onClick.AddListener(OnDrawClicked);
            // 【2026-12-10 主人「抽奖还是没接代码 还显示10000」】prefab 里「抽奖/BtnEquip/Cost」写死 10000，
            // 点击其实已接 IdleDrawSystem.Draw()，但价格文字从没刷真值 → 看起来像没接代码。
            // 这里绑该 Cost 文本（BtnEquip 下），刷成单抽真源 DrawCost（=40），不改 prefab/美术。
            var drawEquipTf = FindDeep(drawTf, EquipNode);
            _drawCostText = drawEquipTf != null ? FindDeep(drawEquipTf, "Cost")?.GetComponent<Text>() : null;
            if (_drawCostText != null)
                _drawCostText.text = IdleDrawSystem.DrawCost.ToString();
            else
                Debug.LogError("[IdlePageButtonBinder]「" + DrawNode + "/" + EquipNode + "/Cost」找不到——抽奖价格仍显示 prefab 写死的 10000（不兜底）");
        }
        else
        {
            Debug.LogError("[IdlePageButtonBinder] 找不到「" + DrawNode + "」按钮节点（不兜底）");
        }
    }

    /// <summary>【2026-12-10】绑定 prefab 的「挂机中」逐字美术节点，挂逐字上浮动画（战斗态隐藏、挂机态显示）。</summary>
    void BindIdleBadge()
    {
        var badge = FindDeep(transform, IdleBadgeNode);
        if (badge == null)
        {
            Debug.LogError("[IdlePageButtonBinder] 找不到「" + IdleBadgeNode + "」美术节点（不兜底）");
            return;
        }
        _idleBadge = badge.gameObject;
        _idleAnim = IdleBobbingAnim.EnsureOn(badge);
        Debug.Log("[IdlePageButtonBinder] 挂机中节点已接动画，子图数=" + badge.childCount);
    }

    /// <summary>【2026-12-10】绑定 prefab「关卡」节点下的美术字 Text，真源 ChapterManager.GetCurrentStageDisplayName（1~80）。</summary>
    void BindStageBadge()
    {
        var badge = FindDeep(transform, StageBadgeNode);
        if (badge == null)
        {
            Debug.LogError("[IdlePageButtonBinder] 找不到「" + StageBadgeNode + "」美术节点（不兜底）");
            return;
        }
        _stageBadge = badge.gameObject;
        _stageText = badge.GetComponentInChildren<Text>(true);
        if (_stageText == null)
        {
            Debug.LogError("[IdlePageButtonBinder]「关卡」节点下没有 Text 组件（不兜底）");
            return;
        }
        ApplyStageText();
    }

    /// <summary>把真关号写进美术字（prefab 原文「第1关」紧凑格式，无空格）。</summary>
    void ApplyStageText()
    {
        var cm = ChapterManager.Instance;
        if (cm == null)
        {
            Debug.LogError("[IdlePageButtonBinder] ChapterManager 未就绪，关卡号不刷新");
            return;
        }
        _stageText.text = "第" + cm.GetCurrentStageDisplayName() + "关";
    }

    /// <summary>订阅状态机：战斗开始隐藏文字，回挂机态再显示。</summary>
    void HookStateDriver()
    {
        _driver = GetComponent<AdventureBattleStateDriver>();
        if (_driver == null)
        {
            Debug.LogWarning("[IdlePageButtonBinder] 同物体上没找到 AdventureBattleStateDriver，挂机文字不随战斗隐藏");
            return;
        }
        _driver.OnBattleStarted += HideIdleText;
        _driver.OnReturnedIdle += ShowIdleText;
    }

    /// <summary>低频刷新全局关号（主线推进后「第N关」要跟着变），0.5s 一次足够。</summary>
    void Update()
    {
        if (_stageText == null || !_stageText.gameObject.activeInHierarchy) return;
        _refreshTimer -= Time.unscaledDeltaTime;
        if (_refreshTimer > 0f) return;
        _refreshTimer = 0.5f;
        var cm = ChapterManager.InstanceQuiet;
        if (cm == null) return;
        string s = "第" + cm.GetCurrentStageDisplayName() + "关";
        if (_stageText.text != s) _stageText.text = s;
    }
    float _refreshTimer;

    void HideIdleText()
    {
        // 【2026-12-10】挂机中：逐字朝四边飞散消失（上部往上、下部往下），播完由动画自身隐藏。
        if (_idleAnim != null) _idleAnim.PlayOut();
        else if (_idleBadge != null) _idleBadge.SetActive(false);
        // 关卡号是挂机页展示，战斗态由战斗 HUD 显示关卡，这里一并收起避免两处并存（单字直接隐藏）。
        if (_stageBadge != null) _stageBadge.SetActive(false);
    }

    void ShowIdleText()
    {
        // 【2026-12-10】挂机中：逐字从四边聚合回来，顺序与退场相反。
        if (_idleAnim != null) _idleAnim.PlayIn();
        else if (_idleBadge != null) _idleBadge.SetActive(true);
        if (_stageBadge != null) _stageBadge.SetActive(true);
    }

    void OnDestroy()
    {
        if (_driver != null)
        {
            _driver.OnBattleStarted -= HideIdleText;
            _driver.OnReturnedIdle -= ShowIdleText;
        }
    }

    /// <summary>挂机宝箱 → 弹出主人新摆的《挂机奖励Popup》（图标网格5个一行、面板随内容自适应；再点一次=收起）。</summary>
    void OnChestClicked()
    {
        if (_chestPopup != null && _chestPopup.gameObject.activeInHierarchy)
        {
            // 已弹出 → 收起
            _chestPopup.Close();
            return;
        }

        // 弹出挂机奖励弹窗
        _chestPopup = IdleRewardPopup.Create(transform);
    }

    /// <summary>抽装备 → 生成一件装备 + 入仓库（走 ItemGrantSystem 唯一出口）。</summary>
    void OnEquipClicked()
    {
        var cfg = ConfigManager.Instance;
        if (cfg == null)
        {
            Debug.LogError("[IdlePageButtonBinder] ConfigManager 为空，无法抽装备");
            return;
        }

        var inst = cfg.GetRandomEquipInstances(1, 1, 0, StageType.Normal, GameConfig.RIFT_DROP_ATTR_BONUS);
        if (inst == null || inst.Count == 0)
        {
            Debug.LogError("[IdlePageButtonBinder] 装备生成失败：GetRandomEquipInstances 返回空");
            return;
        }

        var equip = inst[0];
        if (!ItemGrantSystem.GrantEquipInstance(equip))
        {
            Debug.LogError("[IdlePageButtonBinder] 装备入仓库失败：" + (equip.templateId ?? "?"));
            return;
        }

        GlobalToastUI.Show("获得【" + (equip.equipName ?? "装备") + "】！", true);
        // 【2026-12-11】抽装备掉落演出（图标掉到地图弹一下 + 品质光；白/绿不加光）
        IdleEquipDropShow.Play(equip);
        // 【2026-12-11】替换判定：装备已入池=穿上，同槽有旧件则排队弹对比窗
        IdleEquipReplaceQueue.Enqueue(equip);
        Debug.Log("[IdlePageButtonBinder] 抽装备成功：" + equip.equipName);
    }

    /// <summary>右下角「抽奖」→ 挂机抽奖唯一出口，结果用 toast 反馈（浮层已撤，不弹面板）。</summary>
    void OnDrawClicked()
    {
        var result = IdleDrawSystem.Draw();
        GlobalToastUI.Show(result.message, true);
        // 【2026-12-11】挂机抽奖掉落演出 + 替换判定（成功出装才播；白/绿不加光）
        if (result.success)
        {
            IdleEquipDropShow.Play(result.equip);
            IdleEquipReplaceQueue.Enqueue(result.equip);
        }
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var r = FindDeep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
