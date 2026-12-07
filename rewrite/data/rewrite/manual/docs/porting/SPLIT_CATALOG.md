# 独立规则配置

包内位置：`assets/data/`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

R 版把将领、兵种、装备等原 XML 数据整理成独立 JSON。比如以前改 `def_commander.xml`，现在可以直接改 `legacy/commanders.json`；以前改 `def_army.xml`，现在主要改 `units.json` 和 `unit-variants.json`。

先按[入门教程](../README.md)做一次修改；查询原版文件和字段时，使用[XML 与 JSON 对应表](../CONFIG_REFERENCE.md#原版文件与-r-版文件对应表)。

路径：

- 源码基础数据：`rewrite/data/legacy/`
- R 版 Android APK：`assets/data/`
- Windows 运行目录：`data/legacy/`

配置已接入实际运行、Mod 校验和双端打包。各文件 `schema` 为 1，覆盖按完整文件替换。

## 文件一览

| 文件 | 节点 | 内容 |
| --- | --- | --- |
| `commanders.json` | `commanders[]` | 将领名称键、属性、商业、军衔爵位、价格、抽取条件、装备、技能引用 |
| `skills.json` | `skills[]` | 原版技能 ID、legacy_id、names.zh_CN、legacy_description；文字直接用于界面 |
| `units.json` | `units[]` | 兵种血量、移动、攻击、射程、粮耗、特性、经验、点燃、武器类型 |
| `unit-variants.json` | `variants` | 各国各兵种等级对应的完整配置 ID 映射 |
| `items.json` | `items[]` | 装备/消耗品的 id/name/function/value/target/price/flag/consumable |
| `recruitment.json` | `cards[]` | 招募/设施/运输卡价格、工业、兵种、等级、冷却、建造回合 |
| `buildings.json` | `buildings[]` | 建筑各等级的产出、防御、补给、招募条件 |
| `installations.json` | `installations[]` | 战壕、栅栏、掩体防御 |
| `terrain-rules.json` | `terrain[]` | 地形移动消耗和战斗修正 |
| `conquest-list.json` | `entries[]` | 原征服目录元数据，不自动新增剧本或菜单分页 |
| `combat-rules.json` | `tables` | 公共攻击次数阈值、武器克制倍率及原生来源资料 |
| `unit-progression.json` | `rules` | 部队经验、装甲、治疗、升级、训练费用 |
| `commander-progression.json` | `rules` | 军衔/爵位经验、生命、回血 |
| `economy-rules.json` | `rules` | 爵位商业底线及军衔/爵位价格系数 |

辅助索引：

- `catalog.json`：schema_version 3 的来源与文件索引。
- `runtime_rule_tables.json`、`metagame_rule_tables.json`：schema_version 2 的兼容索引。

普通独立 JSON 编辑无需手改原 XML 或其哈希。

## 将领

- 属性已展开，`id:"ew4.commander.1"` 必须匹配 `legacy_id:1`。
- `name` 仍是头像和文字资源键，改名要配套资源。
- `skills` 是不限四槽的字符串 ID 数组，可以引用原版技能和已注册的 R 版技能。
- R 技能效果仍须在 `rewrite/extension.json` 引用的定义 JSON/Lua 中实现；**只添加描述不会产生效果**。
- `commanderBindings` 在基础配置之后应用。高级 `skill_slots` 要与 `skills` 引用一致。
- 原版倍率、概率、教学等仍使用 [legacySkillParameters](../../examples/legacy-skill-parameters/README.md)。
- 部分默认技能说明会按参数展开，作者自定义的说明保留原文。

## 兵种

`weapon` 取值为 gun/guns/mgun/cannon/rocket/cold。

- 省略 `damage_multipliers` 时，从公共 `weapon_category_multipliers` 按武器取值；每种武器连续五项，依次对应步兵、骑兵、炮兵、舰船、要塞。
- 省略 `attack_bands` 时，按等级和 `attack_count_health_thresholds` 生成攻击次数。
- 显式填写这两个字段，可以对单兵种覆盖；自定义等级必须提供 `attack_bands`。
- 攻击上下限是**每次基础攻击**，不是最终伤害。

`combat-rules` 中的 `recruit_action_by_unit_grade`、`combat_constants_181f28`、`war_experience_multipliers`、`economic_multipliers` 是来源资料，没有新增为可执行入口。经验和经济技能倍率使用上面的技能参数接口。

## 建筑等嵌套记录

建筑等嵌套记录保存在 `children` 数组中，`tag` 表示元素名，例如 `level`、`recruit`。其余属性保留原 XML 名称，数值可以用 JSON 数字。内存转换统一供规则模块读取，装备效果与价格、将领商业与战斗属性使用同一份 JSON。

### 城市升级上限与金框

R 版本体沿用原版：普通城市最多升级到六级，剧本初始放置的七级城市保留。七条等级资料**不表示**可以从六级升到七级。

Mod 可以修改完整 `legacy/buildings.json` 中 `type:"city"` 记录的 `maxlevel`：

- 默认 6，改为 7 即开放六升七，改为 5 则最多升五级。
- 其他记录和 `children` 保留；上限必须至少为 1，且不超过已提供的等级行数。
- 这个值是实际等级，不是从 0 开始的 `idx`。

玩法升级规则和地图金框共用此上限：达到或超过上限显示金框。因此本体六/七级都有金框；Mod 设为 7 后，六级无框、七级有框。`buildingUpgradeLimits` 是游戏生成的只读显示字段，不要直接改它来代替规则。

旧 APK/XML 改版可以修改完整 `def_construction.xml` 的 `<construction type="city" maxlevel="7">` 后重新导入，转换会同步规则；独立 JSON 覆盖优先于原 XML。该金框同步修复需要新构建，尚未包含在 0.2.28 正式包。

## 使用与工具

在 APK 中打开 `assets/data/` 下的相应 JSON，修改对应记录并保留其他记录。保存 APK、签名安装后，重新进入游戏检查。

- 未提供的文件沿用基础版，修改的规则计入逻辑指纹。
- 已有账户按可确认的基础差值更新属性，保留培养和装备；具体规则见[进度继承](SAVE_PROGRESS.md)。
- 旧 APK/XML 导入会生成独立文件。
- 旧 schema 2 完整 catalog、schema 1 完整规则表仍可读。
- 更新 APK 后，原版本地修改沿用原版进度；已有战局按兼容规则读取。

工具命令：

```powershell
split-catalog <旧catalog.json> <输出legacy目录> --base=<旧规则表目录>
catalog-export <输出.json> --base=<完整data目录>
```

`split-catalog` 默认拒绝覆盖，明确重生成时加 `--replace`。`catalog-export` 导出合成视图。

源码维护者构建 R 版时，用 `python tools/catalog_files.py --refresh-index rewrite/data` 更新资源清单。直接修改 APK 的操作按[包内教程](../README.md)完成。
