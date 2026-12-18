# R 版 APK 包内修改教程

新增源码能力：[战术预设与单槽组合](porting/TACTICAL_PRESET_COMPOSITION.md)，可从最小JSON示例开始；该接口尚未包含于R 1.0.3正式APK。

用 APK 编辑器打开 R 版安装包，修改其中的 JSON、XML 或图片，保存后重新签名并安装。下面以“把拿破仑的炮兵能力改成 6 星”为例，完成一次包内修改。

## 第一步：备份并打开 APK

复制一份准备修改的 R 版 APK，用 APK 编辑器打开，进入 `assets/`。

包内主要有这几组文件：

| APK 内目录 | 存放什么 |
| --- | --- |
| `assets/data/` | 将领、兵种、装备、招募、建筑等规则 JSON |
| `assets/original/` | 保留的原版 XML、BTL 剧本和地图数据 |
| `assets/rewrite/` | R 版新增技能、剧情、建筑、外交等配置 |
| `assets/www/content/` | 显示配置、兵模、动画、贴图、音乐和音效 |

本教程中的 `assets/...` 都是 APK 内可以直接打开的位置。专题说明中的 `rewrite/...` 等引用是游戏读取时使用的路径，填写示例配置时保留这种写法。

## 第二步：找到要改的文件

熟悉原版 `def_*.xml` 时，按下表找到 R 版中的相应文件：

| 想修改什么 | 在 R 版 APK 中打开 | 原版对应文件 |
| --- | --- | --- |
| 将领星级、移动、商业、初始技能 | `assets/data/commanders.json` | `def_commander.xml` |
| 兵种生命、攻击、射程、粮耗 | `assets/data/units.json` | `def_army.xml` |
| 各国采用哪些兵种和编制 | `assets/data/unit-variants.json` | `def_army.xml` 的国家分组与 ref |
| 原装备的价格、类型和效果值 | `assets/data/items.json` | `def_item.xml` |
| 招募、建造、运输卡的费用 | `assets/data/recruitment.json` | `def_card.xml` |
| 建筑各等级的产出和防御 | `assets/data/buildings.json` | `def_construction.xml` |
| 战壕、栅栏、掩体 | `assets/data/installations.json` | `def_installation.xml` |
| 地形移动和战斗修正 | `assets/data/terrain-rules.json` | `def_terraintype.xml` |
| 直接调整装备多项属性 | `assets/rewrite/EquipmentSettings.json` | 原装备体系的扩展配置 |
| 调整原技能倍率、概率 | `assets/rewrite/SkillSettings.json` | 原版技能机制参数 |
| 兵模、动作、特效 | `assets/www/content/unit-visuals.json`、`effects.json` | `def_motion.xml`、特效定义和素材 |
| 剧本布兵、国家、设施、原事件 | `assets/original/剧本名.btl` | 同名 BTL |
| 新技能和新剧情 | `assets/rewrite/` 下的对应配置 | R 版新增接口 |

更多文件与字段见[原版 XML 与 R 版 JSON 对应表](CONFIG_REFERENCE.md#原版文件与-r-版文件对应表)。

## 第三步：修改拿破仑的炮兵能力

1. 打开 APK 内的 `assets/data/commanders.json`。
2. 在 `commanders` 数组中搜索 `"id": "ew4.commander.1"`，原版这条记录的 `name` 是 `Napoleon`。
3. 找到这一条的 `"artillery": 5`，改为 `"artillery": 6`。
4. 保存这个 JSON，保留拿破仑的其他属性，以及数组中其他将领的记录。

只改这一项时，改前和改后的内容分别是：

```json
{"artillery": 5}
```

```json
{"artillery": 6}
```

上面展示的是要修改的字段。实际操作时，在原文件中替换这个值，完整文件继续保留。

### 习惯改 XML 时怎么做

也可以打开同一 APK 内的 `assets/original/def_commander.xml`，找到 `id="1"`、`name="Napoleon"` 的记录，把 `artillery` 改为 `6`，保存后继续下一步。

启动时，R 版会检查原 XML 是否改过，并重建相应的规则 JSON：

| 修改的原文件 | 启动时重建的规则 |
| --- | --- |
| `def_commander.xml` | `commanders.json` |
| `def_army.xml` | `units.json`、`unit-variants.json` |
| `def_item.xml` | `items.json` |
| `def_card.xml` | `recruitment.json` |
| `def_construction.xml` | `buildings.json` |
| `def_installation.xml` | `installations.json` |
| `def_terraintype.xml` | `terrain-rules.json` |
| `def_conquestlist.xml` | `conquest-list.json` |
| `stringtable_cn.ini` | `skills.json` 的名称与说明 |

这类原文件都位于 `assets/original/`。同一组规则同时改了原 XML 和 JSON 时，以修改后的 XML 重建结果为准。一次修改选一种方式即可；`catalog.json` 和 `runtime-content.json` 的摘要保持原样，由游戏启动流程处理资源变化。

兵模、贴图和布局的实际显示文件在 `assets/www/content/`；修改方法看相应专题。

## 第四步：保存、签名、安装

1. 在 APK 编辑器中保存修改，把文件写回 APK 的原位置。
2. 按编辑器的流程保存新 APK，并完成签名。
3. 安装签名后的 APK，完全退出旧进程后重新进入游戏。

沿用已安装版本的签名可以覆盖安装。更换签名需要重新安装时，先在原应用的“设定 → 存档备份”导出存档，保存到应用目录之外；安装后再导入。

## 第五步：查看修改结果

打开拿破仑的详情，查看炮兵能力是否为 6 星。改其他项目时，按对应操作检查：

| 改了什么 | 怎样查看 |
| --- | --- |
| 将领能力 | 将领详情和任命后的实际能力 |
| 兵种攻击、生命 | 新开局查看部队属性和战斗预览 |
| 招募费用 | 招募界面显示的价格与实际扣款 |
| 兵模、贴图 | 地图上的待机、移动和攻击 |
| 剧本、初始部署、事件 | 新开相应剧本 |

保存战局后退出再读一次，检查进度。已有战局中的部署、技能和剧情可能保留开局快照；完整查看新规则时新开局。具体进度规则见[存档说明](porting/SAVE_PROGRESS.md)。

## 接下来想改什么

| 目标 | 说明 |
| --- | --- |
| 装备属性、技能倍率和概率 | [直接修改数值](porting/NUMERIC_SETTINGS.md) |
| 新增或组合技能 | [预设技能三步调用](porting/SKILL_PRESETS.md)、[全部技能总册](porting/PRESET_SKILL_CATALOG.md) |
| 新增独立兵种 | [属性、兵模与招募](porting/INDEPENDENT_UNITS.md) |
| 剧情事件、增援、势力响应 | [事件](porting/SCENARIO_EVENTS.md)、[部队](porting/SCENARIO_ARMIES.md)、[势力](porting/SCENARIO_FACTIONS.md) |
| 剧情演出与分支 | [剧情播放器](porting/STORY_PRESENTATION.md) |
| 界面、头像、兵模 | [UI](porting/UI_PRESENTATION.md)、[皮肤](porting/COMMANDER_SKINS.md)、[兵模](porting/UNIT_VISUALS.md) |
| 国家、地图和辖区 | [国家表](porting/GLOBAL_COUNTRIES.md)、[地图文字](porting/MAP_TEXT_PATHS.md)、[辖区](porting/BTL_JURISDICTIONS.md) |
| 玩家托管与 AI | [玩家 AI](porting/AI_CONTROL.md)、[AI 协防](porting/AI_DEFEND_ORDERS.md) |

遇到问题先看[包内修改排错](TROUBLESHOOTING.md)。查完整文件和字段时看[配置索引](CONFIG_REFERENCE.md)，复制示例时把文件放到 APK 中对应的位置。
