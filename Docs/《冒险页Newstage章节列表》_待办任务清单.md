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
| 滑动（2026-12-03） | `Assets/Scripts/UI/AdventureUI.NewStageScroll.cs`（新 partial） | prefab **零改动**：运行时补 `Newstage/ScrollViewport`(RectMask2D + 透明 Image)→`Content` + `ScrollRect`，8 条保世界位置搬入（视觉零位移）；视口按 prefab 的 `kuang` + `TitleBar` 算（上让标题 4px、下缩 24px → 370×604），初始贴顶；拖动中吞章节点击。整块等比放大再收：`NewStageWidthRatio = 0.9`（改这一个数调大小）。备份 `.workbuddy/backup/20261203_NewStageScroll/` |
| 未解锁表现（2026-12-03） | `Assets/Scripts/UI/AdventureUI.NewStageLock.cs`（新 partial） | 未解锁 = 压灰 ×0.45 + 章节条右缘**锁图标**（现成 `Resources/UI/Common/锁`，36×55，运行时挂在条下、跟着滚动缩放）；`Button.transition = None`（否则 `disabledColor` 会覆盖灰态，表现就是「不灰」）；`interactable` 恒 true → 点未解锁章节弹 `未开放：先通关上一章`（原来 false 时 onClick 不触发，点了没反应） |

- 校验：`Tools/EnsureMeta.py` → 无缺 meta；`Tools/Guardrails.py` → ERROR 0 / WARN 3（WARN 均为既有单例，非本轮引入）。

### 2026-12-03 晚二轮：适配主人新版 prefab（文件时间 12:39，信息面板三块重排）
> 主人 12:19 截图还是旧面板（「第4关 / 消耗体力×5 / 未通关」），12:39 保存的新版 prefab 已经把 `DetailPanel` 重排成
> `youshang`(掉落) / `zuo`(敌人信息 direnxinxi + 4 怪图标 + BOSS) / `youxia`(体力 StaminaCost + cishu + Chances)，
> 且组件序列化字段全为 `fileID: 0`（节点重建时引用断开）。代码仍按老路径找 → 新面板没被绑定、只显示 prefab 默认字。
> 🔴 **本轮 prefab 一个字节没改**，全靠代码适配。备份 `.workbuddy/backup/20261203_NewStagePrefabAdapt/`（4 个脚本 .pre）。

| 主人反馈 | 落点 | 做法 |
|---|---|---|
| 「信息面板为什么没用我做的」 | `AdventureUI.Support.cs` `AutoBindFromHierarchy()` | 绑定改走新路径：`youshang/DropTitle`、`youshang/DropIcons`、`zuo/EnemyIcons`、`youxia/StaminaCost`、`youxia/Chances`；老路径全留兜底。组件字段为 0 时靠这里每次重绑。另：新版布局置 `_stageNameShiftedRight10` 守卫，跳过历史 +30 右移，不挪主人摆好的 StageName 位置 |
| 「那个第4关是哪来的，不是全换成新章节玩法了吗」 | `AdventureUI.Detail.cs` `RefreshDetailPanel()` 主线分支 | 标题从 `第N关 关名` 改 `GameConfig.GetChapterMapName(_selectedChapter)`；描述删「本章第N关-第M关」，只留 `GetChapterIntro()` |
| 「顶部标题叫第一章不合适」 | `AdventureUI.NewStage.cs` `RefreshNewStage()` | 章节标题 `GetChapterTitleText` → `GetChapterMapName`（只显示地图名，如「暮影森林」） |
| 「框下面还有空隙，再往下拉点露出第八章一部分」 | `AdventureUI.NewStageScroll.cs` | `NewStageScrollBottomPad` 24→6（视口下沿下放），新增 `NewStageDownShift=22`（整块下移） |
| 「右侧章节节点偏右点，挤到左边标签」 | 同上 | 新增 `NewStageRightShift=26`（整块右移），只改 `FitNewStageToContainer()` 的 anchoredPosition.x |

- 怪物区 `RefreshEnemyIcons()` / 掉落 `RefreshDropIcons()` / 体力次数逻辑**未改**：新 prefab 的 Icon0~3 与 BOSS 节点名和老代码一致，绑定修好即自动填图。
- 校验：4 文件 CRLF 全保持、括号配平；`EnsureMeta.py` 无缺 meta；`Guardrails.py` 9 项全过。
- 待主人 Ctrl+R 后验：信息面板显示章节名+介绍+本章怪+掉落+体力；顶部只显示地图名；框右下位置与第 8 章露头程度（微调只动 `NewStageRightShift` / `NewStageDownShift` / `NewStageScrollBottomPad` 三个常量）。

## 二、待验证（必须主人在编辑器里做）

1. **编译**：编辑器开着 → 无法跑 batchmode。请按 Ctrl+R 触发重编译，看 Console 有无 CS 错误。
   - 历史坑：源码改完 DLL 未更新（12-02 曾 13 分钟未重编）→ 验前先比对
     `Assembly-CSharp.dll` mtime 与源码 mtime。
2. **prefab 滑动**：进冒险页 → Newstage 章节列表能上下拖；章节 8 能被拖到可视区。
   - **2026-12-03 滑动改由代码补**（prefab 未动）：拖动手感/边界有问题时只动 `AdventureUI.NewStageScroll.cs` 的两个常量 `NewStageScrollTitleGap` / `NewStageScrollBottomPad`（宽度与位置全跟 `kuang` 走，没写死像素）。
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


## 三、2026-12-03 面板节点锚点整理（按 prefab 效果还原）
- 🔴 主人反馈「面板里面的节点锚点乱了，都挤在一起了」，拍板「一切按我预制体的效果为准，只要还原，具体锚点怎么改可以改预制体」。
- 诊断（按 550 宽面板实算静态坐标）：运行时**没有**代码改这些坐标（只有 BOSS 标签按既有逻辑重挂），挤 = prefab 静态坐标本身重叠：
  - 「剩余次数」cishu x[20,170] 与「未通关」Chances x[132,212] 横向重叠 38px、y 同高 → 叠字（最明显）。
  - 掉落图标 y[283,343] 与「敌人信息」标题 y[257,312] 仅上下贴近、横向几乎不重叠 → **不动**（曾试下移 20px，判定过度改动已回退）。
- 唯一改动：`AdventureUI.prefab` 里 `Chances` 节点 `m_AnchoredPosition.x`: -42.800003 → -5（右移贴齐「剩余次数」右边界）。文字框居中对齐(font 23)，改后两框接壤不压字。
- 节点/文字/图标/字号/按钮/层级一律不动；备份 `.workbuddy/backup/20261203_PanelAnchor/AdventureUI.prefab.pre`。
- 校验：对象 765 个无重复 fileID、无悬空引用；逐行 diff 只有 1 行；EnsureMeta 无缺、Guardrails 9 项全过。
- 待主人 Ctrl+R 进游戏看右侧两行是否分开；若仍想整体拉开间距再给方向。


## 四、2026-12-03 章节条点击弹跳反馈
- 主人「选中章节的时候给个提示，比如有个点击的效果」，拍板选「点击弹一下」。
- 根因：章节条 Button 是运行时补挂的，赶不上 canvas 配置时统一挂的 UiButtonPressFeedback，点下去无即时反馈。
- 改动（prefab 一个字节没动）：
  - 新增 `Assets/Scripts/UI/NewStageRowPop.cs`（+ .meta，32 位小写 hex guid）：实现 IPointerClickHandler，
    点一下 localScale 放大 1.1 → 回落 0.97 → 归位（06/10/08 秒三段），只动缩放，不改 color/位置/prefab。
    复用 `NewStageScrollDragState.IsDraggingNow`，拖列表松手不误弹。
  - 组件 Awake 里 `UiButtonPressFeedback.Suppress(gameObject)` 并 Destroy 已挂的同节点反馈：
    它的「缩小+变暗」会与本弹跳争 localScale，还会压掉选中暖色。
  - `AdventureUI.NewStage.cs::BindNewStage()` 挂 Button 后补 `AddComponent<NewStageRowPop>()`（幂等）。
- 基准 scale 取 Awake 时自身 localScale；FitNewStageToContainer 缩放的是 stage 根节点、不动章节条自身，故无需同步。
- 校验：括号配平、CRLF 保持、meta guid 合法、EnsureMeta 无缺、Guardrails 9 项全过。备份 `.workbuddy/backup/20261203_ChapterPop/`。未提交。
- 待主人 Ctrl+R 验：弹跳幅度/时长（PopScale、UpTime/MidTime/BackTime）如觉得大了小了直接说方向。

### 2026-12-03 框高自适应（主人拍板「保持条大小，自动铺满框内」）
> 主人把 Newstage/kuang 从 370×700 加高到 370×900 后界面乱了：代码只按框**宽**算缩放并把**框顶**钉在容器顶，
> TitleBar/8 条是静态坐标不会跟 → 框顶与标题间空出 ~135px、整列下沉 ~134px、第 5~8 章被 DetailPanel 盖住
> （DetailPanel 兄弟序在 RightContent 之后=画在上层）、第 8 条底缘(-657)超出屏幕底(-640)、框底(-684)出屏 44px。
> 数学根子：900 高 ×1.3378 缩放 = 1204px，屏幕「容器顶→信息面板顶」只有 ~739px 可用 —— 保持条大小就必然底部溢出，靠滚动兜。

- 落点（prefab 一个字节不改，全运行时适配）：`AdventureUI.NewStageScroll.cs` + `AdventureUI.NewStage.cs` 只动调用顺序。
  - 新增 `FitNewStageRowsToFrame()`（包视口【前】跑一次）：TitleBar 顶到框顶（y=框顶，x 留 prefab；
    prefab 里单独挪标题 y 不再生效）、8 条在「标题底-4 → 框底+6」区间**居中铺满**，
    间距 = (区间高-条高)/(n-1) 钳到 ≥ prefab 间距（框变矮只压到 prefab 节奏，不重叠）。
  - `EnsureNewStageScroll()` 视口下沿顶到 **DetailPanel 上沿**(+2px 缝，常量 `NewStageScrollPanelPad`)：
    不收的话内容正好=视口高 → ScrollRect 没有滚动余量，被面板盖住的行永远滚不出来；
    收了之后行只在面板上沿以上出现，往下滑从面板后面钻出来。找不到 DetailPanel 落 Warning 不静默。
  - `FitNewStageToContainer()` 缓存键加 kuang 高（`_newStageFitKuangH`）：主人只改高度也要重算 stage.y。
  - `RefreshNewStage()` 顺序改为：铺满 → 缩放定位 → 包视口（视口换算 DetailPanel 要用最终缩放）。
- 720×1280 实算（kuang 900）：间距 90→104.7（屏显 140），标题贴框顶(屏 y 430)，框顶仍 520 不动，
  视口=「标题底→面板顶」641px，静止可见第 1~5 章，第 6~8 章往下滑钻出来；框体照常沉到面板后面当装饰。
- 校验：两文件 CRLF 全保持（bareLF=0）、括号/圆括号配平、EnsureMeta 无缺、Guardrails ERROR 0 / WARN 5（Ripple 既有遗留）。
  备份 `.workbuddy/backup/20261203_NewStageFrameFit/`（2 个 .pre）。未提交。
- 待主人 Ctrl+R 验：标题贴框顶没空隙；8 条铺满框内不重叠；面板上方看到 1~5 章、往下滑 6~8 章能钻出来；
  微调口径：标题缝=NewStageScrollTitleGap、面板缝=NewStageScrollPanelPad（可为负）、框底内缩=NewStageScrollBottomPad。

## 五、2026-12-04：信息面板「可能掉落」跨竖分隔线（主人截图反馈）
- 现象：主人 09:31 截图，详情面板里「可能掉落」标题 + 金币/钻石两个图标横跨面板背景自带的竖分隔线（截图 x≈121px），金币在左、钻石在右，还压到「敌人信息」第 4 个怪图标右缘。
- 根因：prefab `DetailPanel/youshang` RectTransform `m_AnchoredPosition.x = 362.1`，把整块掉落内容放在面板中线（= 背景竖线位置）上。竖线是 DetailPanel 背景图自带、不是独立节点，不能挪线只能挪内容。
- 改动：`Assets/Resources/Prefabs/Town/AdventureUI.prefab:3003` youshang x `362.1 → 462.1`（右移 100 设计单位≈29px 屏幕）。标题与图标整块落在分隔线右侧；与右列「剩余次数/未通关」y 不同，不冲突。逐行 diff 仅 1 行；备份 `.workbuddy/backup/20261204_PanelDropColumn/AdventureUI.prefab.pre`。
- 未动：`zuo` / `youxia`、字号、其他锚点、按钮；沿用 §三「不要再上下挪掉落图标」口径，本次只做横向。
- 校验：git diff 1 行、无空白错误；待主人 Ctrl+R 实机验：两个掉落图标完整落在右半区、不再压怪图标；徽记本 5 图标模式最右一个仍在面板内。

