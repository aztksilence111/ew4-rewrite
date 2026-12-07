# 附录：把旧版作品导入 R 版

本篇保留导入已有作品和电脑端工具的用法。直接修改 R 版 APK 时，按[包内修改教程](../README.md)操作：修改包内文件，保存后签名安装。

需要从旧版 APK 迁入整套资源时，再使用下文的导入和转换流程。熟悉原版 XML 的作者，可先查[文件对应表](../CONFIG_REFERENCE.md#原版文件与-r-版文件对应表)。

先备份原文件，再转换、调整界面、核对规则，最后按清单检查。每完成一步保存一份工作副本。

## 先找到需要的接口

| 要移植的内容 | 使用方式 |
| --- | --- |
| APK、资源 ZIP、`.ew4mod` | 在电脑或 Android 的 Mod 页面导入，校验完成后启用 |
| 多个作品 | 安装多个包，同时启用一个；每个作品使用稳定且独立的 Mod ID |
| 贴图与界面 | 转换原图集和布局，使用 [UI 配置](UI_PRESENTATION.md)调整既有控件；指挥部使用[完整页面配置](HEADQUARTERS_LAYOUT.md) |
| 文字 | 修改文本来源和显示配置，字体使用 R 版内置 WOFF2 |
| 兵种与技能 | [独立兵种](INDEPENDENT_UNITS.md)、[多兵种属性](UNIT_TYPES.md)、[技能与 Lua](RULE_EXTENSIONS.md)、[预设技能](SKILL_PRESETS.md) |
| 胜负、角色和剧情 | [控制切换](SCENARIO_CONTROL.md)、[剧情事件](SCENARIO_EVENTS.md)、[结算界面](VICTORY_MODDING.md) |
| 势力响应和创建 | [势力事件](SCENARIO_FACTIONS.md)，配合部队与领土交接 |
| 手工辖区 | BTL 内的 [JURI 扩展](BTL_JURISDICTIONS.md)，缺省时自动划分 |
| 旧进度 | 保持作品 ID，按[进度继承](SAVE_PROGRESS.md)恢复或迁入 |

技能定义、绑定和脚本通过包内 `rewrite/extension.json` 注册。具体文件见[配置索引](../CONFIG_REFERENCE.md)与[可打包示例](../../examples/rule-extension/README.md)。

兵种可以走 API 3 的 [unitTypes](UNIT_TYPES.md)：支持多个主兵种、多个副兵种、独立将领星级与克制合并函数，原物理模板默认保留。

## 1. 备份并列出改动

保留原 APK、资源、作者源文件及原版对照，不编辑已安装哈希目录。记录名称、稳定 ID、版本和源文件 SHA256；不同作品不要复用 ID。

至少记录下面四类差异，后面每一步都对照这份清单：

- **视觉**：主菜单、战役/征服背景、按钮、头像、旗帜、兵种、特效。
- **布局与交互**：位置、尺寸、点击范围、新页面、分页、弹窗、遮挡、动画、返回路径。
- **内容**：章节、剧本、地图、国家、将领和文字。
- **规则**：技能、爵位、兵种行为、招募和经济，以及只在 SO/DEX 中修改的内容。

原包在 SO／DEX 中新增的玩法，需要先整理触发条件、数值和结算顺序，再用 R 版规则接口移植。已有对照战局或作者说明时，把它们与资源一起保存，便于检查效果。

## 2. 准备输入并离线转换

电脑和手机都能直接选 APK，不必先安装原 Mod。资源 ZIP 里的文件放在根目录或统一的 `assets/` 下，保持原相对路径。完整 APK 中被引用的 BTL/地图必须存在，不能假设自定义地图能从原版补齐。

底图由 Mod 自己定义，不要求使用内置的东亚、日本或神罗地图。导入完整旧 APK，或带 `def_map.xml` 的旧资源包时，如果包内没有 `rewrite/extension.json`，转换器会生成空扩展入口，避免误继承内置地图的禁行地形等配置。包内显式提供的扩展入口优先保留；只改文字、音乐、贴图而不提供地图定义的覆盖包，继续继承内置配置。

电脑 CLI 示例（在工具包根目录运行）：

```powershell
.\Ew4.ModTool.exe import "D:\mods\history.apk" --id=history-mod --name="历史改版"
.\Ew4.ModTool.exe list
.\Ew4.ModTool.exe verify "D:\ew4-mod-kit\mods\<list中的key>"
.\Ew4.ModTool.exe export <list中的key> "D:\mods\history-mod-1.0.ew4mod"
```

- 尖括号是待替换参数，不要原样输入；输出文件必须不存在。
- CLI 的安装/存档目录独立于游戏，要在目标客户端导入导出文件后才能启用。
- 转换失败不会替换当前启用的包。
- 已转换资源修改后重新 pack/import，不手改清单哈希。

`.ew4mod` 是标准接入格式。面向玩家发行前，要在目标 Windows Web 和 Android 安装上验证：选包、首次及重复导入、启用、冷重启、剧本开局和旧档重载。发布说明列出已验的 R 版本、设备和耗时。遇到清单格式、基础资源或规则指纹变更，先在作者工具里重封并验证规则及旧档。大包还没完成导入验收时，可以从已验证的 R 版本构建内置内容的同源独立包。

## 3. 按整个界面移植 UI

先转换 Mod 配套的视觉和布局，再逐页核对控件与操作。既有界面使用声明式换肤，指挥部和结算页面有各自的布局与按钮接口。

### 3.1 各类界面能恢复到什么程度

| 修改目标 | 原输入或转换产物 | 函数入口与边界 |
| --- | --- | --- |
| 主菜单背景/标题 | `layout-568h.xml` 及引用纹理；`manifest.layouts.form_mainmenu` | `LegacyModImporter.ConvertMenuAssets`、`MenuArt.prepare` 按 bg1/bg2 裁切、旋转、缩放；标题引用独立读取 |
| 战役/征服选择背景 | `form_selcampaign`、`form_selconquest` 的 back/tx/ty/tw/th | `ConvertMenuAssets`、`MenuArt.prepare/apply`；两页和战略预览可能用不同纹理 |
| 纹理映射 | `client/manifest.json.menuTextures` 的 file/ratio | `MenuArt.texture`；HD 比例须与布局裁切匹配 |
| 大章按钮 | `layouts.form_selcampaign.children`，如 `btn_selcamp_<章节ID>` | `Menus.open/previewChapter` 读取对应布置；新交互不会因为写进 children 就自动生效 |
| 招募/商店/指挥部/返回 | 配套布局、`client/ui/` 及 `client/images/` | `menus.js`、`app.js`、`index.html` 仍有具体控件和事件绑定；大改需客户端适配 |
| 动作/音效 | `client/animations/`、`effects.json`、`sounds/` | `Effects.motion/timeline`、`app.playCombat` 等；文件存在不等于已绑定触发 |
| 点击范围 | 原控件区域和遮挡关系 | 对照实际 DOM 事件与定位，不能只移动图片、留下旧点击区 |

`manifest.json` 是完整替换，不做局部 JSON 合并。改源图集后重新导入，生成配套坐标、裁剪图和引用。核对 HD/SD、透明边距、锚点、旋转和图层顺序；只改 images 可能仍读到旧 ui 裁剪图。

主菜单和选择页背景优先按原布局引用的完整纹理生成。换背景时一起核对布局引用、裁切坐标、高清比例和实际生成图；既有页面的显式贴图覆盖见[UI 配置](UI_PRESENTATION.md)。

### 3.2 大改界面的操作顺序

1. 逐页记录原截图、控件、执行命令、点击区、入场/退出动画和返回目标。
2. 先转换资源，列出已恢复、显示偏差、点击偏差、行为缺失；能打开首页不算完成。
3. 已接入字段改源资源后重导入；没被读取的属性要么接入布局解释，要么做专用适配器，不虚构配置开关。
4. 新业务操作先实现后端规则与命令，再绑定控件。UI 不能直接决定伤害、资源或胜负。
5. 画面和操作一起验收；图片正确但点不动，仍属于未完成移植。

界面换肤使用资源和声明式配置；按钮行为选择文档列出的命令。新增业务操作时，先实现对应规则，再把命令接到控件。

## 4. 文本与字库样式分开处理

文本取自 `stringtable_cn.ini`、`def_areaname.xml`、将领定义等，城市中英对应在 `frontend/city-names.json`。FNT/PNG 字形、颜色、描边、advance 和行高不再决定 UI 文字。

`original-ui.js` 的 `TextRenderer.prepare/layout/element` 使用六份内置 WOFF2（Noto Serif SC、Jigmo、Unifont）及固定字号角色，不使用系统字体；`coverage.json` 记录实际覆盖范围，详见 `data/client/fonts/README.md`。城市名为白填充黑描边。

- 历史的 `manifest.fonts`、旧 `ui.labels` 不是现行样式配置。
- 改 `preserveColor` 或重画位图字库，不会修复现行描边。
- 标题 logo 等文字美术仍属于图片。

中英文分别测试，自创地名在译名表中补充中文。字体清单和许可见[字体说明](../../data/client/fonts/README.md)。

## 5. 剧本、将领与规则一起核对

| 修改目标 | 当前入口 | 生效与验证 |
| --- | --- | --- |
| 将领属性/四技能 | `def_commander.xml`；`LegacyCatalogConverter.Convert`、`Ew4Commander.Resolve` | 改原 XML 后重导入；只改描述/图标不改变效果 |
| 兵种属性/费用 | `def_army.xml`、`def_card.xml`；`LegacyCombatCatalog`、`LegacyRecruitmentCatalog` | 核对显示 stats 和后端 catalog，在新局招募/攻击 |
| 战役/征服 | BTL、`def_battleline.xml`、`def_battlelist.xml`、地图及配套数据 | 核对清单、入口、国家选择和全部目标剧本 |
| 征服分页 | `frontend/conquest-pages.json` | 配置槽位并登记剧本；空框不代表已有新剧本 |
| 辖区 | BTL 的 JURI 扩展；`LegacyBattleExtensions`、`TerritorialJurisdictions.FromAssignments/Create` | 显式记录优先、无记录才自动生成；制作与协议见[手工辖区指南](BTL_JURISDICTIONS.md) |
| 新原生行为 | `Ew4Combat`、`WorldBattle` 及相应玩法模块 | 实现语义、测试并发布支持版本；单改 XML 不会生成未知效果 |

增加爵位要配套生命、治疗、商业、经验和培养规则。精确的 `strength=-999` 已按确认含义映射为一次性武器，不代表任意负生命值都支持。逐包状态见[兼容报告](../COMPATIBILITY.md)。

### 将领能力不限五星

旧包可在 `def_commander.xml` 修改 `infantry`、`cavalry`、`artillery`、`warship`、`fort`、`business`、`movement`；拆分包对应 `legacy/commanders.json` 的同名字段。值为非负整数，`warship`/`business` 在运行时分别映射为 `naval`/`commerce`。导入、账户和战局存档保留实际数值；详情页五星以内用原星图，超过五星显示星图与数量。`star` 是招募评级，不是这些能力的上限。

商业道具交易按每星 4% 延续：

- 购买价 = `原价 - floor(原价 × min(100, 商业星级 × 4) / 100)`，最低 0。
- 卖出价 = `floor(原价 × (60 + 商业星级 × 4) / 100)`，不在五星或原价处截断。
- 例：原价 100、六星时买入 76、卖出 84。
- 独立的资源兑换公式仍在五星达到最高优惠。
- 自定义核心规则可显式设置 `ItemTradingRules.MaximumCommerceLevel`，默认不设上限。

## 6. 多 Mod、原版与账户隔离

当前支持多包安装、同时启用一个。新源码的原版及其本地修改沿用存档根目录；Mod 在 `mods/<id>/progress/` 保存账户和战局，同一 ID 的兼容更新共用进度。不同作品必须用不同 ID；安装 key、内容指纹和进度身份分别管理。需要独立试玩修改版时，用不同 ID 并在导入存档时显式复制进度。

旧指纹目录保留，唯一兼容来源可自动复制继承；多份来源在存档管理中选择。游戏设定提供存档 ZIP 导入和导出，可以按原位置恢复、迁入当前版本，或只迁账户。CLI 的 `export` 用于导出 Mod 内容。具体操作和目录位置见[进度继承](SAVE_PROGRESS.md)。

`ModStore.ReadFrom` 只从当前包覆盖或内置资源读取，不借其他已安装 Mod；原版只读内置。`FrontendResources.Frontend/ReadContent` 提供原版/每包不同的版本 URL，带版本的旧资源请求仍读取所属包。

切换前保存当前战局；切换后核对启用包名称、资源和账户。不同包使用各自的版本化资源地址。

## 7. 发布前验收并记录边界

使用测试档案，记录客户端/工具版本、Mod ID/版本/源 hash、转换警告、测试范围和已知缺失行为，然后按顺序做：

1. 主菜单、章节、选国、指挥部、商店、招募逐页对比原包。
2. 点击可见控件的中心与边缘，确认没有旧点击区、遮挡、失效返回或空按钮。
3. 检查弹窗、滑入、按钮状态和动画，电脑/手机目标分辨率分别测试。
4. 验证本包修改的将领/技能、攻击反击、费用、回合、一次性单位等实际行为。
5. 每类目标剧本开局并保存，退出重启后加载，确认辖区、事件和随机状态恢复。
6. 原版 → Mod A → Mod B → 原版往返，核对背景/图集/音效/布局及账户/装备/货币/存档归属，使用差异明显的数据。
7. 测试缺失引用、切换失败、重复 ID 和旧版本存档；记录阻塞，不隐藏错误或删除数据。

导入成功只证明执行过的格式/引用/开局校验，不证明 UI 完整还原、长期 AI 正确或所有原生扩展已实现。自动化要用独立实例和档案，不覆盖用户进度。源码位置见[函数索引](../SOURCE_INDEX.md)，异常排查见[排错表](../TROUBLESHOOTING.md)。

## 附 A：接口索引

- 将领皮肤：玩家上传头像、局内小头像同步、任务/成就解锁及指挥部皮肤切换，见[将领皮肤](COMMANDER_SKINS.md)和[最小示例](../../examples/commander-skins/README.md)。
- 将领指令：0.2.43 的可选将领指令、AI 与存档支持、将领奖励资格，见[将领指令](COMMAND_ORDERS.md)。
- 剧本 AI 区域协防：0.2.42 的 [AI 协防命令](AI_DEFEND_ORDERS.md)；阶段目标、增援红圈及剧情配置分别见[暂停目标](PAUSE_OBJECTIVES.md)、[军队事件](SCENARIO_ARMIES.md)和[剧情呈现](STORY_PRESENTATION.md)。
- 通用 UI 换肤：既有控件贴图、位置与六套设备布局差量导入，见[通用 UI 换肤](UI_PRESENTATION.md)及[最小源码](../../examples/ui-skin/README.md)。
- 战果来源：军事夺地与阵亡时所属的可选记录，见[战果来源接口](SCENARIO_BATTLE_FACTS.md)，可与[暂停目标](PAUSE_OBJECTIVES.md)组合显示当前控制，不把政治转属冒作战果。
- 将领能力栏：新增能力、初值、图标、教学及兵种星级绑定，见[自定义能力接口](COMMANDER_ABILITIES.md)与[最小示例](../../examples/commander-abilities/README.md)。
- 被动光环：周围友军光环、最大生命/射程/免粮/地形移动、士气和战斗距离/地形/城市条件，见[技能接口 API 3](RULE_EXTENSIONS.md)及[最小示例](../../examples/passive-auras/README.md)。
- 外交：征服中的核心地区、有向势力组合修正、首都一次性国库缴获、保护名单及 UI 覆盖，见[外交接口](DIPLOMACY.md)。只对征服生效，敌对及中立资源隐藏，农田不计核心；事件创建势力支持独立初始国库和首都。
- AI 减伤：步兵默认基础陆地消耗及按剧本国家调整 AI 隐藏回避减伤，见[AI 减伤参数](AI_DEFENSE.md)。默认保留原版数值，Mod 可覆盖 BTL 中的国家参数。
- 部队容量：势力总部队上限的基础额度、逐势力覆盖和建筑等级容量表，见[部队容量配置](ARMY_CAPACITY.md)，玩家与 AI 共用，支持旧档载入。
- 玩家 AI 设定：文字确认键、右栏、兵牌、箭头及连线的呈现配置，见[AI 设定接口](AI_CONTROL.md)与[最小配置源码](../../examples/ai-control/README.md)。
- 地理文字：可按单字或字母沿地形曲线排列，见[曲线地理文字](MAP_TEXT_PATHS.md)。
- 文件拆分：将领、技能文字、兵种、装备、建筑及成长等可直接编辑独立 JSON，见[文件与字段](SPLIT_CATALOG.md)。旧 APK/XML 导入会生成同一组文件。
- 独立兵种：新增独立 ID 的兵种、单独招募报价、兵模分组和开局部署，见[独立兵种接口](INDEPENDENT_UNITS.md)及[最小示例](../../examples/independent-units/README.md)。
- 局外配置：商店、刷新次数恢复条件、初始资源，以及战役说明窗口 UI 和任务目标的入口，见[局外配置与战役说明](METAGAME_AND_BRIEFING.md)。
- 国家兵模：可独立编辑 `client/unit-visuals.json`，支持新增势力复用、逐兵种覆盖和自定义动作定义；国旗、战斗属性及回合顺序见[国家兵模接口](UNIT_VISUALS.md)。
- 全局国家表：独立于所有剧本的 `client/countries.json`，长 ID、中文 ID、原版短引用兼容及 BTL 内嵌 CNTR 扩展的导出/写入/移除，见[全局国家表](GLOBAL_COUNTRIES.md)。
- 通用地理：禁行雪山与禁航海洋使用 API 3 [通用地理接口](GEOGRAPHY.md)，附模板命令和双地图示例。
- 技能参数：只调原版技能平衡时，用 `legacySkillParameters` 引用[JSON 参数模板](../../examples/legacy-skill-parameters/README.md)，可调 29 种技能的 36 个数值，无须重写技能或 Lua；该字段需要包含本次增补的引擎版本，省略则继续用旧规则。
- 技能组合：用多个原版类型组成新技能并逐项调参，使用 API 3 的 [nativeEffects](NATIVE_SKILL_COMPOSITION.md) 和[最小示例](../../examples/native-skill-composition/README.md)。
- 物品/装备：复用技能 JSON 和外置 Lua，可授予装备技能或替换消耗品使用效果，见[物品效果接口](ITEM_EFFECTS.md)及[可打包示例](../../examples/item-effects/README.md)。
- 按文件和函数找入口：读[原包入库与 rewrite 入口对照表](ENTRYPOINTS.md)，其中列出原资源、转换产物、转换函数、运行函数，以及已核实的原 SO 函数地址和反编译证据；原版函数与 rewrite 不强求一对一。

## 附 B：用外置代码制作新技能（API 2）

R 1.0.2 内置通用技能后端，作者可以用包内 JSON 和 Lua 组合新技能。技能通过定义和绑定加载，按实际使用的字段声明 API 版本。

操作步骤：

1. 在作者覆盖包根创建 `rewrite/extension.json`，保留 `schema:1`，填写 `apiVersion:2`。
2. `skills` 指向技能数组，`statuses` 指向持续状态数组，`unitBindings`/`commanderBindings` 绑定兵种/将领完整 ID，`scripts` 登记外置 Lua。
3. 在效果中选择通用 `operation`，用 `script/function` 计算数值。Lua 返回数值或 `{value=数值,state={计数=整数}}`；后端统一校验、执行和保存，不能通过修改 Lua 快照直接改变世界。
4. 修改后重新 pack、verify、import、启用并开新局。先验费用、目标、冷却、保存重载，再验死亡/外交/回合结算。

| 制作目标 | 技能定义的关键字段 |
| --- | --- |
| 召唤部队 | `target:"cell"`；效果 `operation:"summon", profile:"完整兵种ID", value:1` |
| 传送自身 | `target:"cell"`；效果 `operation:"teleport"`；仅友方/无主合法落点，不占领领土 |
| 范围伤害/治疗 | 效果 `scope:"area", radius:1, relation:"enemy"` 或 `"ally"`，操作为 `damage/heal` |
| 中毒、鼓舞等状态 | 效果 `operation:"apply_status", status:"my.status", duration:3, value:1`；状态自身声明回合和战斗效果 |
| 清除指定状态 | 效果 `operation:"remove_status", status:"my.status"` |
| 恢复/扣减当前移动力 | 效果 `operation:"movement", value:3` 或负数；不重置行动标记 |
| 修改移动上限 | 被动技能或状态内 `event:"movement.modify", operation:"movement_add", value:3`；可为负数 |
| 限时减伤 | 状态内 `event:"combat.modify_incoming_damage", operation:"damage_multiplier", value:0.8` |

`range` 是施法距离，`radius` 是效果范围，单位都是六角格。状态时长按受影响单位所属方的回合结束递减；同名状态按 `refresh/replace/stack` 处理。范围效果只扣一次费用、记录一次冷却，单目标计算失败则整次动作不提交。玩家和 AI 单位都使用被动与状态规则；AI 尚不主动选择自定义主动技能。

可直接使用[六技能完整示例](../../examples/common-skills/README.md)，其中包含召唤、传送、范围炮击、群体急行军、叠层中毒和解毒。所有字段、Lua 上下文及规则边界见[完整技能接口](RULE_EXTENSIONS.md)的"API 2 通用技能"。

## 附 C：性能验收

R 版统一维护地图渲染与缓存、输入反馈、资源加载和规则运行。Mod 通过文档化接口提供剧本、规则扩展、资源和配置。独立 APK 应记录所用的 R 版提交、Mod 版本和构建配置，以便回溯继承的修复。通用性能修复在 R 版复测后由各 Mod 随宿主升级继承。设备兼容差异集中在宿主，记录触发条件、运行分支和适用设备。

移植或更新宿主时做两组对照：

1. **平台回归**：同一设备上用 R 默认内容，对比上一稳定宿主和候选宿主。
2. **打包对照**：同一份 Mod、同一开局、相同操作，对比装载该 Mod 的 R 版和独立包，定位打包或运行路径差异。

性能敏感的改动要在 Windows Web 和 Android 上分别记录实际渲染路径。用普通剧本和高负载剧本覆盖冷启动、首次进入地图、冷暖缓存下的缩放与拖动，以及点选、移动和撤销。Android 模拟器结果和手机实测分别记录。

记录缩放帧间隔 P95 和最长帧、输入到首次反馈的时间，以及规则请求耗时。用同一条镜头轨迹区分空缓存、已预热和首次切换为远景徽标，记录实际格数、归属格数、势力数、可见部队数、GPU 和纹理上限。复测包含真实 Mod 开局和密集部队夹具。

如果同一 Mod 只在独立包退化，先核对前端与兼容脚本、渲染分流和资源加载；如果它在同一 R 宿主上也触发瓶颈，检查图集尺寸、地图规模、事件量与脚本负载，再判断该改 Mod 内容还是补宿主的通用能力。验收同时确认地形与归属刷新正确、规则确认前位置保持、移动后续选及撤销正常。

### 接入和发布路径

独立包使用 R 的共享地形路径。封包校验会运行 APK 内兼容脚本的桌面、触屏与 Android 桥用例。`python tools/check_android_frontend_package.py <APK> --map-route-only` 可从发行包单独运行路径检查，需要 Node.js。Windows 候选用 `node tools/verify_map_cache_route.cjs <运行目录>/wwwroot/compat`。设备纹理上限由实际能力决定，兼容分支在 R 验收后随宿主继承。

1. **标准接入**：从稳定 R 版本和 API 清单出发，把旧包转换成可编辑的资源、配置和规则扩展。先验证普通剧本，再挑地图最大、图集最高或脚本最密集的剧本。经官方 Seal 和 Validate 封包，在原生 R 安装中完成导入、启用、开局、读档和回归。`.ew4mod` 是标准交付物。
2. **补平台接口**：现有接口不足时，先归纳可复用的能力，在 R 新增默认关闭或保持旧行为的配置，并验证默认内容和至少一个实际使用该能力的 Mod。作者再通过配置接入。渲染性能和设备兼容修复放在宿主统一维护。
3. **独立发行**：需要独立安装时，从通过验收的 R 宿主构建。构建配置负责内置同一封包、应用身份与品牌。构建记录保留宿主提交和源码状态、封包摘要、逻辑版本和签名身份。用同一设备上的 R 导入版和独立包比较，通过后再更新正式发行。缓存路径、资源索引协议或存档身份有差异时，把差异列入专项验收。

《颓垣饿鸠》曾按触屏或 Android 桥接选择瓦片地形缓存。2026-11-19 的同图对照显示，瓦片在空缓存和缩放跨档时集中重绘。两端源码已恢复共用 R 的 WebGL 地形缓存层，并合入纹理上限兼容。云南 `conquest7`/`c15yn` 已作为高负载样本，默认对照用 `conquest1`/`fra`。安卓实机仍要复测冷启动、最长帧和低纹理上限设备。

### 回归工具

仓库的 `tools/verify_mod_runtime.cjs` 在隔离 Web 服务上复放同一套开局、缩放、拖动、点选、移动、续选和撤销，输出逐轮 JSON。用本机可用的 Playwright 和 Chromium，分别通过 `EW4_PLAYWRIGHT` 和 `EW4_BROWSER` 指定。执行 `node tools/verify_mod_runtime.cjs <用例清单.json>`。

先独立采集基线，再为同一机器设置 `maxColdP95`、`maxColdFrame` 和 `maxCueMs`，用 `minFarUnits` 校验远景密度。记录长帧同一时刻的地形、徽标和 WebGL 提交耗时；Android 实机记录与 Web 回归一起留档。

排查地图长帧时，默认轨迹主动失效地形，用例设 `naturalGround: true` 可记录准备阶段后的自然缩放。按需打开 `traceGround` 查看覆盖范围、签名和纹理源变动。两种轨迹各自比较，附地图、势力、总部队、峰值可见部队及设备信息。

构建独立包时，可把它的源码检出目录作为第二个参数。工具先比对两边的 Pixi 渲染器、地形缓存、远景徽标和点选流程，再运行回放。前端编译后还要核对 APK 里的源码与兼容脚本摘要。神罗和日本的密集镜头夹具可用 `tools/Hre30FactionAudit` 的 `--render-fixture` 生成，封包、镜头轨迹和 GPU 信息随结果记录。

```json
[
  {
    "name": "云南大图",
    "url": "http://127.0.0.1:56335/?ew4-qa=isolated",
    "scenario": "conquest7",
    "country": "c15yn",
    "path": "layer",
    "textureLimit": 4096
  }
]
```

回放会改动测试账户。单独指定测试服务的 `save-root` 和 `mod-root`，并为每轮准备相同的 Mod 与开局。`mobile` 默认开启移动视口。`textureLimit` 是 WebGL 兼容模拟值，可在设备性能对照时省略。
