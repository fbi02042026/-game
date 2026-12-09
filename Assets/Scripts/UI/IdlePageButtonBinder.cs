using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机页按钮接线（2026-12-09 主人「又加了抽装备按钮和挂机宝箱按钮 接上」）。
/// <para>单一职责：按名字在 BattleUI_New 下找「挂机宝箱」「BtnEquip」两个按钮节点，</para>
/// <para>补 Button 组件（主人摆的只有 RectTransform），接点击逻辑。</para>
/// <para>· 挂机宝箱 → 实例化 IdleChestButton 弹出宝箱界面（进度条 + 三段标志按钮）；</para>
/// <para>· BtnEquip → 调 RiftEquipGenerator 生成一件装备 + ItemGrantSystem 入仓库。</para>
/// <para>· 屏幕中央「挂机中。。。」文字：挂机态显示，点开始战斗后隐藏，回挂机态再显示。</para>
/// </summary>
public class IdlePageButtonBinder : MonoBehaviour
{
    const string ChestNode = "挂机宝箱";
    const string EquipNode = "BtnEquip";

    Button _chestBtn;
    Button _equipBtn;
    IdleChestButton _chestPopup;
    Text _idleText;
    AdventureBattleStateDriver _driver;

    void Start()
    {
        FindAndWire();
        CreateIdleText();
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
    }

    /// <summary>屏幕中央「挂机中。。。」文字（挂机态显示，战斗态隐藏）。</summary>
    void CreateIdleText()
    {
        var go = new GameObject("IdleText", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(400f, 60f);

        _idleText = go.GetComponent<Text>();
        _idleText.font = GameFonts.GetChinese();
        _idleText.fontSize = 28;
        _idleText.fontStyle = FontStyle.Bold;
        _idleText.color = new Color(1f, 0.92f, 0.6f, 0.85f);
        _idleText.alignment = TextAnchor.MiddleCenter;
        _idleText.raycastTarget = false;
        _idleText.text = "挂机中。。。";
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

    void HideIdleText()
    {
        if (_idleText != null) _idleText.gameObject.SetActive(false);
    }

    void ShowIdleText()
    {
        if (_idleText != null) _idleText.gameObject.SetActive(true);
    }

    void OnDestroy()
    {
        if (_driver != null)
        {
            _driver.OnBattleStarted -= HideIdleText;
            _driver.OnReturnedIdle -= ShowIdleText;
        }
    }

    /// <summary>挂机宝箱 → 实例化 IdleChestButton 弹出（进度条 + 三段标志按钮）。</summary>
    void OnChestClicked()
    {
        if (_chestPopup != null)
        {
            // 已弹出 → 收起
            _chestPopup.gameObject.SetActive(false);
            return;
        }

        // 弹出宝箱界面
        _chestPopup = IdleChestButton.Create(transform);
        _chestPopup.name = "IdleChestPopup";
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
        Debug.Log("[IdlePageButtonBinder] 抽装备成功：" + equip.equipName);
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
