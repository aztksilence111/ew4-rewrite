# APK 包内修改：从这里开始

用 APK 编辑器打开 R 版 APK，直接修改包内文件，保存后签名安装。第一次修改，先按[入门教程](manual/docs/README.md)把一位将领的炮兵能力改成六星。

熟悉原版 XML 时，用[原版文件与 JSON 对应表](manual/docs/CONFIG_REFERENCE.md#原版文件与-r-版文件对应表)找到文件。例如 def_commander.xml 对应 legacy/commanders.json，def_army.xml 对应 legacy/units.json 和 unit-variants.json。

## 文件在哪里

本目录在 APK 中是 `assets/rewrite/`。将领、兵种等基础 JSON 在 `assets/data/`，原 XML 和剧本在 `assets/original/`，图片和显示配置在 `assets/www/content/`。JSON 内的资源引用按示例填写 `rewrite/...`、`client/...` 等路径。

## 怎样使用下面的配置

1. 按要改的功能找到一行，打开同名 `.md` 查看格式和 APK 路径。
2. 直接编辑包内 JSON，保留其他记录与已有配置。
3. 保存 APK、签名、安装，重新进入游戏检查；剧本和开局规则用新开局检查。

`extension.json` 已登记扩展入口。保留 `emptyTemplates:true` 时，`{}` 和 `[]` 表示沿用原规则；启用功能时按说明填写完整对象或数组。

## 按功能查配置

| 接口 | 配置 | 说明 |
| --- | --- | --- |
| 自定义技能（含原版效果组合、战术与指令） | [definitions/skills.json](definitions/skills.json) | [.md](definitions/skills.md) |
| 兵种特性 | [definitions/traits.json](definitions/traits.json) | [.md](definitions/traits.md) |
| 持续状态 | [definitions/statuses.json](definitions/statuses.json) | [.md](definitions/statuses.md) |
| 兵种技能与特性绑定 | [definitions/unit-bindings.json](definitions/unit-bindings.json) | [.md](definitions/unit-bindings.md) |
| 将领技能绑定 | [definitions/commander-bindings.json](definitions/commander-bindings.json) | [.md](definitions/commander-bindings.md) |
| 装备与消耗品技能绑定 | [definitions/item-bindings.json](definitions/item-bindings.json) | [.md](definitions/item-bindings.md) |
| 装备完整属性与Lua技能引用 | [EquipmentSettings.json](EquipmentSettings.json) | [.md](EquipmentSettings.md) |
| 将领技能名称与原数值 | [SkillSettings.json](SkillSettings.json) | [.md](SkillSettings.md) |
| 原版技能统一数值 | [definitions/legacy-skill-parameters.json](definitions/legacy-skill-parameters.json) | [.md](definitions/legacy-skill-parameters.md) |
| 战役与征服胜负条件 | [definitions/victory-rules.json](definitions/victory-rules.json) | [.md](definitions/victory-rules.md) |
| 技能界面排列 | [presentation/skill-layout.json](presentation/skill-layout.json) | [.md](presentation/skill-layout.md) |
| 剧本事件（含势力、部队、对话、外交与控制切换） | [events.json](events.json) | [.md](events.md) |
| 结算界面 | [victory-screen.json](victory-screen.json) | [.md](victory-screen.md) |
| 将领喊话 | [commander-dialogues.json](commander-dialogues.json) | [.md](commander-dialogues.md) |
| 上将派遣名额 | [deployment-limits.json](deployment-limits.json) | [.md](deployment-limits.md) |
| 账户、商品、任务、成就与奖励 | [metagame.json](metagame.json) | [.md](metagame.md) |
| 战役说明界面 | [stage-intro.json](stage-intro.json) | [.md](stage-intro.md) |
| 编制显示数量 | [formation-counts.json](formation-counts.json) | [.md](formation-counts.md) |
| 战役显示与隐藏 | [campaign-visibility.json](campaign-visibility.json) | [.md](campaign-visibility.md) |
| 山地、海洋与地图地理 | [geography.json](geography.json) | [.md](geography.md) |
| 暂停目标界面 | [pause-objectives.json](pause-objectives.json) | [.md](pause-objectives.md) |
| 阵营地图颜色 | [map-colors.json](map-colors.json) | [.md](map-colors.md) |
| AI设定界面 | [ai-control.json](ai-control.json) | [.md](ai-control.md) |
| 剧情场景与事件树 | [story/catalog.json](story/catalog.json) | [.md](story/catalog.md) |
| 指挥部布局与按钮 | [headquarters.json](headquarters.json) | [.md](headquarters.md) |
| 空地分层 | [unit-layers.json](unit-layers.json) | [.md](unit-layers.md) |
| 自定义建造 | [construction.json](construction.json) | [.md](construction.md) |
| 剧本建筑经济 | [economy.json](economy.json) | [.md](economy.md) |
| 将领能力栏与高星显示 | [commander-abilities.json](commander-abilities.json) | [.md](commander-abilities.md) |
| 独立兵种招募 | [unit-recruitment.json](unit-recruitment.json) | [.md](unit-recruitment.md) |
| 部队协防命令 | [ai-orders.json](ai-orders.json) | [.md](ai-orders.md) |
| 多主副兵种属性 | [unit-types.json](unit-types.json) | [.md](unit-types.md) |
| 部队容量（固定路径） | [army-capacity.json](army-capacity.json) | [.md](army-capacity.md) |
| 外交与索取（固定路径） | [diplomacy.json](diplomacy.json) | [.md](diplomacy.md) |
| 将领皮肤与面板（固定路径） | [commander-skins.json](commander-skins.json) | [.md](commander-skins.md) |
| 通用界面样式（固定路径） | [ui-presentation.json](ui-presentation.json) | [.md](ui-presentation.md) |

其他已支持的资源接口直接在既有文件中编辑，不往 extension.json 注册：

| 资源 | 说明 |
| --- | --- |
| assets/data/*.json：将领、兵种、装备、建筑、招募与成长 | [基础表](manual/docs/porting/SPLIT_CATALOG.md) |
| assets/www/content/manifest.json：侧栏、地图文字、布局、图集 | [配置索引](manual/docs/CONFIG_REFERENCE.md) |
| assets/www/content/unit-visuals.json：国家兵模与动画 | [兵模](manual/docs/porting/UNIT_VISUALS.md) |
| assets/www/content/countries.json：国家与资源 | [国家](manual/docs/porting/GLOBAL_COUNTRIES.md) |
| assets/www/content/effects.json、音乐、音效与贴图 | [配置索引](manual/docs/CONFIG_REFERENCE.md) |
| assets/original/*.btl：地图、部署、辖区及嵌入胜负 | [辖区](manual/docs/porting/BTL_JURISDICTIONS.md) · [战役](manual/docs/porting/SCENARIO_ARMIES.md) |
| assets/rewrite/scripts/*.lua：扩展脚本 | [脚本说明](scripts/README.md) |

Markdown 用来查说明，JSON、Lua 和素材文件用于修改内容。修改后保存 APK、签名安装，重新启动时读取配置。
