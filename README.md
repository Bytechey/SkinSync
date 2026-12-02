# SkinSync

《Casualties: Unknown》（未知伤亡）的自定义皮肤与联机同步模组，当前版本 `1.2.8`（兼容 `Casualties: Together` 5.5.x 各分支，面板与存档管理器等模组统一为半透明黑白粗框风格）。

最初参考 Nexus Mods 上的 `SpriteReplacer` 起步，目前支持三个可玩角色（Experiment / Milky / Dune）的肢体与表情替换、背部翅膀、肢体配件、自定义血液、区块灯光粒子与序列帧动画，外加一套基于 Verlet 积分的尾巴物理摆动。单机装上就能用；如果装了 `Casualties: Together`（`CasualtiesMP` 5.5.x），房间里同样装了本模组的玩家会自动看到彼此的皮肤、配件开关和尾巴摆动参数。

## 安装

先给游戏装好 BepInEx 5，再把发布页的压缩包直接解压到游戏根目录（内含 `BepInEx/plugins/SkinSync/SkinSyncMod.dll`），或者单独把 `SkinSyncMod.dll` 放进 `BepInEx/plugins/`（直接放根目录，或者建个 `BepInEx/plugins/SkinSync/` 子目录放进去都行）。皮肤包统一放在 `BepInEx/plugins/CustomSprites/` 下，一套皮肤一个文件夹：

```text
Casualties Unknown/
└── BepInEx/
    └── plugins/
        ├── SkinSyncMod.dll
        └── CustomSprites/
            ├── MySkinA/
            │   ├── Body/
            │   ├── Head/
            │   ├── Wings/
            │   ├── Accessories/
            │   ├── Blood/
            │   ├── wings.json
            │   ├── accessories.json
            │   ├── blood.json
            │   └── baseSizes.json
            └── MySkinB/
                ├── Body/
                └── Head/
```

平时玩家直接解压压缩包时，经常多套一层同名目录（变成 `CustomSprites/MySkinA/MySkinA/Body/`），模组会自动往里剥一层，不用手动搬文件。目录名如果用 `_` 或 `.` 开头会被跳过，想临时关掉某套皮肤改个前缀就行。

## 界面与按键

面板采用半透明纯黑白粗框界面，皮肤卡片网格会按窗口宽度自动排成 1 至 3 列，尾巴参数 "重置默认" 带有 4 秒二次确认以防误触。如果同时装了 `CuSaveManager`，SkinSync 会直接挂进它的侧边栏页签，跟它共用一套窗口开关和鼠标拦截，省得两个模组各自锁界面把游戏按钮搞失灵。

没装 `CuSaveManager` 时，主菜单右上角和局内按 `Esc` 暂停后的右下角都会多出一个 "皮肤同步" 按钮，也可以直接按快捷键。下面四个按键都能在面板 "设置" 页重新绑定或清除：

| 默认按键 | 作用 |
| --- | --- |
| `F10` | 打开或关闭面板（未嵌入 `CuSaveManager` 时生效） |
| `F6` | 切到下一个皮肤 |
| `F7` | 切到上一个皮肤 |
| `F8` | 重新扫描 `CustomSprites`，改了贴图或 JSON 后按一下就能热刷 |

启动游戏时如果开着更新提示（默认开启），模组会访问一次 GitHub Releases 检查有没有新版本；发现更新后只在主菜单左上侧给出跳转提示，点旁边的 `[×]` 可以关掉当次提示，不想联网检查也可以去面板 "设置" 页把更新提示关掉。

## 皮肤包里能放什么

自己画皮肤推荐直接用配套的桌面工具 `CasualtiesUnknown-SkinEditor`，导出时目录和 JSON 都会自动配好。如果想手改文件夹，各个文件的作用如下：

| 目录或文件 | 用途 |
| --- | --- |
| `Body/`、`Head/` | 放躯干四肢、尾巴和脸部表情 `.png`。实际加载是递归扫整个皮肤目录并按无后缀文件名匹配（不区分大小写），分目录主要是方便管理。 |
| `Wings/`、`wings.json` | 放 `wingUL`、`wingDL`、`wingUR`、`wingDR` 四片翅膀图，`wings.json` 调偏移、角度和层级；没放图就不挂翅膀。 |
| `WoundView/`、`WoundView/woundview.json` | 放医疗伤势面板（`H` 键）的身体剪影贴图（如 `headoutline`、`headMiddle`、`thoraxOutline` 等，支持 `L`/`R` 后缀区分左右肢体）；未放自定义贴图且开启自动生成时，模组会按皮肤头部特征与翅膀自动合成原版黑白红风格的纯白剪影（自定义贴图始终优先）。游戏内设置页支持一键预设与匹配当前皮肤色，点击 `#RRGGBB` 色块按钮可弹出独立的局内悬浮 RGB 调色盘选色（手动 R/G/B 滑块默认折叠收纳），也支持在 `woundview.json` 预设 `panelColor`/`panelAccentColor`/`panelTextColor`/`panelCritTextColor`/`speciesLabel`。 |
| `Accessories/`、`accessories.json` | 往肢体上挂衣服或饰品，支持 `secondaryLimbs` 把一件衣服拆到大小臂等多个关节跟着动。 |
| `Blood/`、`blood.json` | 改肢体血迹、喷血粒子、流鼻血和吐血的配色、贴图、发光或序列帧。默认关闭以省帧数，需要时去面板 "设置 -> 视觉" 里打开。 |
| `*.zones.png`、`*.zones.json` | 跟部件贴图同名的遮罩图和特效配置，用来在身体指定像素区域挂 URP 2D 灯光（含呼吸闪烁）、粒子发射器或序列帧。 |
| `Menu/`、`Menu/menu.json` | 放主标题视差立绘（`portrait.png`、可选眨眼帧 `portrait_blink1.png` / `portrait_blink2.png`、轮廓 `outline.png`、高光 `shine.png`）与新局选角卡片立绘（`select.png` / `select_frame.png`），支持按 `Experiment`/`Milky`/`Dune` 子目录细分与 `menu.json` 调整偏移、缩放及选角简介文案；未放自定义贴图且开启自动生成时，会按皮肤真实肢体、睁/半闭/闭眼帧、翅膀与配件自动组装主标题 3 帧坐姿眨眼立绘与选角 3 角色（含严丝合缝的自定义白色选中轮廓，自定义贴图始终优先）。仅本机生效，不打入联机皮肤包。 |
| `dialogue.json` | 增量覆写角色游戏内头顶语音字幕（支持 `replace`/`append` 模式、按语言 `locales`、按角色 `byCharacter`、字幕颜色 `textColor`、口齿/水下扭曲字符与暂停语录 `pauseQuotes`），不影响商人 NPC；可在面板“当前角色”页一键导出 `dialogue.template.json` 模板。 |
| `baseSizes.json` | 高清画布的基准尺寸表，用来换算贴图像素密度。 |

配件系统现在在正式版默认开放。在面板的 "当前角色设置" 页可以单独开关每个配件，也能直接调整 X/Y 像素偏移、旋转角和前后层级。如果配件在 `accessories.json` 里填了 `requireWornSlot`，打开槽位联动后只有穿上对应部位的游戏装备才会显示这件配件；觉得原版装备贴图挡住了皮肤，打开 "隐藏游戏装备 sprite" 就能只藏贴图、保留护甲和保暖属性。

画高清皮肤时要注意尺寸换算。游戏原版贴图一律按 `pixelsPerUnit = 8` 算世界大小，如果你把画布放大两倍去画，直接进游戏人也会大两倍。在 `baseSizes.json` 里写上对应部件的原基准像素宽高，加载时就会自动按比例放大像素密度，把体型压回正常大小。代码里预留的自动缩放逻辑没有在 `.cfg` 配置中暴露（全局缩放固定为 `1.0`），控制高清贴图尺寸统一以 `baseSizes.json` 为准。

<details>
<summary><strong>展开查看：标准皮肤包配置规范与完整示例</strong></summary>

下面给出一套可直接照抄修改的标准皮肤包结构与各 JSON 配置文件规范。所有 `.json` 均使用 **UTF-8（无 BOM）** 编码，目录与贴图名匹配不区分大小写；皮肤目录若以 `_` 或 `.` 开头会被跳过。

### 1. 标准目录结构

```text
CustomSprites/
└── MySkin/
    ├── Body/                              # 躯干、四肢、尾巴贴图（联机同步）
    │   ├── experimentUpTorso.png
    │   ├── experimentDownTorso.png
    │   ├── experimentThigh.png            # 可选 F/B 后缀区分前后侧（如 experimentThighF.png）
    │   ├── experimentCrus.png
    │   ├── experimentFoot.png
    │   ├── experimentUpArm.png
    │   ├── experimentDownArm.png
    │   ├── experimentDownArm.zones.png    # 可选：与部件同名的区块遮罩图（R 通道为 zone id）
    │   ├── experimentDownArm.zones.json   # 可选：区块灯光 / 粒子 / 序列帧配置
    │   ├── experimentHandF.png
    │   ├── experimentHandB.png
    │   └── experimentTail.png
    ├── Head/                              # 头部与表情眨眼贴图（联机同步）
    │   ├── experimentHead.png
    │   ├── experimentHeadBack.png         # 建议不画眼睛，供眼部表情层叠加与主界面眨眼组装
    │   ├── experimentEyeOpen.png
    │   ├── experimentEyeHalfClosed.png
    │   ├── experimentEyeClosed.png
    │   ├── experimentEyeHappy.png
    │   ├── experimentEyeSad.png
    │   ├── experimentEyeScared.png
    │   └── experimentEyePanic.png
    ├── Wings/                             # 背部四片翅膀贴图（联机同步，无图则不挂翅膀）
    │   ├── wingUL.png
    │   ├── wingDL.png
    │   ├── wingUR.png
    │   └── wingDR.png
    ├── Accessories/                       # 肢体饰品 / 服装贴图（联机同步）
    │   ├── scarf.png
    │   └── sleeve_up.png
    ├── Blood/                             # 自定义血液贴图（联机同步，需在设置中开启）
    │   └── BloodParticle.png
    ├── WoundView/                         # 医疗面板（H 键）剪影与终端配色（联机同步）
    │   ├── woundview.json
    │   ├── headoutline.png                # 可选：自定义纯白剪影；留空且开自动生成时由模组合图
    │   ├── headMiddle.png
    │   ├── thoraxOutline.png
    │   ├── thoraxMiddle.png
    │   └── Experiment/                    # 可选：按 Experiment / Milky / Dune 细分覆盖
    ├── Menu/                              # 主标题立绘与选角卡片（仅本机生效，不参与联机传包）
    │   ├── menu.json
    │   ├── portrait.png                   # 别名：idle.png / menu.png
    │   ├── portrait_blink1.png            # 别名：blink1.png（可选）
    │   ├── portrait_blink2.png            # 别名：blink2.png（可选）
    │   ├── outline.png                    # 别名：portrait_outline.png（可选）
    │   ├── shine.png                      # 别名：portrait_shine.png（可选）
    │   ├── select.png                     # 别名：select_inner.png / card.png
    │   ├── select_frame.png               # 别名：selectFrame.png / card_frame.png（可选）
    │   └── Milky/                         # 可选：按 Experiment / Milky / Dune 细分覆盖
    ├── baseSizes.json                     # 高清贴图基准像素尺寸表（联机同步）
    ├── wings.json                         # 翅膀偏移、旋转与前后层级（联机同步）
    ├── accessories.json                   # 配件列表与槽位联动配置（联机同步）
    ├── blood.json                         # 自定义血液颜色与粒子参数（联机同步）
    └── dialogue.json                      # 角色头顶语音字幕、字幕颜色、扭曲字符（联机同步；pauseQuotes 仅本机生效）
```

### 2. 优先级与联机边界

- **视觉资源回退链**：`自定义 PNG 贴图` > `开启对应自动生成开关` > `游戏原版贴图`。只要皮肤目录里放了自定义 PNG，就不会被自动生成覆盖。
- **医疗面板颜色优先级**：玩家在游戏内设置面板启用“自定义医疗终端颜色”时，以玩家在 RGB 调色盘里选的颜色为准（仅本机 UI 偏好，不影响队友）；未启用全局自定义时，自动读取当前被观察角色皮肤的 `WoundView/woundview.json`；都没有则保持原版绿。
- **联机按需传包范围**：`Body/`、`Head/`、`Wings/`、`Accessories/`、`Blood/`、`WoundView/`、`*.zones.*` 以及根目录下的 `baseSizes.json`、`wings.json`、`accessories.json`、`blood.json`、`woundview.json`、`dialogue.json` 会打入联机包并参与内容哈希（整包上限 **2 MB**，单文件上限 **512 KB**，支持无落盘纯内存模式）；`Menu/`、`Menu/menu.json` 与 `dialogue.template.json` 仅在本机生效，不占用联机带宽；局内编辑 `dialogue.json` 保存后会自动广播新内容哈希触发队友增量更新。
- **多语言键匹配**：所有 `locales` 字段均支持 `zh`、`zh-CN`、`en`、`en-US` 以及社区汉化包名（含 `wiki-translations` 自动归一到中文）。

### 3. 各 JSON 配置文件规范与示例

#### `baseSizes.json`（高清贴图尺寸换算）

把高清部位映射回原版像素宽高（`[宽, 高]`），必须放在 `entries` 对象下；键名可写相对路径或无后缀文件名。

```json
{
  "entries": {
    "Body/experimentUpTorso": [12, 18],
    "Body/experimentDownTorso": [12, 12],
    "Body/experimentTail": [68, 22],
    "Head/experimentHeadBack": [26, 18],
    "Head/experimentEyeOpen": [26, 12],
    "Wings/wingUL": [32, 32],
    "Wings/wingDL": [32, 32]
  }
}
```

#### `wings.json`（背部翅膀位置与角度）

配置 `wingUL`（左上翼）、`wingDL`（左下翼，挂在 `wingUL` 下级）、`wingUR`（右上翼）、`wingDR`（右下翼，挂在 `wingUR` 下级）。省略任意字段时回退到模组默认值。

```json
{
  "wingUL": { "x": -2, "y": -8, "rotation": 314.0, "zOrder": 5 },
  "wingDL": { "x": -1, "y": -12, "rotation": 0.0, "zOrder": 4 },
  "wingUR": { "x": -2, "y": -9, "rotation": 318.0, "zOrder": 5 },
  "wingDR": { "x": 0, "y": -12, "rotation": 0.0, "zOrder": 4 }
}
```

#### `accessories.json`（肢体配件与槽位联动）

顶层为数组，每项必填 `id`、`limb`、`sprite`。`limb` 可选 `Head`、`UpTorso`、`DownTorso`、`Tail`、`UpArmF`/`UpArmB`、`DownArmF`/`DownArmB`、`HandF`/`HandB`、`ThighF`/`ThighB`、`CrusF`/`CrusB`、`FootF`/`FootB`；填了 `requireWornSlot` 且设置中开启槽位联动时，仅穿戴对应原版装备槽位时显示。

```json
[
  {
    "id": "scarf_main",
    "limb": "UpTorso",
    "sprite": "scarf",
    "offX": 0,
    "offY": -2,
    "rot": 0.0,
    "z": 12,
    "enabled": true,
    "requireWornSlot": "",
    "secondaryLimbs": [
      { "limb": "UpArmF", "sprite": "sleeve_up", "offX": 0, "offY": 0, "rot": 0.0, "z": 6 }
    ]
  }
]
```

#### `blood.json`（自定义血液配色与粒子）

颜色使用 `[R, G, B]` 或 `[R, G, B, A]`（`0~255`）。需在面板“设置 -> 视觉”开启自定义血液后生效。

```json
{
  "bloodDark": [12, 90, 145, 255],
  "bloodLight": [86, 220, 255, 255],
  "particleStartColor": [110, 235, 255, 255],
  "particleEndColor": [24, 110, 175, 0],
  "randomColors": [
    [86, 220, 255, 255],
    [160, 240, 255, 255]
  ],
  "particleSize": 0.14,
  "particleLifetime": 1.2,
  "fadeCurve": "linear",
  "glow": true,
  "glowIntensity": 1.2,
  "animated": false,
  "animFrames": 4,
  "animFps": 8.0
}
```

#### `<部件名>.zones.json`（区块灯光、粒子与序列帧）

与同目录 `<部件名>.zones.png` 配对（每文件最多 16 个区块，`id` 对应遮罩图 R 通道值）。

```json
{
  "zones": [
    {
      "id": 1,
      "name": "arm_glow",
      "light": {
        "color": [86, 220, 255, 255],
        "intensity": 2.4,
        "outerRadius": 2.8,
        "innerRadius": 0.8,
        "mode": "point",
        "breathing": true,
        "breathSpeed": 2.0,
        "breathAmplitude": 0.35
      },
      "particle": {
        "rate": 6.0,
        "lifetime": 0.9,
        "startSize": 0.06,
        "startColor": [140, 232, 255, 220],
        "endColor": [140, 232, 255, 0],
        "gravity": -0.2,
        "shape": "circle",
        "shapeRadius": 0.08,
        "mode": "gravity",
        "speed": 0.3,
        "direction": 90.0,
        "spread": 180.0,
        "endSizeScale": 0.4,
        "fadeCurve": "linear"
      }
    }
  ]
}
```

#### `WoundView/woundview.json`（医疗终端配色与物种名）

放于 `WoundView/woundview.json`（也兼容皮肤根目录 `woundview.json`）。支持顶层默认配置、多语言 `locales` 与分角色 `byCharacter`（键可为 `Experiment`/`Milky`/`Dune` 或 `0`/`1`/`2`）。

```json
{
  "version": 1,
  "panelColor": "#172E40",
  "panelAccentColor": "#56DCFF",
  "panelTextColor": "#8CE8FF",
  "panelCritTextColor": "#FF4A6E",
  "coloredMuscleDamageTint": true,
  "speciesLabel": "MY-OC // CUSTOM",
  "locales": {
    "zh": { "speciesLabel": "星芒样本 // 自定义" },
    "en": { "speciesLabel": "STARLIGHT // CUSTOM" }
  },
  "byCharacter": {
    "Milky": {
      "panelColor": "#271A3D",
      "panelAccentColor": "#B37CFF",
      "panelTextColor": "#D2B4FF"
    }
  }
}
```

> 医疗面板自定义身体剪影贴图放于 `WoundView/`（如 `headoutline.png`、`headMiddle.png`、`thoraxOutline.png`、`thoraxMiddle.png`、`armOutlineL.png`/`armOutlineR.png` 等），未放置时若开启“自动生成医疗面板纯白剪影”，模组会保留原版黑白红风格并自动合成头部耳角与双臂下方舒展的后背双翼。

#### `Menu/menu.json`（主界面立绘与选角档案）

放于 `Menu/menu.json`。所有数值偏移单位为 UI 像素，留空则沿用原版位置与文案；`byCharacter` 与 `locales` 覆盖优先级为 `byCharacter > locales > 顶层`。

```json
{
  "version": 1,
  "hideOriginalOutline": true,
  "hideOriginalShine": true,
  "hideOriginalSelectFrame": true,
  "preserveAspect": true,
  "selectPreserveAspect": true,
  "pointFilter": true,
  "portraitOffsetX": 0,
  "portraitOffsetY": 0,
  "portraitScale": 1.0,
  "selectOffsetX": 0,
  "selectOffsetY": 0,
  "selectScale": 1.0,
  "titleOffsetX": 0,
  "titleOffsetY": 0,
  "selectName": "[OC-01] \"MySkin\"",
  "selectDesc": "Custom survivor bio displayed on the character select screen.",
  "selectQuirks": "[Wings] - Auto-assembled 6 poses across title and select screens.",
  "locales": {
    "zh": {
      "selectName": "[OC-01] \"自定义角色\"",
      "selectDesc": "选角界面左下角显示的角色档案简介。",
      "selectQuirks": "【专属特性】- 支持主界面 3 帧眨眼立绘与自定义语音字幕。"
    }
  },
  "byCharacter": {
    "Dune": {
      "portraitOffsetX": 20,
      "selectScale": 1.05
    }
  }
}
```

#### `dialogue.json`（局内语音字幕与暂停语录）

放于皮肤根目录 `dialogue.json`。`mode` 可选 `"replace"`（替换对应 key 原版台词，默认）或 `"append"`（追加到原版池中随机抽取）。未写入的 key 自动沿用游戏原版台词，商人 NPC 的对话不会受到影响。推荐先在游戏内“当前角色”页点击**导出台词模板**生成 `dialogue.template.json`，再挑需要的 key 改写。

```json
{
  "version": 1,
  "mode": "replace",
  "textColor": "#8CE8FF",
  "fullMouthChars": "唔呜嗯哼",
  "underwaterChars": "咕噜噗啵",
  "lines": {
    "eatGood": ["Tasty!"],
    "hungry": ["Need food soon..."]
  },
  "locales": {
    "zh": {
      "eatGood": ["这口真香！", "味道意外地不错。"],
      "hungry": ["肚子开始抗议了……"]
    }
  },
  "byCharacter": {
    "Milky": {
      "mode": "append",
      "locales": {
        "zh": {
          "hungry": ["能再找点零食垫垫吗？"]
        }
      }
    }
  },
  "pauseQuotes": {
    "normal": ["Take a breather before heading deeper."]
  },
  "pauseQuotesLocales": {
    "zh": {
      "normal": ["先歇口气，再继续往下走吧。"]
    }
  }
}
```

</details>

## 多角色贴图命名

游戏里有 Experiment、Milky、Dune 三个角色，骨骼节点相同但原图命名和身材比例不一样。模组替换每个部位时按三步往下找：

1. 先找当前角色的原生贴图名，比如 Experiment 找 `experimentUpTorso.png`，Milky 找 `milkytorso.png`，Dune 找 `duneUpTorso.png`。
2. 没找到就查通用部位名，比如 `UpTorso.png`、`Head.png`、`Tail.png`。
3. 还是没有，就去同一皮肤目录里借另外两个角色同部位的图顶上。

原版贴图默认朝左；如果角色左右转身需要不对称图案，多放一张带 `R_` 前缀的图（例如 `R_experimentUpTorso.png`），朝右时会自动换上。四肢需要区分前景侧和背景侧时，在名字末尾加 `F` 或 `B` 后缀即可。

第 3 步跨角色借图只是保底，免得单角色皮肤切到 Milky 或 Dune 时全身退回原版。不过 Milky 躯干宽扁、Dune 整体大一圈，三个角色的头型长宽比也差很多，硬借别的体型贴图会明显变形。想一套皮肤通吃三个角色，最好在同一个皮肤目录里把三套命名的图都画齐。完整的节点名与原图尺寸表见 [docs/character-mapping.md](docs/character-mapping.md)。

## 联机同步与按需传包

联机部分通过反射对接 `Casualties: Together`，同时可选绑定新版 `Together.Api` 与 `Together.ModHooks` 扩展事件，也能无缝回退兼容存量 5.5.x 版本；角色在大厅选人、局内死亡重生或同 `netId` 换物种重建躯体后都会自动恢复对应的皮肤、翅膀、配件与尾巴参数。面板里有两档同步策略："进入游戏一键同步" 会在进图拿到角色后，把当前皮肤连同存好的配件微调、尾巴参数一起广播出去；"仅被动响应改动" 进图只报皮肤名，等你手动改了配件或松开尾巴滑块时才发增量包。这个选项只管你自己什么时候往外发，别人发来的同步消息照常接收。每个人的配件微调与尾巴形变参数都只作用于角色自身，远端玩家的参数独立存在运行期内存中，既不会影响你自己的角色表现，也不会改动你本地的 `.cfg` 配置文件。如果想录屏或排查穿模，面板里还有两个独立的原版外观开关，可以只让自己显示原版，或者只把其他人都看成原版。

按需拉取缺失皮肤包现默认开启（可在面板的多人同步设置里开关）。房间里有人穿了你本地没有的皮肤时，模组会自动向对方或房主请求传输：16 KB 以内的小皮肤包单包直发；超过 16 KB 的高清大图、多帧动画或含 `WoundView/` 全套立绘的皮肤包自动按 16 KB 分片传输并做 CRC32 校验重组（同时适配 Steam 通道与 LiteNetLib 直连窗口），整包体积上限 2 MB，单文件上限 512 KB。就算房主关掉了自己的皮肤包同步或本地已有同名皮肤，服务端也会照常校验并把皮肤包中继给房间里需要的客机；未装本模组或没穿皮肤的远端玩家也会自动剥离联机母版预制体可能残留的贴图，保持原版外观。拉下来的皮肤包默认只留在内存和当次会话缓存目录 `BepInEx/cache/SkinSync_SyncCache/`（下次启动游戏自动清空），只有发送方勾选 "允许对方永久保存我发送的皮肤包" 且接收方也勾选 "拉取到的皮肤包写入 plugins/CustomSprites/"，才会真正存进你的 `CustomSprites` 目录。

## 链接与致谢

- 模组仓库：https://github.com/Bytechey/SkinSync
- 演示视频：https://www.bilibili.com/video/BV1p1GJ64EAG
- 代码审查与修改说明：[docs/audit-and-changes.md](docs/audit-and-changes.md)

开发人员：[Bytechey](https://github.com/Bytechey)、[huanxin886](https://github.com/huanxin886)

联机测试：Cross、Meteor、Rdby
