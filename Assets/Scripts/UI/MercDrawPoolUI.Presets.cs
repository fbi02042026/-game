using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 三套队伍配置槽的界面接线（2026-12-02 · B4-UI）。
/// 预制体 top/duilie1~3 三个页签 + 一组 PoolGrid（3 格）；切页签只换当前显示的配置槽，
/// 不改预制体、不新增美术：选中留原色，未选中/未解锁把底板与文字一起压暗（原色首次接线留档）。
/// </summary>
public partial class MercDrawPoolUI : MonoBehaviour
{
    readonly GameObject[] _queueTabs = new GameObject[SquadPresetSystem.Count];
    /// <summary>页签自身 + 子物体的图形（底板 Image、队列N 文字）：选中留原色，未选中按比例压暗。</summary>
    readonly Dictionary<GameObject, Graphic[]> _queueTabGraphics = new Dictionary<GameObject, Graphic[]>();
    readonly Dictionary<Graphic, Color> _queueTabBaseColors = new Dictionary<Graphic, Color>();

    const float QueueTabDimScale = 0.55f;    // 未选中：压到 55%
    const float QueueTabLockScale = 0.38f;   // 未解锁：压到 38% 并去饱和

    void BindQueueTabs(Transform panel)
    {
        var top = panel != null ? panel.Find("top") : null;
        if (top == null)
        {
            Debug.LogError("[MercDrawPoolUI] 找不到 top，队列页签无法接线");
            return;
        }
        for (int i = 0; i < _queueTabs.Length; i++)
        {
            var tab = top.Find("duilie" + (i + 1));
            if (tab == null)
            {
                Debug.LogError("[MercDrawPoolUI] 缺少队列页签 duilie" + (i + 1));
                continue;
            }
            _queueTabs[i] = tab.gameObject;
            var img = tab.GetComponent<Image>();
            if (img != null) img.raycastTarget = true;
            // 页签 = 底板 Image + 子物体里的「队列N」文字，两者一起压暗才整体发暗
            var graphics = tab.GetComponentsInChildren<Graphic>(true);
            _queueTabGraphics[tab.gameObject] = graphics;
            for (int g = 0; g < graphics.Length; g++)
                _queueTabBaseColors[graphics[g]] = graphics[g].color;
            var btn = tab.GetComponent<Button>();
            if (btn == null) btn = tab.gameObject.AddComponent<Button>();
            if (btn.targetGraphic == null && img != null) btn.targetGraphic = img;
            btn.onClick.RemoveAllListeners();
            int idx = i;
            btn.onClick.AddListener(() => OnQueueTabClick(idx));
        }
    }

    void RefreshQueueTabs()
    {
        var data = SaveSystem.Instance?.Data;
        for (int i = 0; i < _queueTabs.Length; i++)
        {
            var tab = _queueTabs[i];
            if (tab == null) continue;
            if (!_queueTabGraphics.TryGetValue(tab, out var graphics) || graphics == null) continue;
            bool unlocked = SquadPresetSystem.IsUnlocked(data, i);
            bool active = unlocked && i == _activeQueue;
            for (int g = 0; g < graphics.Length; g++)
            {
                var graphic = graphics[g];
                if (graphic == null) continue;
                if (!_queueTabBaseColors.TryGetValue(graphic, out var baseColor)) continue;
                graphic.color = QueueTabTint(baseColor, unlocked, active);
            }
        }
    }

    /// <summary>选中留原色（亮）；未选中压暗；未解锁再压暗并去饱和（灰）。</summary>
    static Color QueueTabTint(Color c, bool unlocked, bool active)
    {
        if (active) return c;
        if (!unlocked)
        {
            float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
            float v = lum * QueueTabLockScale;
            return new Color(v, v, v, c.a);
        }
        return new Color(c.r * QueueTabDimScale, c.g * QueueTabDimScale, c.b * QueueTabDimScale, c.a);
    }

    void OnQueueTabClick(int index)
    {
        if (index < 0 || index >= SquadPresetSystem.Count) return;
        var data = SaveSystem.Instance?.Data;
        if (!SquadPresetSystem.IsUnlocked(data, index))
        {
            if (index == 2 && SquadPresetSystem.CanUnlockQueue3(data)) TryUnlockQueue3();
            else UIManager.Instance?.ShowToast(SquadPresetSystem.LockHint(index), true);
            return;
        }
        if (_swapSelecting) ExitSwapSelecting();
        _activeQueue = index;
        ReloadPicked();
        Refresh();
    }

    /// <summary>第 3 套花 100 钻解锁（复用旧第 5 格付费位与价格常量）：确认后 3 格空着等玩家自己上阵。</summary>
    void TryUnlockQueue3()
    {
        int cost = SaveData.DrawPoolPaidUnlockCost;
        StaminaConfirmPopup.Show("解锁队列3",
            "花费 " + cost + " 钻石解锁\n第 3 套佣兵队列？",
            "确定解锁（" + cost + "钻）",
            () =>
            {
                // 弹窗期间存档可能变化：确认时重查条件，防重复解锁/重复扣钻
                var data = SaveSystem.Instance?.Data;
                if (!SquadPresetSystem.CanUnlockQueue3(data)) return;
                if (!ResourceWallet.TrySpendDiamond(cost, "佣兵队列3解锁", save: false, notify: true)) return;
                SquadPresetSystem.MarkQueue3Unlocked(data);
                SaveSystem.Instance?.Save();
                UIManager.Instance?.ShowToast("已解锁队列3，3 个佣兵位置为空", true);
                _activeQueue = 2;
                ReloadPicked();
                Refresh();
            });
    }
}
