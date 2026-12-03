# 《冒险页 Newstage 章节列表》待办任务清单（2026-12-02）

> 本轮已落地代码，但**未做引擎内验证**（主人编辑器开着，batchmode 被项目锁挡住）。
> 接手人按「现状 → 待验证 → 风险 → 施工红线」顺序看；行号是快照，方法名才是锚点。

## 一、现状（已完成）

| 项 | 文件 | 做法 |
|---|---|---|
| 备份 | `.workbuddy/backup/20261202_NewStage/` | 原 prefab + 5 个 AdventureUI 脚本 + 三个一次性脚手架脚本 |
| 滑动列表 | `Assets/Resources/Prefabs/Town/AdventureUI.prefab` | `Newstage/icon` 下加 `Viewport(Image+Mask)` → `Content`，8 条章节行父节点改挂 Content，**局部坐标原样**；ScrollRect 挂 icon，`m_Vertical=1`、`MovementType=2` |
| 选中态 | `Assets/Scripts/UI/AdventureUI.NewStage.cs`（新） | 8 条按路径 `UI/Art/Adventure/NewStage/{n}{名}` 加载（56 字符 guid 口径）；章节解锁灰显 ×0.45、选中暖色高亮；点选落 `_selectedChapter` 并 `RefreshAll()`；运行时补 Button |
| 新旧列表不叠 | 同上 `RefreshNewStage()`（2026-12-03 修） | 旧 `RightContent/主线` 下三块全藏（**节点不删、可恢复**）：旧「关卡」列表、旧「TitleBar」、WorldMapBtn（主人 12-03 要求先去掉）。不再整块藏主线节点 |
| 进格子地图 | `Assets/Scripts/UI/AdventureUI.Interaction.cs` `OnStartBattle()` | 主线且非引导局 → `GridMapSession.Begin(章, seed)`；裂隙/活动/引导局原样走 `TryEnterBattle()` |
| 战斗桥接 | **复用既有** `Assets/Scripts/Systems/GridMapBattleSession.cs`（B5，已接 BattleManager 两出口） | 进程级静态 run/fog 跨 Town↔Battle；`BattleBridge` → 扣体力 → 记 cellIndex → 切战斗；胜负由既有 `TryFinish(bool)` 短路主线结算并回传；`sceneLoaded` 自动恢复地图。**本轮未改这个类** |
| 战斗入口 | `Assets/Scripts/UI/AdventureUI.GridMap.cs`（新） | 只留玩家主动退图出口 `ExitGridMap()`，不重复造桥 |
| 开图调用 | `Assets/Scripts/UI/AdventureUI.Interaction.cs` `OnStartBattle()` | 主线非引导局 → `GridMapBattleSession.EnterChapter(章, seed)`（B5 唯一开图入口） |
| 单点钩子 | `AdventureUI.Refresh.cs`（刷列表） / `AdventureUI.Interaction.cs`（进图分支） | 各 1 处；BattleManager / TownSceneBootstrap 的本轮重复钩子**已撤销**，恢复成 B5 原样 |
| 通关写档 | `Assets/Scripts/Systems/GridMapBattleSession.cs`（本轮**唯一**改动的桥接类） | `RefreshHook()` 幂等重挂时订阅 `GridMapUI.OnChapterCompletedUI`；新增 `OnChapterCleared()` 回调写 `data.MarkChapterCleared(_chapterId)` + `Save()`。备份 `GridMapBattleSession.cs.bak` |

- 校验：`Tools/EnsureMeta.py` → 无缺 meta；`Tools/Guardrails.py` → ERROR 0 / WARN 3（WARN 均为既有单例，非本轮引入）。

## 二、待验证（必须主人在编辑器里做）

1. **编译**：编辑器开着 → 无法跑 batchmode。请按 Ctrl+R 触发重编译，看 Console 有无 CS 错误。
   - 历史坑：源码改完 DLL 未更新（12-02 曾 13 分钟未重编）→ 验前先比对
     `Assembly-CSharp.dll` mtime 与源码 mtime。
2. **prefab 滑动**：进冒险页 → Newstage 章节列表能上下拖；章节 8 能被拖到可视区。
   - **2026-12-03**：同页应只剩 Newstage 一套（旧关卡列表、旧标题栏、世界地图按钮都已隐藏）。若看到旧界面元素残留，报位置别自己拖节点。
3. **选中态**：点第 1 章高亮；点未解锁章弹「先通关上一章才开启」且不切选中。
4. **灰态**：新档只有第 1 章亮，2~8 灰；标记第 1 章通关后第 2 章转亮。
5. **进图**：点「开始冒险」→ 出格子地图（不再是普通战斗场景）；引导局仍是老战斗流程。
6. **战斗往返**：格子地图里踩到战斗格 → 进战斗 → 打完回城 → 回到**同一张格子地图**且停在同一进度；胜/败都能回传。
7. **通关解锁**（本轮收尾补的写档，重点验）：打通 Boss → Console 应出现
   `[GridMapSession] 第 N 章通关，已写解锁档` → 关地图回冒险页 → 下一章由灰转亮。
   - 若没亮：先查有无这条日志（无 = 订阅没挂上 / 事件没触发），有日志仍不亮则是 `ChapterRouteTable` 口径问题，报位置别改。

## 三、风险 / 已知未接

- ✅ 胜负回传走**既有 B5 桥接**：`StartStageClearRewardSequence()` 的 `TryFinish(true)` 与 `FinalizeHeroDeath()` 的 `TryFinish(false)`，
  在写档/发奖/推进章节之前短路，格子遭遇战不碰主线结算。本轮未动这两个出口。
- 🔴 **跨场景只带进程级状态**：`GridMapBattleSession` 静态持 run/fog，**不落盘**。杀进程 / 强退后本局格子地图丢失，
  下次进章从头开始。存档字段（gridChapterId/gridCol/...）属 Docs/《格子地图玩法》P0-8，本轮未做。
- ✅ **通关写档已补**（本轮收尾）：`GridMapBattleSession.RefreshHook()` 订阅 `OnChapterCompletedUI`，
  `OnChapterCleared()` 写 `data.MarkChapterCleared(_chapterId)` + `Save()`。链路：打 Boss 胜 →
  `ReportBattleResult` → `CompleteChapter()` → `OnChapterCompleted` → UI 事件 → 写解锁档 →
  回冒险页 `ChapterRouteTable.CanEnter(ch+1)` 读 `HasClearedChapter(ch)` → 下一章转亮。单一出口，GridMapUI 不写档。
  - 口径边界：只写「解锁集合」，**不写 `clearedStages` / 真通关**（`MarkChapterCleared` 按 clearedStages 判真通关，
    格子图没写小关记录 → 只解锁不真通关）。这是有意的：格子图探索通关 ≠ 主线整篇通关。
  - 难度边界：格子图强制普通（`PendingBattleDifficulty=0`），故只写普通集合；困难/噩梦模式的章节解锁仍走各自主线关卡通关。
- 🔴 **血量真源未接**：`GridMapUI.MapHpRatio` 未注入，默认满血；赌格 `GambleResolver` 未接（按未中奖处理并打 Warning）。
- 章节图按路径加载；若 `Resources.Load` 返回 null 会 LogError 且不显示图（按项目「不兜底」口径，故意留痕）。
- 8 条章节行的 sprite guid 在 prefab 里仍是旧的 hex32 空壳，靠运行时路径加载覆盖；如需 Inspector 直接看图，
  需主人手动把 8 张 NewStage 图拖进去（按 §2.3 56 字符 guid 不能用，拖不进）。

## 四、施工红线

- 不改 `GridMapRun` / `GridMapFog` / `GridMapUI` 的领域逻辑；桥接只做「发起→记住→回来→回传」。
- 不往 AdventureUI 大文件堆新代码；新增一律走 `AdventureUI.*.cs` partial。
- 不主动提交；主人说「提交」才 commit + `git push origin main`。
- 改 prefab 已备份，任何回退从 `.workbuddy/backup/20261202_NewStage/AdventureUI.prefab.bak` 取。
