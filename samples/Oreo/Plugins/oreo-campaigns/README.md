# Oreo 战役库

在 Windows 客户端的战役页面打开“剧情战役”，左侧选择战役，右侧查看章节、目标和解锁条件。打完一关后可进入下一章或重演本关。首次通关奖励只发放一次。各个战役按自身规则提供难度、装备、分支及结局。用“经典任务”可回到原任务页面。

## 安装布局

客户端从 `page.campaign.aside` 加载本插件。仅在游戏标识为 OREO 且程序名为 Oreo.exe 的 Windows 安装中启用。保留其余插件，在 Resources/ClientDefinitions.ini 现有的 [Plugins] 段登记 `oreo-campaigns=Plugins/oreo-campaigns`。

```text
Plugins/oreo-campaigns/
    plugin.ini  Oreo.Campaigns.dll  campaigns.css  campaigns.js
Game/
    Oreo.exe  OreoPlayer.exe  config.toml  VERA.INI  RA2MD.ini
    Campaigns/*.oreopak
    RenderFilters/polar-signal.wgsl
    RenderAssets/
    UserData/Campaigns/
```

在引擎仓库通过项目的编译包装器构建同版程序。把产物 vera20k.exe 和 oreo-player.exe 分别复制为上述程序名。客户端使用 [发行脚本](../../README.md) 构建并验证，游戏资源沿用已有安装。玩家电脑无需 Python、Rust、.NET SDK 或工坊。仍需 Windows 客户端运行环境、WebView2 和可用的游戏数据。

```powershell
python -m tools.cargo_run -- build --profile fast --locked -p vera20k --bin vera20k -p oreo-studio --bin oreo-player
```

## 制作和更新

工坊发布的单人战役包必须包含 flow.json。旧包仍可直接加载。新版可在战役定义中加入可选的 publication 字段，让玩家在库内看到发行信息。

```json
{
  "id": "polar-echo-chronicle",
  "season": 1,
  "publication": {
    "author": "Oreo",
    "version": "2.0.1",
    "minPlayer": 1,
    "requirements": "原版游戏数据",
    "cover": "signal-lu.png"
  }
}
```

- 以上字段是战役定义的片段。封面可省略，填写时使用首章包内的 PNG 文件名。需求说明用于展示，minPlayer 是玩家端协议的最低版本。战役只会引用本机已安装的渲染滤镜。开发者需单独随运行资源分发新增的 WGSL。
- 相容更新保留 id、season、已发行的关卡和难度 ID、变量类型和物品 ID。包摘要校验文件内容，读写进度时还会比较版本标记。进度校验失败时保持旧包，制作大改版时提升 season 即可独立保存。
- 同一 id 和 season 的包需经确认才覆盖。原包备份到 Game/UserData/Campaigns/Packages。导入时只接收本地单个 .oreopak，文件名由客户端决定。替换期间不能有运行中的战役。校验可发现坏包，不能证明作者身份，请只安装可信来源的内容。
- 进度路径为 Game/UserData/Campaigns/flow-{id}-v{season}/slot-{default,second,third}。首次打开时可从原 StudioOutput/Players 下同一包摘要的相同档位复制进度，已有进度优先。重开会备份，恢复时当前档留在 History。这里的进度指跨关状态，关内即时存档仍遵循游戏原有规则。

## 启动和验收

战役库启动固定的 Game/OreoPlayer.exe，按文件名读取 Campaigns 内的内容。一次请求只处理一个操作。查询、验证、封面、打开档位、变更进度、备份重开、恢复、开局分别使用 `inspect`、`verify`、`cover`、`open`、`change`、`archive`、`restore`、`start`。客户端无法提交胜负、发放奖励或指定任意启动程序。游戏在独立目录运行，声音和显示等设置从本机配置读取。联机配置和工坊测试输入不会进入战役。

从客户端仓库根目录运行以下检查。它只使用成品包和两个程序的临时副本，覆盖校验、路径限制、无效指令、过期进度、切档、备份和恢复，不启动实际对局。

```powershell
python samples/Oreo/tests/oreo-campaigns/smoke.py ../release-standard/Oreo/Game
```

另需从客户端实测剧情选择、结算、重启后继续、重玩、更新前后进度及画面设置。将音效、语音和音乐音量先设为零，避免测试时出声。
