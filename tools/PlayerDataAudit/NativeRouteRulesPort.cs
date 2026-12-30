using System;
using System.Collections.Generic;

/// <summary>
/// C# port of tools/PlayerDataAudit/native_route_rules.py (Block III):
/// operator-only provenance findings for the game build pinned by native_route_sources.json.
/// Nothing in this class is an allowlist, and neither Bridge nor player runtime imports it.
/// </summary>
public static class NativeRouteRulesPort
{
    public static readonly HashSet<string> GodOnly = new(StringComparer.Ordinal)
    {
        "OrderAddNextNomadicUnit", "OrderBattleInstantResolve", "OrderChangeGodPublicOrder", "OrderChangeUnitsXP",
        "OrderCompleteAvailableConstruction", "OrderForceMinorLifeTime", "OrderForcePatronageStock", "OrderGainInfluence",
        "OrderGainMoney", "OrderGiveVisionAtPosition", "OrderModifyIdeologicalAxis"
    };

    public static readonly IReadOnlyDictionary<string, (string Path, string Why)> Mixed =
        new Dictionary<string, (string Path, string Why)>(StringComparer.Ordinal)
        {
            ["OrderDisbandUnits"] = ("成员名单解散", "ArmyScreen_UnitActions 或 SquadronScreen_UnitActions 的 StartSendingDisbandOrder。按本席成员列表，整编制另查。"),
            ["OrderEmpireReady"] = ("end_turn", "EndTurnButton_LeftClick 和 TryEndTurn。换文化完成回调不能作为独立玩家确认。"),
            ["OrderEnqueueConstructible"] = ("city_queue", "普通城市、资源或放置动作。DefaultCursor.SpawnArmy 的同名订单属于受限分支。"),
            ["OrderUseCulturalAffinity"] = ("use_affinity", "普通领土游标需本席已探索且通过当前选择核对。"),
            ["OrderChangeMovementRatio"] = ("无", "两处刷新受调试状态控制。Refresh 015D 与 InternalRefresh 0040 的条件均不属于正常玩家操作。"),
            ["OrderCompleteEmpireWideConstruction"] = ("无", "SendCompleteConstructibleOrder 的上级按钮检查 GodMode。正常参与、建造与撤回由另一类订单完成。")
        };

    public static readonly IReadOnlyDictionary<string, string> Auto =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderAcknowledgeNarratorSentence"] = "PresentationNarratorController.OnUpdate 013E 记录旁白播放。处理器移除队列项。",
            ["OrderAcknowledgeTransactions"] = "PresentationAvatarController.CheckAgainstDialog 0068 更新外交对话消费进度。与买卖资源无关。",
            ["OrderBattleDeploymentAcknowledge"] = "事件 24 的表现层确认。玩家结束部署用 OrderBattleEndDeployment。",
            ["OrderBattleEndUnstack"] = "OnUnstackShowEnded 展开演出完成，主军准备位置位。",
            ["OrderBattleRoundAcknowledge"] = "事件 43 的展示回执。玩家结束战术轮用 OrderBattleEndRound。",
            ["OrderBattleUnitActionAcknowledge"] = "保留事件 53 监听。未证本版存在直接生产者，不能记为战术效果。",
            ["OrderBattleUnitActionClientAcknowledge"] = "依赖会话及确切动作，播放完成或引擎重载同步。禁止冒充网络成员。",
            ["OrderBattleUnstackAcknowledge"] = "事件 20 的展示回执。没有玩家结束展开命令。",
            ["OrderChangeCameraSequenceState"] = "CameraSequenceExecuter.StartSequence 和 StopSequence 同步演出播放状态。",
            ["OrderChangeNotificationFlags"] = "奇遇、条约和旁白路径分别写入标记。禁止任意位集写入。",
            ["OrderEmpireLockedByMandatories"] = "EndTurnWindow.Refresh 016C–01A2 比对实际待办。原生校验直接通过，禁止设置锁或替玩家强制放行。"
        };

    public static readonly IReadOnlyDictionary<string, string> Restricted =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderAddUnitToArmy"] = "DefaultCursor.SpawnArmy 的构造路径受上游 GodMode 约束。",
            ["OrderAddUnitToSquadron"] = "DefaultCursor.SpawnArmy 的构造路径受上游 GodMode 约束。",
            ["OrderBattleUnitSetHealth"] = "BattleUnitCursor.UpdateCheats 调试方法。",
            ["OrderChangeMovementRatio"] = Mixed["OrderChangeMovementRatio"].Why,
            ["OrderCompleteConstructionAt"] = "SendCompleteConstructibleOrder 的上级按钮检查 GodMode。普通购买使用合法买断入口。",
            ["OrderCompleteEmpireWideConstruction"] = Mixed["OrderCompleteEmpireWideConstruction"].Why,
            ["OrderForceDistrictAffinity"] = "DistrictPainterCursor 的切换来自 FloatingWindow_DistrictPainter。",
            ["OrderForceGainEraStarScore"] = "EraStarsUtils 方法来自调试按钮，不能授予星数。",
            ["OrderGiveGodResource"] = "ResourceItem.DebugButton 的单击与中键操作，不能直接增加资源。",
            ["OrderSpawnArmy"] = "DefaultCursor.OnClick 0006 的受限分支调用 SpawnArmyIfNeeded。",
            ["OrderSpawnSquadron"] = "DefaultCursor.OnClick 0006 的受限分支调用 SpawnArmyIfNeeded。",
            ["OrderTutorialMinorArmyFreeze"] = "ArmyPinTutorialAnchorHandler 的教程锚点控制。"
        };

    public static readonly IReadOnlyDictionary<string, string> Session =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderChangeGameOption"] = "全局游戏选项由主持端管理，不能让单席更改共同实验设置。",
            ["OrderContinueGameAfterEndGame"] = "EndGameWindow.ContinueGame 发生在原生终局后。保留胜负边界。",
            ["OrderEmpireResign"] = "暂停菜单确认或退出界面触发。真实玩家按钮涉及退赛，不向研究席开放。"
        };

    public static readonly IReadOnlyDictionary<string, string> Receipts =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["OrderBattleResultAcknowledge"] = "正常表现层自动消耗事件 47。仅在原生确认仍需玩家时保留原有 ack 路径。",
            ["OrderAirStrikeStartAcknowledge"] = "PresentationAirStrike 播放加载或准备回调。",
            ["OrderAirStrikeResultAcknowledge"] = "PresentationAirStrike 结果或命中回调。",
            ["OrderArtilleryStrikeStartAcknowledge"] = "PresentationArtilleryStrike 播放加载回调。",
            ["OrderArtilleryStrikeResultAcknowledge"] = "PresentationArtilleryStrike 结果或命中回调。"
        };

    public static readonly IReadOnlyDictionary<string, (string Path, string Why)> Equivalents =
        new Dictionary<string, (string Path, string Why)>(StringComparer.Ordinal)
        {
            ["OrderDeclareAnyWar"] = ("diplomacy", "光标弹窗可优先突袭、其次正式。仅使用显式 DeclareSurpriseWar 或 DeclareFormalWar，不代选。"),
            ["OrderClearBoughtResourceAccesses"] = ("trade_buy", "AI 位集批量清空。玩家按卖方与单一资源明确 reduce，count=0 经 OrderSetTradeResourceAccessCount。"),
            ["OrderClearTechnologyQueue"] = ("research_queue", "未见批量清空按钮。本席按 index 明确 remove，依赖项交由游戏处理。"),
            ["OrderChangeWorkplacePopulation"] = ("city_workers", "AI 绝对值改派。普通面板用 OrderMoveWorkplacePopulation，明确来源、目标与人数。"),
            ["OrderBuyoutConstructionByGuid"] = ("city_buyout", "AI 按 GUID。普通买断用 OrderBuyoutConstructionAt，受队首与本席报价限制。"),
            ["OrderBuyoutConstructionWithPopulationByGuid"] = ("city_buyout", "AI 按 GUID。普通人口买断用 OrderBuyoutConstructionWithPopulationAt。"),
            ["OrderRemoveAllConstructions"] = ("city_queue", "未见普通全清操作。撤回所选行用 OrderRemoveConstructionAt，禁止批量代清。"),
            ["OrderRemoveConstructionByGuid"] = ("city_queue", "AI 直接按 GUID。普通队列撤回选择精确行。"),
            ["OrderDisbandArmy"] = ("army_upkeep", "自动测试中的整军解散与所选成员解散不同。仅按明确名单发送 OrderDisbandUnits。"),
            ["OrderDisbandSquadron"] = ("air_command", "开发浮窗整队解散。只保留本席名单绑定的 OrderDisbandUnits。"),
            ["OrderSetPatronageInvestmentLevels"] = ("minor_action", "AI 同时设置两种投入。普通面板通过 OrderPatronizeMinorEmpire 一次一个币种。"),
            ["OrderStartCrisisVote"] = ("diplomacy", "开发浮窗直接开票。普通路径先做 DeclareInternationalCrisis，保留双边前置条件。"),
            ["OrderChangeSurrenderMoneyState"] = ("surrender_terms", "AI 可更改个人赔款开关。普通界面只展示该计算结果，其余条款分别选择。"),
            ["OrderCancelEmpireWideConstruction"] = ("city_queue", "开发浮窗销毁整个工程。普通玩家可撤回指定城市参与，二者不等价。"),
            ["OrderCancelArmyAction"] = ("army_action", "互操作助手不证明存在任意动作取消按钮。按动作使用其各自的停止入口。")
        };

    public static readonly IReadOnlyDictionary<string, (string Path, string Why)> Manual =
        new Dictionary<string, (string Path, string Why)>(StringComparer.Ordinal)
        {
            ["OrderFurtherActions"] = ("本席路线继续", "MandatoryFurtherableArmies.Activate 000B 调用界面继续移动。ArmyReadiness 绑定可续行清单和起点，不等于 end_turn。"),
            ["OrderCancelChangeFaction"] = ("culture_transition", "有 SendCancelOrder 与卡片初始化辅助调用。玩家只使用显式取消入口。"),
            ["OrderBattleConfirmation"] = ("battle_command confirm", "Confirmation，本席确认并写入手动偏好。"),
            ["OrderBattleSetInstantResolve"] = ("battle_command instant", "Confirmation 本席即时偏好，禁止手动实验中使用。不是强制结算。"),
            ["OrderBattleEndRound"] = ("battle_command end_round", "当前本席战术轮。与表现回执分开。"),
            ["OrderBattleEndDeployment"] = ("battle_command end_deployment", "本席部署窗口，提交自己的部署。"),
            ["OrderAcknowledgeBombardmentAftermath"] = ("acknowledge_report", "手动 DismissPin 0079。仅能选择本席收到的具体报告。"),
            ["OrderCreatePingAt"] = ("map_ping", "PingCursor.OnClick。选择已探索的目标和原生接收条件。"),
            ["OrderAcknowledgePing"] = ("map_ping", "PingPin_StackItem.DismissButton_Click。只确认本席实际收到的标记。"),
            ["OrderDestroyPing"] = ("map_ping", "PingPin_StackItem.DismissButton_Click。只能撤回本人标记。"),
            ["OrderSetTradeResourceAccessCount"] = ("trade_buy", "TradePopup.ConfirmButton_LeftClick。单一资源使用明确的新总数量。"),
            ["OrderBuyAllTradeResourceAccesses"] = ("trade_buy", "BuyAllLuxuriesToggle 或 BuyAllStrategicsToggle，玩家明确选择类别。"),
            ["OrderEnqueueTechnology"] = ("research_queue add / top", "TechnologyScreen 或 TechnologyWindow 的 TechnologyItem_Switch。"),
            ["OrderMoveTechnologyInQueue"] = ("research_queue move", "同一队列中明确的来源和目标，关联调整由原生处理。"),
            ["OrderRemoveTechnologyAt"] = ("research_queue remove", "TechnologyScreen.TechnologyItem_Switch 006C，本席队列行。"),
            ["OrderRemoveTechnologyByName"] = ("桥内 remove_technology", "TechnologyWindow.TechnologyItem_Switch 00B9。不能由此推断存在按名称删除的模型入口。"),
            ["OrderMakeNarrativeEventChoice"] = ("resolve_event", "必须是已收到且可选的叙事事件和其当前选项，不可改写通知。")
        };

    public static readonly HashSet<string> SystemInternal = new(StringComparer.Ordinal)
    {
        "OrderBattleForceNextState", "OrderBattleStopWaitingForThirdPartyReinforcement",
        "OrderBattleUnitActionServerAcknowledge", "OrderCancelAction", "OrderContinueGotoAction",
        "OrderForceFinishTurn", "OrderSetControlledByHuman", "OrderWaitForOrderReplication"
    };

    public static readonly IReadOnlyDictionary<string, (string Tag, string Path, string Why)> Requests =
        new Dictionary<string, (string Tag, string Path, string Why)>(StringComparer.Ordinal)
        {
            ["RequestBattleUnitActionAt"] = ("已绑定本席求值", "仅注册的战术请求", "原生 EvaluateBattleUnitActionAt 0024 读桌面席。BattleQueryViewer 验同一请求对象、战斗、单位、格、回合和载入。未命中不得复用结果。"),
            ["RequestWarScoreBreakdown"] = ("按双边参数求值", "仅双方直接交战", "桌面信息只在 UI.TryBindRequest 005B 组装。SimulationEvaluator.Evaluate 0006、0012 读 MyEmpireIndex 和 OtherEmpireIndex。WarDiplomacyDetails 绑定双方。"),
            ["RequestBattleReload"] = ("系统重载有写入", "禁止用作查询", "原生超时或调试触发。ProcessBattleReloadRequest 00AB、00D0 可补发客户端回执，00ED–00FE 清战报并重载状态机。"),
            ["RequestAllTechnologies"] = ("另有本席读数", "研究面板", "SocietyWondersEventsExtractor 读取本席 AllTechnologies，SciencePrerequisites 和 ScienceQueueFacts 提供先决与队列。未声明界面字段完全对齐。"),
            ["RequestNarrativeEventLocalizedStringParameters"] = ("另有本席读数", "事件详情", "InspectNarrativeEvent 读取已选叙事事件的本地化参数。未见独立构造。"),
            ["RequestConstructibleEffectEvaluation"] = ("效果映射间接读取", "定义检查", "EffectMapperAccess.CreateConstructibleSpec → GetConstructibleEffects。"),
            ["RequestSimulationEventEffectsEvaluation"] = ("效果映射间接读取", "定义检查", "EffectMapperAccess.CreateSimulationEventSpec → GetSimulationEventEffectsEvaluation。"),
            ["RequestStatusInfosEffectsPreview"] = ("效果映射间接读取", "定义检查", "EffectMapperAccess.CreateStatusPreviewSpec。与 RequestStatusInfosEffectsEvaluation 分开统计。"),
            ["RequestUnlockEmpireBonusEffectEvaluation"] = ("效果映射间接读取", "定义检查", "EffectMapperAccess 绑定 GetUnlockEmpireBonusEffects。"),
            ["RequestWorldPositionEvaluation"] = ("席位不安全", "禁止通用坐标查询", "SimulationEvaluator.Evaluate 0021、0339 读桌面帝国。NativeExtrasPreviews 明确拒绝。"),
            ["RequestBattleWorldPositionEvaluation"] = ("席位不安全", "禁止通用坐标查询", "SimulationEvaluator.Evaluate 0021 读桌面帝国。NativeExtrasPreviews 明确拒绝。"),
            ["RequestChangeVisibilityStatus"] = ("渲染流程", "仅原生渲染", "TileInfoToConstHexBufferProvider.SendVisibilityRequestIFN。无独立玩家查询证据。"),
            ["RequestNewWorld"] = ("渲染流程", "仅原生渲染", "TileInfoToConstHexBufferProvider.SendRequestIFN。名称不证明创建游戏，也不证明可用于世界查询。"),
            ["RequestLoadGameSaveDescriptor"] = ("会话与存档", "仅主持端", "加载存档列表的元数据。不得交给参赛席。"),
            ["RequestLoadLastAutoSave"] = ("会话与存档", "仅原生同步", "EndTurnWindow_SyncLight.OnResync。涉及载入变化。"),
            ["RequestSave"] = ("会话与存档", "仅主持端", "GameManager.SaveGame，涉及存档写入。"),
            ["RequestColorPaletteUpdate"] = ("会话与存档", "仅原生配置", "玩家配置 SaveColors，非游戏策略输入。"),
            ["RequestInstantBattleResultPrediction"] = ("内置 AI", "不开放", "仅见 AI 预测路径。与普通 RequestInstantBattleResult 分开，不能替换。"),
            ["RequestControlBannerSocietyTooltip"] = ("另有本席读数", "社会面板与本席提示", "ControlBannerSocietyTooltipBrick 0011 和社会弹窗 Refresh 0041 均取本席。CultureManager.FillTerritoryInfluencedCountByEmpireIndex 003F 和 ProcessRequestControlBannerSocietyTooltip 0030 同读 InfluencerBeliefIndex，AI.Synchronize 016C 将计数复制至 CulturallyControlledTerritoryCount。需核实当前情景和按钮条件。"),
            ["RequestResourceEffectEvaluation"] = ("席位不安全", "禁止通用资源求值", "SimulationEvaluator.Evaluate 0005 依赖桌面帝国，01C5 含全图资源总量。不能原样转给本席。"),
            ["RequestSimulationEventEffectsMultipleEvaluations"] = ("已绑定本席求值", "cultures / legacy_current", "EmpireScreen_LegacyTraitItem.BindLegacyTraits 00E9–0106 仅多项。只接本席当前时代已获且可见的完整菜单。限无动态回调的描述符及费用分支，逐项取原生标题、效果和顺序。"),
            ["RequestTerritoryStealthDetection"] = ("已撤销未证入口", "不开放逐项分解", "StealthTerritoryDetectionTooltipBrick.Bind 001E 有构造，领土地针只提供 ITerritoryIndexProvider。未证实提供分解提示所需的另一接口。历史回放仍可识别。"),
            ["StealthTerritoryDetectionDetailsRequest"] = ("原生地针详情", "territories / stealth", "核对本席时代功能开关、已探索地理及可选中心。使用原生面板两种格式显示，跳过本席重复行、零值敌方和身份未确认的分项。"),
            ["StealthDetectionAtRequest"] = ("未核提示", "需复核", "TileStealthDetectionAsyncOperation。逐格探测涉及视野，不能据构造直接接入。"),
            ["RequestDump"] = ("诊断或编辑", "不开放", "诊断、调试、重置或导出，不具备玩家决策依据。"),
            ["RequestExportScenario"] = ("诊断或编辑", "不开放", "诊断、调试、重置或导出，不具备玩家决策依据。"),
            ["RequestForceNetworkDesynchronization"] = ("诊断或编辑", "不开放", "诊断、调试、重置或导出，不具备玩家决策依据。"),
            ["RequestNetworkDesynchronizationReport"] = ("诊断或编辑", "不开放", "诊断、调试、重置或导出，不具备玩家决策依据。"),
            ["RequestOrderStatisticsReset"] = ("诊断或编辑", "不开放", "诊断、调试、重置或导出，不具备玩家决策依据。"),
            ["SelectEntityForDebuggerRequest"] = ("诊断或编辑", "不开放", "诊断、调试、重置或导出，不具备玩家决策依据。"),
            ["RequestBattleAttackFailureFlags"] = ("另有相关预览", "战术预览", "本席战术游标已走 RequestBattleActionPreview，不断言同字段。"),
            ["RequestBattleAttackInfo"] = ("另有相关预览", "战术预览", "本席战术游标已走 RequestBattleActionPreview，不断言同字段。"),
            ["RequestBattleMoveAndAttackFailureFlags"] = ("另有相关预览", "战术预览", "本席战术游标已走 RequestBattleActionPreview，不断言同字段。"),
            ["RequestRansackPreview"] = ("另有相关预览", "掠夺预览", "当前有具体目标和贸易节点路径，未证明通用请求可替代。"),
            ["RequestSettlementStartingPackageEffectsEvaluation"] = ("席位不安全", "禁止直接求值", "SimulationEvaluator.Evaluate 0011 读取桌面帝国。不能按另一席的城市初始建筑能力推算。"),
            ["RequestDiplomaticAbility"] = ("无直接构造", "需复核", "有处理方法，不等同 RequestDiplomaticAbilityEffectEvaluation。")
        };
}
