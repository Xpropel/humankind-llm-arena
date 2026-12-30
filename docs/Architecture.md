# 从游戏画面到模型回执

## 数据经过哪些模块

| 阶段 | 代码 | 核验重点 |
| --- | --- | --- |
| 采集 | [插件入口](../src/HumankindLLMBridge/Plugin.cs)、[Extractors](../src/HumankindLLMBridge/Extractors) | 区分本席可见值、缺失值、过期值与受战雾保护的信息。 |
| 约束 | [PlayerScope](../src/PlayerScope)、[Contracts](../src/HumankindArena.Contracts) | 绑定席位、回合、对象标识、可见性和选项。跨席共享前重新审查可见范围。 |
| 呈现 | [CliHost 面板](../src/HumankindArena.CliHost/Panels)、[工具定义](../src/HumankindArena.Orchestrator/Tools/Catalog) | 检查模型实际得到的字段、单位、可用参数和预算裁剪。 |
| 选择与下单 | [模型适配](../src/HumankindArena.Orchestrator/Llm)、[工具处理](../src/HumankindArena.Orchestrator/Tools)、[原生命令](../src/HumankindLLMBridge/Orders) | 复核模型意图、当前目标、前置条件、派发时点和拒绝原因。 |
| 反馈 | [前后差异](../src/HumankindArena.Orchestrator/Tools/Simulation/Diffs)、[回执账本](../src/HumankindArena.CliHost/AtomicOrderReceiptLedger.cs) | 分开检查受理结果、同目标变化、返回给模型的文本与后续请求。 |
| 复核 | [TransferAudit](../tools/TransferAudit)、[PlayerDataAudit](../tools/PlayerDataAudit)、[NativeArenaCli](../tools/NativeArenaCli) | 区分静态覆盖率、合成反例、离线回放、实机执行与模型接收。 |

[WebDashboard](../src/HumankindArena.WebDashboard)、[OverlayHud](../src/HumankindArena.OverlayHud) 与 [Observer](../tools/Observer) 面向观察者。对比时要控制视角，防止将观察者特有的事实误判为模型漏读。场景工具位于 [ScenarioBank](../tools/ScenarioBank)，仓库不附带真实场景档。

## 复现一个问题

优先把现象缩小到两个可控快照和一条明确命令。保留有关联的目标标识，替换一切真实用户数据。再给出一个易混淆的反例。

| 场景 | 检查 | 反例 |
| --- | --- | --- |
| 军事移动 | 同一支部队、路径、行动点与到达回合 | 另一支部队同回合经过同一格 |
| 战斗预览 | 请求的发起者、可见目标、预览跨度和回复顺序 | 两个并行请求逆序返回，或等待期间目标离开视野 |
| 外交 | 双方身份、谈判中仍生效的条款、原生接受条件 | 同名条款来自上一次提议，或对手已更新报价 |
| 购买 | 支付对象、支付渠道、购买前价格、更新后的队列与可见效果 | 余额变化由其他事件引起，或新队首恰好同名 |

## 读懂结果

派发、原生受理、效果可观察、反馈已生成、下一次模型请求包含反馈，这五项要分别记录。延迟结算的命令可能需要跨回合核验。证据不足时保留未知，不把空值填成零，也不把其他对象的变化归给本次命令。

[路由清单](RouteProofMatrix-411.json) 和 [字段回退登记](FieldProvenanceAndFallbackRegistry.json) 反映封存时的静态检查。它们不能证明每条路径都在实机触发，也不能单独给出模型对战成功率。正式研究门禁保持关闭。
