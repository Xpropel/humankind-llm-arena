# 独立检出与受保护的构建

## 无需游戏的检查

使用 Git 和 Python 3.10 或以上版本，在仓库根目录执行。以下命令不依赖游戏、模型服务或 .NET SDK。

```powershell
python -B tools/verify_source.py
python -B tools/verify_source.py --history
git diff --name-status sr37-r281 sr37-r282
```

默认检查 Git 暂存区，`--history` 检查本地引用可达的所有版本。浅克隆只能检查本地已有的对象。

## Windows 构建

使用独立检出目录，先阅读 [项目保护规则](../AGENTS.md)。受保护入口要求 PowerShell 7.5 或更高版本。编排器和传递审计工具使用 .NET 8。Bridge 面向 .NET Framework 4.7.2，需要本机合法安装的游戏托管程序集、BepInEx 和 Harmony。依赖恢复可能访问 NuGet。所有示例均在仓库根目录执行。

先只运行保护自检和任务预检。任一失败都应停止，不得尝试绕过入口或修补用户、系统 PATH。

```powershell
$guard = '.\BuildSafety\Invoke-Guarded.ps1'
$task = '.\BuildSafety\Build-Source.ps1'
& $guard -SelfTest
& $guard -ScriptPath $task -CheckOnly
```

确认自检报告中 `SdkInvoked` 为假、`ParentAndPersistentValuesUnchanged` 为真、`ProjectTools` 为零，并审阅任务脚本。需要构建时才在同一终端选择下列命令。

```powershell
& $guard -ScriptPath $task -ScriptArguments @('Orchestrator')
& $guard -ScriptPath $task -ScriptArguments @('TransferAudit')
```

Bridge 需要显式传入本机的安装目录。下面的路径是占位示例。专用任务将输出暂存到检出目录的 `artifacts/bridge`，不执行安装或启动游戏。

```powershell
& $guard -ScriptPath $task -ScriptArguments @('Bridge', 'X:\Example\HUMANKIND')
```

构建脚本只负责上面的三个目标。解决方案中的其他组件和 C++17 原生工具保留源码，历史脚本与实机测试须在各自获准的工作区另行核验。仓库没有自动启动模型或部署插件的步骤。

## 模型配置与测试边界

[示例目录](../scripts/profiles) 描述参数结构，例如 [四席编排可用的配置模板](../scripts/profiles/xs-deepseek-1214.example.json)。模板不包含用户凭据，`relay.example.invalid` 不能用于实机。实际地址、模型权限和凭据由独立运行环境管理。

脱敏副本同时替换了编排器和审计工具中的受信中转主机。要在新检出上恢复该通道，需要在隔离的私有构建副本内同步还原已批准的精确主机及运行配置，并重新核验传输与审计。只改配置 URL 无法通过原有主机检查。不得放宽主机匹配或把中转专用凭据传给自定义地址。

静态审计表来自封存包。部分历史测试还需要游戏 DLL、外部场景、原始启动器或本地服务。请明确记录测试覆盖范围，避免把静态检查或缺少前提而跳过的用例计作实机通过。
