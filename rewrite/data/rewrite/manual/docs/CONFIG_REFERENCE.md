# 配置索引：从目标定位到文件

熟悉原版文件的作者，可以先用下面的对应表找到 R 版中的修改位置。第一次制作时，先按[入门教程](README.md)完成一次将领数值修改，再来查其他文件。

## 原版文件与 R 版文件对应表

左栏是原版文件名，右栏是 R 版 APK 内可以直接打开的位置。使用 APK 编辑器修改，保存后重新签名安装。

| 原版中修改哪里 | R 版中对应哪里 | 主要用途 |
| --- | --- | --- |
| `def_commander.xml` | `assets/data/commanders.json` | 将领星级、移动、商业、军衔爵位、招募信息、初始技能 |
| `def_army.xml` 的 `army` | `assets/data/units.json` | 各兵种生命、移动、攻击、射程、粮耗、武器与特性 |
| `def_army.xml` 的国家分组、`ref` | `assets/data/unit-variants.json` | 各国使用哪些兵种和编制定义 |
| `def_item.xml` | `assets/data/items.json` | 装备与消耗品的原类型、数值、价格及适用兵种 |
| `def_card.xml` | `assets/data/recruitment.json` | 招募、要塞、设施和运输卡的价格、工业、编制与冷却 |
| `def_construction.xml` | `assets/data/buildings.json` | 城市、工厂、马厩、港口和农田的各级属性 |
| `def_installation.xml` | `assets/data/installations.json` | 战壕、栅栏、掩体等工事属性 |
| `def_terraintype.xml` | `assets/data/terrain-rules.json` | 地形的移动消耗、回避和战斗修正 |
| `def_conquestlist.xml` | `assets/data/conquest-list.json` | 征服目录记录；分页界面另看 `assets/www/conquest-pages.json` |
| `stringtable_cn.ini` 中的技能名称、说明 | `assets/data/skills.json` | 原版技能的界面名称和说明 |
| `def_motion.xml` | `assets/www/content/unit-visuals.json`、`assets/www/content/effects.json` 的 `motions` | 为兵种选择待机、移动、攻击等动作 |
| `def_effectsanim.xml`、粒子 XML、动画库 | `assets/www/content/effects.json`、`assets/www/content/animations/` 和贴图 | 枪火、爆炸、烟尘、音效和特效时间轴 |
| `layout-*.xml` 及图集 | `assets/www/content/manifest.json` 的 `layouts/menuTextures/atlases`、`assets/www/content/ui/` | 导入后的原布局、图片和裁切信息；界面调整用 `assets/rewrite/ui-presentation.json` |
| `def_map.xml`、`def_mapterrain.xml`、地图 BIN | `assets/original/` 中的同名文件，显示数据在 `assets/www/content/maps/` 与 `manifest.maps` | 地图登记、地形和显示块 |
| `campaign*.btl`、`conquest*.btl` | `assets/original/` 中的同名 BTL | 开局国家、资源、布兵、设施、目标和原事件 |
| `def_battleline.xml`、`def_battlelist.xml` | `assets/original/` 中的同名 XML | 战役大章、关卡入口与说明；部分显示配置在 `manifest` |
| `def_areaname.xml`、`def_dialogues.xml`、`stringtable_cn.ini` | `assets/original/` 中的同名文件及转换后的文字数据 | 城市名、原对白及通用文字 |

例如，以前改将领就在 `def_commander.xml` 找一条将领记录；现在使用 JSON 时，就在 `commanders.json` 的 `commanders` 数组里找同一位将领。改一个值即可，其余记录保留。

### 兵种和将领的常见字段怎样对应

| 原 XML 属性 | R 版 JSON 字段 | 例子 |
| --- | --- | --- |
| 将领 `id="1"` | `id:"ew4.commander.1"`、`legacy_id:1` | 原版拿破仑 |
| 将领 `artillery`、`movement` 等 | `commanders.json` 的同名属性 | 炮兵能力、移动能力按非负整数填写 |
| 将领 `skill1`～`skill4` | `skills` 数组 | 原编号 0 对应 `ew4.skill.0` |
| 兵种 `strength` | `max_health` | 最大生命 |
| 兵种 `minatk`／`maxatk` | `minimum_attack`／`maximum_attack` | 基础攻击下限／上限 |
| 兵种 `minatkrange`／`maxatkrange` | `minimum_range`／`maximum_range` | 最小／最大射程 |
| 兵种 `consumption` | `food_consumption` | 每回合粮耗 |
| 兵种 `movement` | `movement` | 移动点数 |
| 兵种 `type="warship"` | `category:"naval"` | 舰船类别 |

### R 版新增功能放在哪里

下列配置扩展原版玩法，按对应教程注册和填写：

| 要做什么 | 配置位置 | 和原版内容的关系 |
| --- | --- | --- |
| 直接调原版技能的倍率、概率 | `assets/rewrite/SkillSettings.json` | 调整原版技能机制的参数；`def_commander.xml` 负责指定将领持有哪些技能 |
| 同时改装备多项属性与技能 | `assets/rewrite/EquipmentSettings.json` | 在原 `def_item.xml` 物品体系上配置属性、价格和扩展技能 |
| 新增技能 | `assets/rewrite/definitions/skills.json` 等，由 `extension.json` 注册 | 新增 JSON／Lua 技能定义，再绑定给将领、兵种或装备 |
| 新增剧情、援军和势力响应 | `assets/rewrite/events.json` 等，由 `scenarioEvents` 注册 | 与 BTL 原事件共同使用 |
| 新建国家、指定默认外观 | `assets/www/content/countries.json` | 汇总国家身份、旗帜、战斗变体和兵模；参战名单仍在 BTL |
| 改公共伤害、成长、商业表 | `assets/data/combat-rules.json`、`unit-progression.json`、`commander-progression.json`、`economy-rules.json` | 对应原版程序使用的公共数值表，按各表字段修改 |

原 XML 在 R 版 APK 的 `assets/original/`；规则 JSON 在 `assets/data/`。选一种方式修改后保存、签名、安装，步骤见[包内修改教程](README.md)。

使用前先记住三条：

- 编辑 JSON 时保留同文件的其他记录；文件路径、ID 和资源键使用各接口约定的大小写。
- 对照表列出 APK 实际路径；下文配置示例中的 `rewrite/...`、`client/...` 是资源引用，按示例填写。
- 保存回 APK 后重新签名安装，游戏启动时读取新资源。

## 直接编辑原值：不改 XML 也能调数值

- `rewrite/EquipmentSettings.json`：按款列出中文名称、价格、数值属性、旧 ID 归属和 JSON/Lua 技能引用。
- `rewrite/SkillSettings.json`：按技能列出 Id、Name 及 Multiplier/Bonus/Percent 等实际参数。
- 入口是 `equipmentSettings` / `skillSettings`，API 3。详见[字段与流程](porting/NUMERIC_SETTINGS.md)。

R 1.0.2 和对应作者工程已[内置配置入口和本地说明](porting/BUILTIN_INTERFACES.md)。打开 `rewrite/README.md`，找到所需功能后填写配置。

## 常改项速查

### 兵种与将领

- **多主/副兵种**：API 3 `unitTypes`，可独立配置将领星级与克制的主类/最高/加权/相加函数，技能装备默认叠加，见[多兵种接口](porting/UNIT_TYPES.md)。
- **将领皮肤**：API 3 的 `rewrite/commander-skins.json`，支持头像、小头像、目标解锁、自动优先级和手动选择；每套皮肤也可按项或整组覆盖详情面板的能力星级和技能，见[将领皮肤](porting/COMMANDER_SKINS.md)。
- **将领能力栏**：API 3 `commanderAbilities`，支持新增能力、原/新增栏位混排、名称/图标覆盖、将领初值、兵种星级绑定及教学，见[自定义将领能力](porting/COMMANDER_ABILITIES.md)。
- **指挥部界面**：完整布局、增删按钮、数据/命令绑定及自定义子页使用 API 3 `headquartersPresentation`，见[指挥部界面指南](porting/HEADQUARTERS_LAYOUT.md)及[最小示例](../examples/headquarters-layout/README.md)。

### 剧本与征服

- **战役大章侧栏**：`client/manifest.json` 的 `campaignSelection.chapters[]`，可配置 `sidebarImage`（`client/` 下相对 PNG 路径）、`sidebarWidth`／`sidebarHeight`（显示点数，默认 164／45）。沿用该章的 `key`／`catalogId` 关联。图片按显示点数的两倍导出，选中时只横向位移，宽高与缩放保持一致，右缘覆盖屏幕边缘；界面资源制作见[UI 配置](porting/UI_PRESENTATION.md)。
- **部队协防**：API 3 `aiOrders` 按部队 ID 配置目标格及半径，适用于初始部队和事件增援，见[协防区域](porting/AI_DEFEND_ORDERS.md)。
- **战役显示/隐藏**：API 2 的 `campaignVisibility` 逐关设置，见[示例](../examples/campaign-visibility/README.md)。
- **切换扮演势力、动态胜负、分支结局**：结果 `player_control` 切换所扮演势力，`victory_rules.victoryRules` 替换本局胜负条件，`victory_default` 恢复原规则，`ending.key/outcome` 指定结局，见[字段与示例](porting/SCENARIO_CONTROL.md)。
- **剧本事件**：`rewrite/extension.json` 的 `scenarioEvents` 指向事件 JSON；全字段及函数入口见[剧本事件接口](porting/SCENARIO_EVENTS.md)。
- **势力创建/复国/改名**：结果 `faction_create` / `faction_revive` / `faction_identity`；独立兵种 `unitVariant`、可选 `templateFaction` 和 PNG `flagImage` 见[势力接口](porting/SCENARIO_FACTIONS.md)。
- **周期事件与外交**：事件顶层 `repeat` 配置周期，`insufficientResourcesEffects` 配置资源不足结果；条件/结果 `type:"relation"` 用 `faction`、`otherFaction`、`relation` 控制独立双边外交，示例见[周期与外交](../examples/scenario-recurrence-diplomacy/README.md)。

### 地图与文字

- **国家地块颜色**：`client/countries.json` 的 `color`；新增/现有势力用 `faction_create.color` / `faction_identity.color`；阵营地图用 API 3 `mapColors` 引用 `rewrite/map-colors.json`，见[格式、优先级与模板](porting/MAP_COLORS.md)。
- **曲线地理文字**：`client/manifest.json` 的 `maps.<地图名>.labels[].textPath`，让中英文地名沿地形逐字排列，见[字段与作者配置](porting/MAP_TEXT_PATHS.md)。
- **通用地理**：API 3 的 `geography` 引用 `rewrite/geography.json`，配置禁行山地/海洋与默认图集外观，见[通用地理接口](porting/GEOGRAPHY.md)。
- **音乐与音效**：背景音乐用 `client/music.json`，音效映射用 `client/audio.json`，见[音乐配置](../data/client/music/README.md)、[音效配置](../data/client/sounds/README.md)及[最小示例](../examples/custom-audio/README.md)。

### 局外与规则

- **独立 JSON 规则**：基础规则支持直接编辑 `legacy/` 下的独立 JSON，见[文件与字段](porting/SPLIT_CATALOG.md)；下文原 XML 路径继续作为旧资源导入入口。
- **局外初始值与说明窗口**：初始货币、商品位/库存、刷新次数及恢复条件用 API 2 的 `metagame`；战役说明 UI/目标展示用 `stageIntroPresentation`，真实目标仍沿用胜负规则。见[配置指南](porting/METAGAME_AND_BRIEFING.md)及[示例](../examples/feedback-config/README.md)。
- **同款装备限制**：`metagame.equipment.allowDuplicates`（默认 true）与 `maximumCopiesPerCommander`（正整数或 null，默认 null）；总部、战局及旧 ID 同款统一校验，默认两个装备槽保持。见[同款装备限制](porting/METAGAME_AND_BRIEFING.md#同款装备限制)。

## 目标 → 文件 → 入口总表

| 目标 | 文件及关键节点 | 加载/执行入口 |
| --- | --- | --- |
| 导入包标识/版本/文件哈希 | 根 `mod.json`：schema/id/name/version/baseRevision/scenarios/files/warnings/logicRevision | ModStore.Seal/Validate |
| 将领基础属性和技能 | `legacy/commanders.json`；旧 XML 经导入器转换 | LegacyCatalogFiles.Load；LegacyRuntimeCatalog.FromJson |
| 将领专属喊话 | `extension.json` 的 commanderDialogues，apiVersion:2；JSON 的 schema:1/commanders/ew4.commander.N/kill 及 killRules | ExtensionLoader.Load；ClientGame；app.js；[条件、固定/随机选句及回退规则](../examples/commander-dialogues/README.md)，occupy/retreat 仅预留 |
| 自定义技能/特性/Lua | `rewrite/extension.json` 及其 skills/traits/scripts 引用 | ExtensionLoader.Load；RuleEventBus.Modify/Dispatch；[完整接口](porting/RULE_EXTENSIONS.md) |
| 物品/装备外置效果 | `extension.json` 的 itemBindings，apiVersion:2；target/skills/useSkill/replaceLegacyEffect/value | ExtensionLoader.ConfigureItem；Ew4Commander.Attach；ConsumableItems.Use；[字段与模板](porting/ITEM_EFFECTS.md) |
| 原版技能倍率/概率/折扣/成长 | `extension.json` 的 legacySkillParameters，apiVersion:2；JSON 的 schema:1/skills | LegacySkillParameters；[29 技能参数模板](../examples/legacy-skill-parameters/README.md) |
| 拼接原版效果组成新技能 | API 3 skills 定义的 nativeEffects；每项 type/parameters | [接口](porting/NATIVE_SKILL_COMPOSITION.md)；[示例](../examples/native-skill-composition/README.md) |
| 上将派遣名额 | `extension.json` 的 deploymentLimits，apiVersion:2；JSON 的 schema:1/limits，支持剧本 ID 及 `*` | ClientContent.Start；RosterDeployment；[字段、模板及存档规则](../examples/deployment-limits/README.md) |
| 召唤/传送/范围/状态/移动力 | apiVersion:2；skills 效果及 statuses 状态定义 | RuleEventBus.ApplyEffect/MovementBudget/ExpireStatuses；[制作步骤](porting/README.md)、[六技能示例](../examples/common-skills/README.md) |
| 动态技能数量/顺序/坐标 | `extension.json` 的 unitBindings/commanderBindings/presentation | ExtensionLoader.PatchCatalog；Ew4SkillUI.layout；不限制将领四槽 |
| 自定义征服/战役胜负 | `extension.json` 的 victoryRules 或 BTL 的 VICT v1 | ExtensionVictory.Evaluate；LegacyBattle.WithVictory；[规则及 CLI](porting/RULE_EXTENSIONS.md) |
| 多阶段目标与替换结算界面 | scenarioEvents 的 victory_rules；`extension.json` 的 victoryPresentation | ScenarioRules；VictoryPresentation.Validate；Results.open；[完整指南](porting/VICTORY_MODDING.md) |
| 将领名字 | `original/stringtable_cn.ini`：name_Napoleon 等 | ClientContent.Label；Menus.text |
| 将领头像 | `client/ui/commanders1_hd/Napoleon.png` 或 commanders2_hd；manifest.atlases 决定图集 | Menus.portrait |
| 公主/素描 | `client/ui/princesses_hd`、`princesses_sketch_hd` | Menus.portrait 及名册界面 |
| 兵种生命/移动/基础攻击 | `original/def_army.xml`：strength/movement/minatk/maxatk | LegacyCatalogConverter.Convert；Ew4Combat.Calculate |
| 招募与建造价 | `original/def_card.xml`：price/industry/army/grade/type | LegacyRecruitmentCatalog.Read/Offers |
| 国家兵模、动作及锚点 | `client/unit-visuals.json`：factions/variants/profiles/defaults/definitions；[独立接口](porting/UNIT_VISUALS.md) | Effects.profile/motion；app.visualProfile；battlefield.Renderer |
| 全局国家身份与默认资源 | `client/countries.json`：countries/aliases；[国家表与长 ID](porting/GLOBAL_COUNTRIES.md) | CountryCatalog；ClientContent；CNTR v1 / country-export/apply/strip |
| 兵种卡片 | manifest.profiles[id].card/cardMarker，对应 `client/ui/image_recruit_hd` 等 | app.unitCard/openRecruitment |
| 地形及移动 | `original/def_mapterrain.xml`、def_terraintype.xml 和地形 BIN | LegacyTerrainRules.FromXml/Resolve |
| 建筑定义 | `original/def_construction.xml` / def_capital.xml | LegacyBuildingCatalog.Read |
| 战斗场景 | `original/campaign1_01.btl` 等 | LegacyBattle.Read；ClientContent.Start |
| 逐格手工辖区 | 对应 BTL 尾部 JURI v1，不是自动加载的 JSON | LegacyBattleExtensions；TerritorialJurisdictions.FromAssignments；[协议和命令](porting/BTL_JURISDICTIONS.md) |
| 大章按钮/年份/国家 | `original/def_battleline.xml`：line 顺序/name/start/end/countries | ClientContent.Chapters；Menus.open/previewChapter |
| 章节关卡说明与地图标记 | `original/def_battlelist.xml` 和 manifest.strategic | ClientContent.Presentations；Menus.openChapter |
| 战役标题/介绍 | `original/stringtable_cn.ini`：title_<name>/desc_<name> | ClientContent.Label |
| 征服页和占位 | `frontend/conquest-pages.json`：pages[].slots[] | app.scenarioList/turnConquestPage |
| 地图登记 | `original/def_map.xml`：id/name/file/tile/textpos | ClientContent 构造；LegacyModImporter.ConvertMaps |
| 显示底图/叠层 | `client/manifest.json`：maps[name].tiles/overlays/labels/pixelRatio | map-surface.js 与 battlefield.js |
| 国旗/设施/运输船 | `client/images/buildings*.png` 及 manifest.atlases；选国旗在 ui/image_flag_hd | battlefield.flag/flags；app.sprite |
| 城市中文译名 | `frontend/city-names.json`：英文原名到中文 | app 加载；battlefield.labels |
| 布局背景引用 | `client/manifest.json`：layouts、menuTextures 的 file/ratio | ConvertMenuAssets；MenuArt.prepare/texture/apply，只有已读取字段生效 |
| 历史位图字库 | manifest.fonts 及 images/font_*，不再控制现行文本 | 不通过 glyphs/preserveColor 修改字号/描边 |
| 当前统一字体 | `client/fonts/*.woff2` 与 coverage.json（Noto Serif SC/Jigmo/Unifont） | original-ui.prepareFonts、TextRenderer.prepare/layout/element、displayText |
| 历史预渲染菜单字 | manifest.ui.labels，新转换器会清空旧文字缓存 | 当前按文本和统一字体绘制 |
| 粒子/受击时间轴 | `client/effects.json`：bindings/motions/timelines/definitions | Effects.motion/timeline/emit；app.playCombat |
| 动画关键帧 | `client/animations/<library>.json`：fps/items/elements/atlas | LegacyBinary.Animation；app.animation |
| 音效 | `client/sounds/<文件名>` 与 effects.sounds 及时间轴 sound | Effects.sound |
| 升级经验/治疗/费用 | `legacy/unit-progression.json`、commander-progression.json | LegacyCatalogFiles.Rules；LegacyCombatCatalog.Read |
| 局外折扣/商业 | `legacy/economy-rules.json` | LegacyCatalogFiles.Rules；LegacyCommanderAccounts.Read |
| 使用哪个 Mod | 安装目录 active.json，不是包内配置 | ModStore.Activate |
| 账户和战局 | account.json、saves/mode-*/slot-*.json | ClientGame、ClientSaves |

## 按功能注册配置

| 功能 | 使用入口 |
| --- | --- |
| 结算布局和命令 | `extension.json.victoryPresentation`，见[结算界面](porting/VICTORY_MODDING.md) |
| 指挥部完整页面 | `extension.json.headquartersPresentation`，见[指挥部布局](porting/HEADQUARTERS_LAYOUT.md) |
| 既有界面贴图和布局 | 固定文件 `rewrite/ui-presentation.json`，见[UI 配置](porting/UI_PRESENTATION.md) |
| 技能、特性、Lua、胜负规则 | `extension.json` 的对应字段，见[规则接口](porting/RULE_EXTENSIONS.md) |
| 手工辖区 | BTL 内的 JURI 块，见[辖区工具](porting/BTL_JURISDICTIONS.md) |

基础攻击范围使用 `minatk`／`maxatk`；实际伤害还会计算攻击次数、装甲、回避和技能倍率。查找结算过程时，按[函数索引](SOURCE_INDEX.md)定位战斗模块。

## 清单是自动产物

- `files` 把覆盖相对路径映射为 SHA256。
- `scenarios` 是可加载剧本 ID 全集。
- `baseRevision` 绑定当前基础资源。
- `logicRevision` 由实际原定义/规则内容计算。

仅修改 version 不替代资源校验；改内容后重新 pack。

成就/任务定义支持可选 `faction`，与 `scenario` 一起限定实际操控势力 ID，适用于改国号仍有效、转线无效的奖励。`internal: true` 只记录资格，不显示在任务成就列表，也不可单独领取，奖励必须为空。`metagame.commanderRewardUnlocks` 把原生奖励槽（例如 `princess.4`）映射到资格 ID；null 表示暂未开放，省略该键沿用原版开放行为。服务端同样校验，领取记录在将领离开名册后仍有效。Mod 示例配置见 `颓垣饿鸠/source/staff-rewards/rewards.json`。
