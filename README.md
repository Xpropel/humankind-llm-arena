# HUMANKIND LLM Arena

把多个模型接到同一局 HUMANKIND，让每个席位依据自己的视野下单。项目关注两个可以分别核验的问题。

- **模型看到了什么**　桥接层采集玩家可见的游戏状态，记录未知值、目标身份和观测时点。玩家工具据此生成模型读到的面板。
- **下单后发生了什么**　编排器把模型意图转成原生命令，再将命令回执、同一目标的前后观测和送回模型的文本分开记录。

这是一个独立开发的 HUMANKIND 插件与模型对战工具项目。本仓库公开经过脱敏的源码。游戏、第三方运行库、用户配置、存档和原始对战记录均留在仓库之外。游戏相关组件需在本地自行准备。

## 从哪里开始

| 你想做的事 | 入口 |
| --- | --- |
| 看清状态读取、决策和反馈链 | [架构与核验方法](docs/Architecture.md) |
| 确认工程基线、协议版本和导入范围 | [版本与来源](docs/Baselines.md) |
| 查看静态检查与受保护的构建步骤 | [开发说明](docs/Development.md) |
| 修改玩家可见性或原生命令 | [Bridge](src/HumankindLLMBridge) · [PlayerScope](src/PlayerScope) · [Contracts](src/HumankindArena.Contracts) |
| 修改模型工具、上下文或战斗处理 | [CliHost](src/HumankindArena.CliHost) · [Orchestrator](src/HumankindArena.Orchestrator) · [玩家手册](manuals) |
| 复核测试和证据 | [Orchestrator 测试](src/HumankindArena.Orchestrator/Tests) · [TransferAudit](tools/TransferAudit) · [PlayerDataAudit](tools/PlayerDataAudit) |
| 准备提交 | [提交前检查](SECURITY.md) |

## 首次检查

在独立检出目录执行下列命令。需要 Git 和 Python 3.10 或以上版本。检查只读本地 Git 对象，不启动 SDK、游戏、模型或浏览器。

```powershell
python -B tools/verify_source.py --history
```

模型配置示例在 [scripts/profiles](scripts/profiles)。中转域名采用保留占位符，示例没有凭据。项目默认的研究门禁保持关闭，仓库没有自动部署、实机对战或模型调用工作流。

## 版本

协议版本由 [Directory.Build.props](Directory.Build.props) 定义。工程迭代使用独立的 Git 标签。[R287](docs/Baselines.md#r287-的增量) 补充了自动探索和手动行军切换时的反馈。开启探索后，军队仍可能保留已有目的地。手动下令后，军队也可能停在原格等待续行。新版分开报告开关、位置和路线，并核对回执与两次玩家观察。R287 已通过离线验证，最近的实机样本来自 R284。

```powershell
git diff --stat sr37-r286 sr37-r287
```

需要本地运行库的构建请先读 [项目保护规则](AGENTS.md)。不要把本仓库直接检出到游戏安装目录或在跑的比赛目录中。
