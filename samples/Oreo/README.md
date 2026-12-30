# Oreo 客户端发行配置

本目录维护 Oreo 的专用频道、[在线适配插件](Plugins/oreo-online/README.md)、[剧情战役库](Plugins/oreo-campaigns/README.md)、主题、图标、任务与地图索引、渲染选项插件、两个任务地形插件和便携启动器。游戏渲染素材由 [Oreo 引擎仓库](https://github.com/ppap11404/Oreo) 的 RenderAssets.json 管理。原版游戏数据、个人设置、缓存、存档和编译产物不入库。

## 剧情战役

从“战役”进入剧情战役库，选择战役、章节和难度。“经典任务”保留原有任务列表。玩家可以把工坊导出的单人 `.oreopak` 拖到“导入战役”区域。进度按战役 ID、存档版本、档位分别保存。更新时保留 `Game/UserData` 及玩家自行安装的战役。

“设置 → 显示”提供窗口模式、抗锯齿、载具、水面、动态光照、环境滤镜、高清替代素材和 DX12 截图兼容选项。剧情战役沿用游戏设置，工坊测试仍使用独立配置。

## 可选经典菜单

[红色警戒 2 和尤里的复仇](Plugins/oreo-classic/README.md) 共用一个主题插件。请在安装后使用自己的游戏文件生成本地缓存，重启客户端后在界面主题下拉框里选择。

## 在 Windows 上构建

联机插件要求 API 3 宿主。若本地仍使用内置联机适配的旧客户端，请在 [API 3 上游源码](https://github.com/hejiajun107/blazor-cncnet-client/tree/476444e1e03a4034cf28abc34d951da43d0f5d2f) 中执行 dotnet publish，将结果作为下方 --client 参数传入。

准备 Python 3.10 以上、.NET 10 SDK、WebView2、可用的 .NET Framework csc.exe 和一份干净的 Oreo-CnCNet 内容目录。源目录需包含 ClientApp、Resources 和 Game 中的地图、模组、语言、地形与许可证。使用经过检查的发行目录，避免将个人地图或私有插件打入包内。以下命令在客户端仓库根目录执行。

```powershell
$env:Path = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319;$env:Path"
dotnet publish src/BlazorCncnetClient/BlazorCncnetClient -c Release -r win-x64 --self-contained -o ../client-publish
python samples/Oreo/stage.py ../Oreo-CnCNet ../Oreo ../release-standard --client ../client-publish --exe ../build/Oreo.exe --player ../build/OreoPlayer.exe --standard
```

- 输出必须是新目录。启动文件为 Oreo/OreoLauncher.exe。脚本从当前源码编译插件，并加载 Afterfall 资源主题。插件中心目录按 ID 更新。
- `Oreo.exe` 和 `OreoPlayer.exe` 应来自同一份引擎源码。未传 `--player` 时使用原安装目录的 `Game/OreoPlayer.exe`。脚本默认只取已有的 PolarEcho、Nightwatch、SignalRun 三个同名战役包。可重复传 `--campaign 文件路径` 指定本次要随包分发的完整列表。每个包都会在成品目录中校验，不会复制工坊、测试报告和战役进度。
- 标准版在 Extras/Game/Mods 单独存放 AsterRing 和 TrellisFortress，主目录保留 GatewayUrban 和 MirageSlate。省略 --standard 会保留全部四个模组和旧 XNB 资源。
- 默认不复制原版数据。运行前将自备正版游戏数据放到 Oreo/Game/Data。本地验证可以用 --data 指定包含 MIX 和 CSF 的目录。请勿公开分发原版数据或无再分发许可的音效。
- 若只有 WMA，先用 FFmpeg 和 Convert-MenuMusic.ps1 -Resources 指向源 Resources 目录生成同名 OGG。打包时仅移除输出目录中已有兼容替代的 WMA。Afterfall 两份可选音效从本地插件目录读取，缺少时回退到客户端音效。
- 快捷方式和已安装客户端无需重新打包。脚本只生成新目录，用户设置从干净模板开始。发布联机包时请让所有测试员使用同一构建。

客户端配置保留 Rampastring 和 The Dawn of the Tiberium Age 的署名。渲染插件附带原许可证。
