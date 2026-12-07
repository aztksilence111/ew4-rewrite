# 源码文件与函数索引

这份索引回答"某个配置或表现最终由哪段代码处理"。作者平时改配置就够；只有要确认边界、排查异常或补接口时，才需要顺着这里找到函数。

## 怎么用

- 路径相对源码仓库根目录，工具发行包不含这些源码。
- 函数名比行号稳定，后续版本搜索时用函数名。仓库里可用 `rg -n "函数名" rewrite/对应目录` 定位。
- 要从旧文件或原生函数反查时，先读[原包入库/运行入口对照](porting/ENTRYPOINTS.md)，其中包含原 SO 基线、Ghidra 标识和证据文件，避免混用不同库版本的地址。
- 修改配置时从[配置索引](CONFIG_REFERENCE.md)进入，查实现时再使用下表。

## 规则扩展 API 1/2

| 主题 | 关键源码与函数 | 作者入口 |
| --- | --- | --- |
| 物品/装备 | `Ew4.Legacy/ExtensionItems.cs` 的 ValidateItems/ConfigureItem；`ExtensionLoader.Load/ConfigureRuntime` 加载并校验 itemBindings；`Ew4Commander.Attach` 合并装备授予技能；`ConsumableItems.Use` 通过 RuleEventBus.Dispatch 的 grantedSlot 执行一次消耗效果；Lua 身份字段由 RuleScriptContext/ExtensionScriptRuntime 传递。验证入口 ItemExtensionChecks、ItemExtensionModChecks 和 `tools/verify_item_extensions.cjs` | [物品接口](porting/ITEM_EFFECTS.md) |
| 原版技能数值 | `Ew4.Core/LegacySkillParameters.cs` 的 FromOverrides/Multiplier/Bonus/Percent/Gain/Maximum；`ExtensionLoader.Load` 读取 legacySkillParameters；`ClientContent` 向战斗、将领任命、原军队恢复、经验、折扣与教学传递同一组参数。验证入口 LegacySkillParameterChecks、LegacySkillParameterModChecks 和 `tools/verify_legacy_skill_parameters_web.cjs` | [参数模板](../examples/legacy-skill-parameters/README.md) |
| 势力事件 | `Ew4.Core/ScenarioFactions.cs` 的 Create/Revive/Identity/Control，以及 ScenarioRules 的 Match/Apply/Validate；客户端 `ClientContent.Start` 配置新势力兵种与招募，`ClientGame.View` 投影名称、国土颜色和旗帜。验证入口 ScenarioFactionChecks 和 `tools/verify_scenario_factions_web.cjs` | [势力接口](porting/SCENARIO_FACTIONS.md) |
| 角色与胜负切换 | `SessionActions.SyncPlayer` 同步权限/派遣历史；`WorldState.ScenarioVictory/ScenarioEnding` 保存本局目标与结局；`WorldVictory.Evaluate` 使用事件覆盖；`ExtensionVictory` 统一校验/复制；`ExtensionLoader` 载入嵌套 Lua。验证入口 ScenarioControlChecks 和 `tools/verify_scenario_control_web.cjs` | [控制接口](porting/SCENARIO_CONTROL.md) |
| API 2 通用操作 | `Ew4.Core/SkillWorldEffects.cs`：RegisterUnitTemplates、ValidCellTarget、ApplyEffect、MovementBudget、ExpireStatuses、ChangeNotices；状态保存在 `Combatant.Statuses`，移动上限缓存在 `UnitState.ExtensionMovementLimit`；`ExtensionLoader.ConfigureRuntime` 注册召唤模板，`WorldSkillActions.Execute` 接收可选 targetCell。验证入口 CommonSkillChecks、CommonSkillModChecks 及 `tools/verify_common_skills_web.cjs` | [规则接口指南](porting/RULE_EXTENSIONS.md) |

总入口：`Ew4.Legacy/ExtensionLoader.cs` 的 Load/PatchCatalog/ValidateVictoryScripts，`ExtensionScriptRuntime.cs` 的 Run/Execute，`Ew4.Core/RuleExtensions.cs` 的 RuleEventBus 和 WorldSkillActions.Execute，`ExtensionVictory.cs` 的 Evaluate，`Ew4.ModTool/VictoryCommands.cs` 的 Run。UI 在 `wwwroot/skill-ui.js` 及 menus.commanderInfo/app.openUnitInfo/openSkillAction；将领不固定四技能位。

## 导入、转换、验证、存储

| 源码路径 | 类/函数 | 负责内容 |
| --- | --- | --- |
| `rewrite/Ew4.Mods/ModFiles.cs` | ModManifest/ModInfo/ImportProgress | 清单、安装信息、进度数据结构 |
| `rewrite/Ew4.Mods/ModFiles.cs` | ModBase.Content/Read/Revision | 基础数据路径映射及基础版本 |
| `rewrite/Ew4.Mods/ModFiles.cs` | ModFiles.PathName/RuntimePath/Identifier/Xml | 路径与文件白名单、ID、XML 读取 |
| `rewrite/Ew4.Mods/ModFiles.cs` | ImportSource.Read | APK/ZIP/目录输入、预算与重复路径检查 |
| `rewrite/Ew4.Mods/ModStore.cs` | BeginImport/Import/ImportCore | 后台进度、输入分流和临时安装提交 |
| `rewrite/Ew4.Mods/ModStore.cs` | Seal/LogicRevision/Validate/Export | 生成清单、存档逻辑版本、验证、导出 |
| `rewrite/Ew4.Mods/ModStore.cs` | ReadFrom/Read/Activate/NewGame | 覆盖优先级、启用切换和独立存档 |
| `rewrite/Ew4.Mods/LegacyModImporter.cs` | Convert/Changed/Read | 原资源变化检测、索引/文字/分页等转换 |
| `rewrite/Ew4.Mods/LegacyModImporter.cs` | ConvertMenuAssets | 布局背景引用、HD 比例、选择页裁剪、menuTextures 映射；不导入字库样式 |
| `rewrite/Ew4.Mods/FrontendResources.cs` | ModStore.Frontend/ReadContent | HTML/CSS/JS 资源版本地址与切换中旧请求的内容隔离 |
| `rewrite/Ew4.Web/wwwroot/menu-art.js` | MenuArt.prepare/texture/apply/drawStrategic；cityName | 主菜单分块拼接、布局选背景、完整尺寸预览、双向城市名称 |
| `rewrite/Ew4.Web/wwwroot/original-ui.js` | TextRenderer.prepare/layout/element | 自带字体、固定字号、城市白填充黑描边；不依赖 Mod 位图字库 |
| `rewrite/Ew4.Mods/LegacyResourceResolver.cs` | Read/Changed/CompleteCityLabels/CheckMapReferences | 包优先、缺失共享文件回退、精确补名、完整 APK 地图检查及来源哈希 |
| `rewrite/Ew4.Mods/LegacyXml.cs` | Normalize | TinyXML 声明、相连属性、未完成尾注释的兼容读取；不接受 DTD |
| `rewrite/Ew4.Mods/LegacyModImporter.cs` | ConvertProfiles | def_army/def_motion 到显示 profile |
| `rewrite/Ew4.Mods/LegacyModImporter.cs` | ConvertAnimations/ConvertMaps/ConvertEffects | 动作、地图分块、粒子与时间轴 |
| `rewrite/Ew4.Mods/LegacyCatalogConverter.cs` | Sources/Convert/Strings | 规则源清单、XML 转 catalog、INI 文字 |
| `rewrite/Ew4.Mods/LegacyGraphics.cs` | Raster.Decode/Crop/Png；LegacyBinary.Font/Animation | 贴图解码/裁剪、二进制 FNT 和 BILE 解析 |
| `rewrite/Ew4.Mods/ResourceValidation.cs` | Check/CheckAnimation | 图片引用、显示 profile、分页及关键帧检查 |
| `rewrite/Ew4.ModTool/Program.cs` | 顶层命令分发/Run | import/list/pack/verify/activate/export |
| `rewrite/Ew4.Web/Program.cs` | Web 路由及 Read/Mime | /api/mod-import、/api/mods、/content 资源 |
| `rewrite/Ew4.Android/MainActivity.cs` | OnCreate/Pick/OnActivityResult；ImportBridge | 手机系统文件选择、私有缓存及 JS 桥接 |

## 剧本、规则、存档

### 事件、派遣与外交

- **自定义剧本事件**：`rewrite/Ew4.Core/ScenarioRules.cs` 的 Match/Evaluate/Choose，`ClientScenarioEvents.cs` 的 ScenarioPopupView；格式见[事件接口](porting/SCENARIO_EVENTS.md)。
- **名册派遣**：`ClientDeployment.cs` 的 Deployment 和 `RosterDeployment.CanDeploy` 共用校验；前端 `Menus.deployGeneral` 查询可用将领后进入名册选择。
- **周期与资源短缺**：两者也在 `ScenarioRules.cs`。
- **双边关系**：`WorldDiplomacy.cs` 的 Set/Relation/Allied/Hostile，移动、战斗、AI、支援及 `WorldVictory.cs`/`ExtensionVictory.cs` 共用该关系。专项回归为 `ScenarioRecurrenceDiplomacyChecks.cs`，前端关系投影检查为 `tools/verify_scenario_diplomacy_ui.cjs`。

### 主要类与函数

| 源码路径 | 类/函数 | 负责内容 |
| --- | --- | --- |
| `rewrite/Ew4.Client/ClientContent.cs` | 构造函数/Label/Battle/Start | 配置读取、章节/地图、剧本和新局 |
| `rewrite/Ew4.Legacy/LegacyResources.cs` | LegacyBattle.Read/LegacyTerrainMap.Read | BTL 与 YSAE 地形二进制 |
| `rewrite/Ew4.Legacy/LegacyBattleExtensions.cs` | Read/Jurisdictions/Write；LegacyJurisdictionData.Apply | BTL 的 JURI v1 协议、主体绑定及逐格记录 |
| `rewrite/Ew4.ModTool/JurisdictionCommands.cs` | Run | jurisdiction-export/apply/strip 及实际开局校验 |
| `rewrite/Ew4.Legacy/LegacyRuntimeCatalog.cs` | FromJson/VerifySources/Unit/UnitIndex | 转换目录、源哈希、兵种身份与索引 |
| `rewrite/Ew4.Legacy/LegacyRuntimeCatalog.cs` | SerializedUnit/HasUnit | BTL 平面编队索引、国家是否具有招募定义 |
| `rewrite/Ew4.Legacy/LegacyResources.cs` | LegacyBattle.EffectiveSites | 每格最后一条有效设施；原始 Sites/ToBytes 仍完整保留 |
| `rewrite/Ew4.Legacy/LegacyScenarioMap.cs` | Import；LegacyMapDiagnostic | 缺名称保留设施、场景外元数据、地图诊断 |
| `rewrite/Ew4.Legacy/LegacyScenarioEvents.cs` | Import | 原重复事件更新规则、设施占领和将领死亡引用 |
| `rewrite/Ew4.Legacy/LegacyScenarioHost.cs` | LegacyScenarioHost.Start | 剧本转换为运行世界与规则 |
| `rewrite/Ew4.Legacy/LegacyTerrain.cs` | LegacyTerrainRules.FromXml/Resolve | 地形移动、防御分类解析 |
| `rewrite/Ew4.Legacy/LegacyBuildingCatalog.cs` | Read | 建筑类型、等级及首都定义 |
| `rewrite/Ew4.Legacy/LegacyRecruitmentCatalog.cs` | Read/Offers/Installations/Transport | 招募/建造/运输卡和费用 |
| `rewrite/Ew4.Legacy/LegacyCombatCatalog.cs` | Read/BattleRules/TurnRules | 原生数值表到战斗/回合规则 |
| `rewrite/Ew4.Legacy/LegacyCommanderAccounts.cs` | Read/FromDefinition/Rules/DeploymentRules | 将领账户、继承、折扣与部署 |
| `rewrite/Ew4.Core/Combat.cs` | Ew4Random.Next；Ew4Combat.AttackCount/Calculate/Rolls/Damage | 随机数、攻击次数、主动/反击及最终伤害 |
| `rewrite/Ew4.Core/WorldBattle.cs` | Preview/Attack；Transaction.ConsumeWeapon | 后端战斗事务；consumed_on_attack 武器开火后移除 |
| `rewrite/Ew4.Client/CampaignProgress.cs` | RemainingYellow/Settle | 有效设施黄圈计数与隐藏关解锁 |
| `rewrite/Ew4.Core/Commanders.cs` | Ew4Commander.Attach/Resolve/Equip | 将领装备能力汇总；技能也分散于其他玩法类 |
| `rewrite/Ew4.Core/TerritorialJurisdictions.cs` | TerritorialJurisdictions.FromAssignments/Create；JurisdictionClaims.Move/DestroyFort/CanBuildFort | BTL 手工划区优先/无扩展自动生成、固定辖区、中心占领、堡垒范围及建造资格 |
| `rewrite/Ew4.Core/WorldDiplomacy.cs` | Provoked/NeutralTo/Hostile | 双边关系、玩家视角中立标志和敌对判定 |
| `rewrite/Ew4.Client/ClientGame.cs` | Dispatch/Load 及状态/行动分发 | 客户端宿主和保存恢复入口 |
| `rewrite/Ew4.Client/ClientSaves.cs` | SavePath/ReadSlot/Saves/AutoSave | 七槽路径、模式分区、自动档 |
| `rewrite/Ew4.Client/ClientHeadquarters.cs` | Profile 属性及账户流程 | account.json 及指挥部操作 |
| `rewrite/Ew4.Legacy/HeadquartersPresentation.cs`、`rewrite/Ew4.Web/wwwroot/headquarters-presentation.js` | 指挥部完整布局校验/渲染与命令绑定 | API 3 headquartersPresentation，支持增删按钮、自定义子页及布局 |

## 前端显示

| 源码路径 | 类/函数 | 负责内容 |
| --- | --- | --- |
| `rewrite/Ew4.Web/wwwroot/mods.js` | 管理器模块 | Mod 列表、导入、进度轮询、启用重载 |
| `rewrite/Ew4.Web/wwwroot/app.js` | scenarioList/updateConquestPagination/turnConquestPage/chooseScenario | 征服页、灰框、翻页及选国 |
| `rewrite/Ew4.Web/wwwroot/menus.js` | Menus.open/previewChapter/openChapter/slideInSidebar | 战役大章、说明弹框、章节条目及滑入 |
| `rewrite/Ew4.Web/wwwroot/menus.js` | Menus.portrait/card/lettering | 将领头像、卡片和字库文字 |
| `rewrite/Ew4.Web/wwwroot/original-ui.js` | TextRenderer.prepare/layout/element | 内置 WOFF2、固定文字角色、白填充黑描边 |
| `rewrite/Ew4.Web/wwwroot/app.js` | labelImage/originalLabels/uiImage/sprite | 预渲染文字、裁剪图、动态图集 |
| `rewrite/Ew4.Web/wwwroot/app.js` | loadLibrary/animation/playCombat/playMovements | 动作库、层级绘制、战斗同步和移动 |
| `rewrite/Ew4.Web/wwwroot/effects.js` | Effects.motion/firstEvent/lastEvent/timeline/emit/sound/trail | 时间轴、粒子、声音、灰尘 |
| `rewrite/Ew4.Web/wwwroot/effects.js` | DamageNumbers.add/frame | 白色伤害/红色暴击浮字 |
| `rewrite/Ew4.Web/wwwroot/battlefield.js` | Renderer；flagFrame/flagPosition/flag/flags | 战场、国旗帧和锚点；labels 负责地点文字 |
| `rewrite/Ew4.Web/wwwroot/map-surface.js` | Surface 类 | 地图分块底图显示 |

## 独立配置、地理与文字

- **独立规则文件**：由 `Ew4.Legacy/LegacyCatalogFiles.cs` 加载和合成；`ClientContent` 把同一配置交给战斗、总部、商业、招募及显示模块。文件与字段见[独立配置指南](porting/SPLIT_CATALOG.md)。
- **曲线地理文字**：`Web/wwwroot/battlefield.js` 的 textPath/pathLettering/mapText 共用中英路径；`tools/eastasia_lettering.py` 生成地形贴合路径及逐字动画；`Mods/ResourceValidation.CheckMapLabelPaths` 校验导入字段，见[作者接口](porting/MAP_TEXT_PATHS.md)。
- **通用禁行地形**：`Core/Geography.cs` 校验，`Core/HexMap.cs` 统一通行，`Legacy/GeographyCatalog.cs` 配置应用，`ClientContent.Start` 真实加载；字段与模板命令见[API 3 地理接口](porting/GEOGRAPHY.md)。

## 构建与测试

- `tools/publish_mod_kit.ps1` 发布离线工具及文档。
- `rewrite/Ew4.ModChecks/Program.cs` 是构造样本回归，`RealApkChecks.cs` 是工作区真实 APK 导入/启动/保存重载检查；两者不能互相替代。
- 测试报告在 `rewrite/reports/`，普通发行包不包含开发报告。

新增技能时，分别核对触发点、规则结算、描述图标、将领绑定和存档。`Convert` 负责数据转换，Core 负责结算，前端负责显示和动画。

完整迁移步骤见[移植指南](porting/README.md)。查界面时，从 MenuArt、Menus 和 app.js 找到实际读取与绑定点，再对照[UI 配置](porting/UI_PRESENTATION.md)修改。
