# v17 普通玩家订单核对

以本机 `.arena-work/v17/coverage/baseBK.csv` 为改动前基线。选取类型为 `Order`、桥有构造、界面与光标两列均为空的 14 行。构造点分布为开发浮窗 3、内置 AI 6、自动化测试 1、未见调用方的互操作方法 1、未见调用 3。表中行号包含 CSV 表头，方法摘录均在同级 `il/` 的同名 `.txt`。编号对应 `native-orders/` 中的候选补丁。

**处理建议**　停止从桥直接发出这 14 种订单。逐条保留普通玩家能选的操作。旧请求若缺少必要目标、要求更大的范围，或可能触发含义不同的操作，应在发单前拒绝。禁止自行拆成多单、换目标或先改队列。

| 基线行及原生订单 | 玩家路径与区别 | 桥和玩家工具建议 |
|---|---|---|
| 288 `OrderStartCrisisVote` | 仅 `FloatingWindow_International.DrawWindow_PanelCrisisVote`。玩家点 `DeclareInternationalCrisis`，走 `OrderDiplomaticAction`。普通路径检查诉求、危机、战争支持，记录双边危机与强制诉求后调用 `StartCrisisVote`。直接开票省去前述状态变更。见 `ordersCrisisGroup17` 1273–1367、`ordersCrisis17` 918–972、2897–2912、3166–3189。 | 01 移除 `start_crisis_vote`，保留独立的外交发起、危机表决及公民议题操作。 |
| 188 `OrderDisbandArmy` | 仅 `AutomationAssetTestSpawnBattle.<KillArmyIFN>.MoveNext`。普通 `ArmyScreen_UnitActions.StartSendingDisbandOrder` 发送 `OrderDisbandUnits`。名称含 Army 的完成回调不构造整军订单。 | 02 撤下 `disband_all`。允许明确列出部分或全部本席单位 ID，不能用军团消失推定成功。 |
| 189 `OrderDisbandSquadron` | 仅 `FloatingWindow_Squadrons.Draw`。普通 `SquadronScreen_UnitActions.StartSendingDisbandOrder` 同样发送成员列表。两种整编制释放的校验均与逐单位校验不同。见 `disbandUI17` 203、330、396、491 及 `disbandDefense17` 2–236。 | 02 拒绝无成员清单的整编制解散。空军需单独绑定本席中队、成员与实际回执。 |
| 136 `OrderCancelEmpireWideConstruction` | 开发浮窗 `DrawEmpireWideConstructionList` 触发 `DestroyEmpireWideConstruction`。普通 `EmpireWideContributorLine.Toggle_Switch` 只改变一座城市的参与队列。见 `cityCancelMore17` 2–64、`ordersCounterpartUi17` 26–55。 | 03 移除 `cancel_project` 及其推导资格，保留本城参与行的移除、未放置奇观的 `unclaim_wonder`。 |
| 132 `OrderCancelCampConstruction` | 未找到普通构造点。`ProcessOrderCancelCampConstruction` 退还第一项即时成本并 `FreeSettlement`，见 `ordersCancelCampFlow17` 31–51。 | 03 撤下 `cancel_camp`。保留城市队列、转赠营地等各自独立的行为。 |
| 154 `OrderChangeSurrenderMoneyState` | 仅 AI `ChangeSurrenderTerm.CreateOrder`。玩家 `RefreshMoneyRetributionTerm` 读金额与成本，`UpdateMoneyRetribution` 重算赔偿次数。原生可点的是诉求、附庸与土地开关。见 `ordersSurrenderPaymentUi17` 106–162、`surrenderCalc17` 215–259、CSV 153、155、156。 | 04 从 `surrender_terms` 移除 `includeMoney`，保留赔款、含金钱诉求与草案核对。旧参数不得静默开草案。 |
| 276 `OrderSetPatronageInvestmentLevels` | 仅 AI `PatronizeMinor.CreateOrder`，一次写两种投入。普通 `InvestmentRuler.InvestmentToggle_Switch` 每次只选一个币种与档位。见 `ordersCounterpartUi17` 57–74、`ordersCounterpart17` 2–109。 | 05 移除 `set_streams`，保留 `patronize` 的 `OrderPatronizeMinorEmpire`，包括停投该币种。 |
| 162 `OrderClearBoughtResourceAccesses` | 仅 AI 位集清空。普通 `TradePopup.RefreshSelectorAndButton` 下限为负的已购数，负增量核减购失败标记，`ConfirmButton_LeftClick` 发送一种资源的新总数。见 `ordersTradePopup17` 438–468、655–708、908–930。 | 06 移除 `cancelAll` 和批量取消，显式 `reduce(count=0)` 走 `OrderSetTradeResourceAccessCount`。保留原生分类购买，见 CSV 121。 |
| 159 `OrderChangeWorkplacePopulation` | 仅 AI `AssignPopulationToWorkplaces.CreateOrder`。普通 `PopulationManagementPanel.SendOrder` 取来源人数、目标空位与请求量的最小值，正数才发 `OrderMoveWorkplacePopulation`。见 `ordersCounterpartUi17` 92–166。 | 07 `city_workers` 必填不同的 `job`、`toJob` 和正数 `delta`。超限拒绝，不代改数量。保留自动分配策略。 |
| 164 `OrderClearTechnologyQueue` | 未找到构造，校验直接通过。普通 `TechnologyScreen.TechnologyItem_Switch` 按索引移除并由游戏处理依赖项。见 `ordersCounterpart17` 1259–1301、CSV 266。 | 08 移除 `research_queue(clear)`，保留单行 `remove`、`move`。 |
| 260 `OrderRemoveAllConstructions` | 未找到构造。批量逆序退款，缺少单行 `ValidateOrderRemoveConstructionAt` 中的 `CanBeCanceled` 检查。见 `ordersCounterpart17` 956–1069、CSV 261。 | 08 移除 `city_queue(clear)`，保留基于当前行及原队列身份的操作。 |
| 126 `OrderBuyoutConstructionByGuid` | 仅 AI `BuyoutQueuedConstruction.CreateOrder`。普通 `CurrentConstructionItem` 的 Money、Influence 按钮走 `OrderBuyoutConstructionAt`，读取当前城市，索引限于 0。 | 09 玩家选定的行须为当前施工行。解析后绑定原始索引和唯一 `ConstructionId`，两次校验并用实际索引构造 At。 |
| 128 `OrderBuyoutConstructionWithPopulationByGuid` | 同一 AI。普通人口按钮走 `OrderBuyoutConstructionWithPopulationAt`。At 额外调用 `DepartmentOfDevelopment.IsActionAvailable`，见 `ordersCounterpart17` 534–548、723–738。非队首行的 `SendCompleteConstructibleOrder` 需要 `GodMode`，普通操作只有拖动和撤回。见 `queueBuyoutAll17` 690–821、1727–1795。 | 09 还需核实 `ScenarioUtils.AreAffinitiesEnabled` 和 `ComputeBuyoutFailureFlags`。金钱和影响力均检查初始人口成本。见 `uiBuyoutButton17` 166–210、417–521 及 `buyoutAffinities17`。保留独立的可建目录直接购买。 |
| 130 `OrderCancelArmyAction` | `AvailableArmyAction.PostCancelActionOrder` 有构造，在 `ordersCancelAction17` 未找到调用。`DepartmentOfLabour` 按通用定义直接设置当前操作状态。见 `ordersAvailableCancel17`、`ordersLabour17` 2–30。 | 10 不接受任意定义名。保留正在吞并时的专用切换、移动取消、掠夺和伐木各自的停止按钮。 |

## 额外外交入口

- `OrderDeclareAnyWar` 出现在光标确认对话框的 `MessageModalWindow_AcceptDeclareWarAndPostOrder`。校验只要求外交动作 0 或 1 之一可用。执行优先 0（突袭宣战），不通过才用 1（正式宣战）。见 `ordersMixedUI17` 205–341、`ordersMixedMethods17` 204–252、`grievName17` 3–4。没有第三种宣战权限。保留模型显式选择的两个外交动作，不替模型确认或切换宣战类型。
- `OrderExecuteGrievanceActionBatch` 有独立普通按钮。`CrisisGroup` 读取本席 `GrievanceActionInfo` 的全局失败标记与可用数量，`MyGrievancesAction_OnClick` 只发一个含对方和动作的订单。处理器遍历本席使馆的 `AvailableGrievances`，逐项检查后放弃或创建诉求。见 `ordersCrisisGroup17` 284–324、1610–1662，`grievApplyUI17` 256 起，`ordersMixedMethods17` 253–403。

### 批量诉求的安全范围

11 的候选沿用 `grievance`。单条仍选 `grievanceId`。批量选 `demand_all` 或 `renounce_all`，逐项确认面板上对应的 `grievanceIds`。清单只约束玩家接口，原生订单不接收 ID 数组。

1. `DiplomaticRelationDetailInfo` 使用四参 `BaseDiplomaticState.CheckPrerequisitesFor`，返回全局失败、每项失败和可用数。见 `diplomaticCampFlow17` 582–598、`diplomaticWar17` 1141–1261。全局允许、每项所属方与原槽位同本席可见数据完全对应，且可用数吻合时，才显示该批。游戏内部会评估双边状态，桥不复制对方的诉求池。
2. 提交前重查所属席位、加载周期、回合、双方关系及本席使馆。对本席分配池单独 `CopyTo` 临时数组，检查每条的来源、时间、对象、收益、现有诉求与原生失败标记。见 `grievPoolCopy17` 30–60、`grievApplyCore17` 2–54、`grievBatchDeps17` 2–98。原始目标和收益 GUID 只用于桥内比较。缺失、重复、重排、过期、任意子集均拒绝。
3. 原生处理到每一项时重新检查。发单后并发变更仍可能改变实际集合。`RenounceTo` 直接写入 `Renounced`。`CreateDemandAgainst` 写入新诉求索引，并可能覆盖同一领土的其他不满。见 `grievBatchDeps17` 100–132、`diploMoney17` 135–260。新帧逐项核验，缺行、仅显示被覆盖、同一诉求重复计入或只确认部分时，整单保持未确认，不自动重试。

## 核验边界

以上是当前托管程序集与宿主代码的静态对照。未检出调用点仍可能有外部绑定，暂不据此赋权。普通入口需要同时满足本席可见、目标唯一、当前可交互。订单受理与结果确认应分开。

## rstageBY 合并与剩余 41 类界面/光标订单逐项判定（2026-12-14）

以 `rstageBY`（Windows 编译 0 警告 0 错误，隔离检查 74 项守卫类型通过，1,048 项离线单元测试全部通过）对 `.local\HUMANKIND\Humankind_Data\Managed` 重扫 `proof/coverage/rstageBY.csv`：

- **Order（313 类）**：直接构造 **145 类**（两版均有 130 + 本轮新增 15，撤下无普通入口依据 14 类，`UNBACKED_ORDERS = 0`）。相较 `rstageBX`（143 类）新增合并并加固：
  1. `OrderExecuteGrievanceActionBatch`（`grievance` 工具 `demand_all` / `renounce_all`）：补强 `Current()` 活体对手 `IsAlive` 校验与 `ActionSummaryFormatter` 标签。
  2. `OrderRenameSimulationEntity`（`rename_entity` 工具，支持 `city` / `army` / `squadron` / 老兵 `unit` / 本席创立的国教 `religion`）：新增单行控制符/Unicode 格式符/64 字符上限拦截、`UnitCompleteState.CustomName` 回读与外国单位清洗、`SocietyWondersEventsExtractor` 优先读取 `GetValidUserDefinedNameOrNull()`、`PlayerViewBoundary` 非六角格视图同样强制 `EntityRename.Scoped` 校验，以及全跨席宗教/赠礼资产/编队/单位名称经 `MapIdentity.Name` 安全转义且保留 CJK 自定义名称。
- **Request（98 类）**：直接构造 **18 类**（两版均有 14 + 新增 4）。相较 `rstageBX`（16 类）新增：
  1. `RequestWarScoreBreakdown`（`view_panel(tab="diplomacy", targetId="<empireId>:warscore")`）：严格限定直接宣战（`CurrentState == War` 且 `WarScoreStatus == "Direct"`），拒绝和平、危机及附庸联动战争（`LinkedWarHasNoBilateralWarScore`）；刻意隐藏无原生 UI 读取的私有 `WarScoreGlobalMultiplier`。
  2. `RequestDiplomaticMoraleDetails`（`view_panel(tab="diplomacy", targetId="<empireId>:morale")`）：严格限定双方确认完全接触（拒绝单向 `PartialyKnown`，防止泄露对方亲和加成与稳定度），主线程构造并 `Fill` `WorkingDiplomaticMoraleEvaluation`（预分配 26/45 数组），保留本席与对方精确双边读数，不做宗主替换。
- **第 11.2 节纯转发疑点收口**：
  1. `BattleTargetHighlights.cs` / `BattleHighlightChecks.cs` / `LiveBattleCellPanel.cs`：区分查询失败（`BattleCellUnavailable`）与有效零可见目标（`count == 0` 与全遮蔽均返回同构空列表 `"Visible highlighted targets: none"`，不泄露隐身/迷雾）。
  2. `ArmyReadiness.cs` / `MilitaryTranslator.cs` / `ArmyReadinessEvidence.cs` / `SimulationOrderToolHandler.cs`：封堵原生 `ArmyActionType.Sleep` 清除 `FillCommonArmyFailures` 导致的战锁绕过（校验 `IsLocked` / `IsLockedByBattle` 与 `ScenarioUtils.IsArmyActionEnabled`）；为 `OrderFurtherActions` 补齐多格行军稳定轮询及己方合并/建城消耗确认。
  3. `PlayerReportOrders.cs`：补全 `AirStrike` 受害方/关联方判定及 `ArtilleryStrike` 经 `StrikerUnit -> UnitCollection -> Empire` 与参战方判定（隐藏坐标仍置空）。

### 剩余 41 类非编辑器界面/光标订单的完整分类（零未分类遗留）

| 分类 | 数量 | 订单列表与原生 IL 依据 | 处置结论 |
|---|---:|---|---|
| GodMode 门控普通界面入口 | 5 | `OrderAddNextNomadicUnit`、`OrderBattleInstantResolve`、`OrderCompleteAvailableConstruction`、`OrderCompleteConstructionAt`、`OrderCompleteEmpireWideConstruction`（IL 均以 `Presentation.GodMode::get_Enabled()` 门控） | 严禁开放；保留普通替代 `OrderBattleSetInstantResolve`、`OrderBuyoutConstructionAt` 等 |
| 显式调试按钮、作弊光标与 FTUX 教学锚点 | 18 | `OrderAddUnitToArmy`、`OrderAddUnitToSquadron`、`OrderBattleUnitSetHealth`、`OrderChangeGodPublicOrder`、`OrderChangeMovementRatio`、`OrderChangeUnitsXP`、`OrderForceDistrictAffinity`、`OrderForceGainEraStarScore`、`OrderForceMinorLifeTime`、`OrderForcePatronageStock`、`OrderGainInfluence`、`OrderGainMoney`、`OrderGiveGodResource`、`OrderGiveVisionAtPosition`、`OrderModifyIdeologicalAxis`、`OrderSpawnArmy`、`OrderSpawnSquadron`、`OrderTutorialMinorArmyFreeze` | 严禁开放 |
| 客户端演出、动画与 HUD 自动回执 | 11 | `OrderAcknowledgeNarratorSentence`、`OrderAcknowledgeTransactions`、`OrderBattleDeploymentAcknowledge`、`OrderBattleEndUnstack`、`OrderBattleRoundAcknowledge`、`OrderBattleUnitActionAcknowledge`、`OrderBattleUnitActionClientAcknowledge`、`OrderBattleUnstackAcknowledge`、`OrderChangeCameraSequenceState`、`OrderChangeNotificationFlags`、`OrderEmpireLockedByMandatories` | 非玩家决策工具；由引擎表现层/宿主生命周期处理 |
| 对局会话生命周期与全局选项 | 3 | `OrderChangeGameOption`（`empireIndex=-1`）、`OrderContinueGameAfterEndGame`、`OrderEmpireResign` | 属主持端/赛程边界，不授予参战模型 |
| 隐式切换宣战类型快捷弹窗 | 1 | `OrderDeclareAnyWar`（优先突袭宣战、否则回退正式宣战） | 保留显式 `DeclareFormalWar` / `DeclareSurpriseWar`，禁止静默回退 |
| 多人协防地图标记（可选低优先级） | 3 | `OrderCreatePingAt`、`OrderDestroyPing`、`OrderAcknowledgePing` | 暂不接入；若日后接入须在 `BridgeGuard` 补齐 `SourceEmpireIndex == viewer`（原生 `ValidateOrderDestroyPing` 未校验来源席位） |

### 剩余 80 类未直接构造查询的分类概览

- **10 类已通过 `EffectMapperAccess` 反射或 L1 同步直读覆盖**（6 类 `Request{ConstructibleEffect,SimulationEventEffects,StatusInfosEffectsPreview,UnitProperties,UnlockEmpireBonusEffect,Veterancy}Evaluation` + 4 类 `Request{CanRetreatBattle,JoinBattleAvailability,AllTechnologies,NarrativeEventLocalizedStringParameters}`）。
- **12 类高价值普通界面预览候选**（待后续按需接入：`RequestSettlementOutputsPreview`、`RequestConstructible{DistrictPrerequisites,ResourcePrerequisites,UnlockFailureFlags}`、`RequestNationalProjectCostReduction`、`RequestNarrativeEvent{Details,ChoiceIdeologyEffects}`、`RequestCulturalOsmosisSaleItem`、`RequestInstantBattleResult`、`RequestResourceEffectEvaluation`、`RequestRansack{TradeNodePreview,Preview}`）。
- **24 类次级提示面板、20 类内置 AI/遗留战斗/世界坐标辅助、14 类渲染/存读档/网络/调试查询**（均按纯转发与零作弊边界留档）。
