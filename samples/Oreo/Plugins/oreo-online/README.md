# Oreo Online 1.0.0-preview.2

这是用于 Oreo 的 CnCNet 在线开局插件，采用 [客户端 API 3](https://github.com/hejiajun107/blazor-cncnet-client/tree/476444e1e03a4034cf28abc34d951da43d0f5d2f)。本次测试客户端由该提交的干净源码构建，游戏沿用 V2-Fix2 + LL1 包的 Oreo.exe。旧版客户端内置的联机代码不参与本次构建。

## 使用方法

本地测试目录内已安装插件。双击 `Oreo/OreoLauncher.exe`，按正常流程选择在线游戏。首次建议先用普通地图和随机出生点，让两端使用相同的 API 3 客户端、插件、游戏和模组。测试实例已把游戏音效、语音和音乐音量设为零。

单独装插件时，把插件压缩包里的 `oreo-online` 文件夹放到 API 3 客户端安装根目录的 `Plugins` 下。在 `Resources/ClientDefinitions.ini` 的已有 `[Plugins]` 段加入以下一行，保留其他插件并重新启动客户端。

```ini
oreo-online=Plugins/oreo-online
```

确认 `[Settings]` 中已有 `LocalGame=OREO`。旧版内置适配的 API 2 客户端不能通过单独复制 DLL 升级到 API 3。不要把宿主 DLL 放入插件目录。插件缺失、加载异常或同一游戏有多个适配器时，当前宿主会退回内置流程。遇到这种情况请停止该次联机并检查插件加载状态。

## 分工与诊断

- 插件只接管 Oreo 在线房间。负责频道筛选、V2 玩家编号和节点匹配、UDP 本地转发、玩家映射、游戏探测和 O2 确认。单人在线房间跳过多人校验及隧道申请。
- 房主在准备文件后发 O2PREP，加入者收到后准备一次。插件执行 `Oreo.exe --probe --map spawnmap.ini`，对比版本、地图、规则、房间选项和玩家等九项摘要。全部一致后由宿主提交 START。加入者复用已检查的文件，失败时用 O2NO 或 O2STOP 取消。
- 宿主负责房间快照、申请编号、生成文件、启动游戏和回收资源。插件创建的 UDP 桥通过 TryAttach 移交给宿主。开局阶段记录在 `ClientApp/logs/Oreo-Start.log`，诊断计数在 `ClientApp/logs/Oreo-Link.log`。
- `SourceOrder` 固定房主在前，其他真人按昵称排序，含观战。`MultiOrder` 本人第一，其他真人保持相对顺序。每端写本机回环端点及 SourceIndex，使用本地转发时省略 Tunnel 段。

## 构建与复测

使用 .NET 10 SDK。以下命令在包含 samples/Oreo 的目录执行，`$bin` 指向 API 3 客户端的 Release 构建目录。若工作区仍保留旧版客户端源码，请从上面链接的上游提交单独构建宿主，再将其输出路径传给插件项目。

```powershell
$bin = "D:/client-api3/src/BlazorCncnetClient/BlazorCncnetClient/bin/Release/net10.0"
dotnet build samples/Oreo/Plugins/oreo-online/Oreo.Online.csproj -c Release "-p:CncNetClientDir=$bin" -o ./out/Plugins/oreo-online
```

将输出安装到独立的 API 3 测试客户端，准备合法游戏数据后执行以下测试。脚本要求新的测试目录，生成三份静音副本和模拟开局文件。它只在本机测试，不连接线上房间。

```powershell
$install = "D:/test/Oreo"
./samples/Oreo/tests/oreo-online/Run-Smoke.ps1 -Install $install -ClientBin $bin -Fixture "D:/test/fixture-01" -Map "$install/Game/Maps/Standard/xmp01t4.map"
```

## 兼容性与验证范围

上游 5865c15 修复了随机出生点分配顺序、准备数据冻结、过期写盘与旧局退出，并保留了低编号。当前测试基线是 476444e。插件保留 V2-Fix2 的 O2 消息、摘要与转发格式，分配端和接收端统一处理有符号 16 位编号。准备时地图不可用会提前终止，加入端回报 O2NO。

验证了上游隧道编号测试、插件发现、三份静音游戏探测与本地 UDP 收发，以及模拟房间中的观战、AI、超时、取消重开和重复消息。另用真实 GameLaunchService.Prepare 对三端写盘，检查随机出生点及与旧 V2-Fix2 的摘要一致。生命周期测试使用真实会话管理代码和模拟房间。没有验证公网双机、旧版混房或完整对局。
