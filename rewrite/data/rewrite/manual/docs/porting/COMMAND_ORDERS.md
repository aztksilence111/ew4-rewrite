# 可选将领指令（API 3）

包内位置：`assets/rewrite/definitions/skills.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

将领指令用于治疗、士气调整、交换位置、再次行动、增益和召唤等效果。把 `order` 写在技能定义里，再按[技能接口](RULE_EXTENSIONS.md)绑定给将领、兵种或装备。使用 `schema:1`、`apiVersion:3`。

## 先选指令和触发时机

JSON 使用下表中的小驼峰字段名。源码中的 `Mode`、`Recipients` 等名称对应 JSON 的 `mode`、`recipients`。

| `mode` | 用途 |
| --- | --- |
| `grant` | 向受益部队授予加成 |
| `heal` / `morale` | 恢复兵力／调整士气 |
| `swap` / `reactivate` | 交换位置／再次行动 |
| `assault` / `guard` | 突击／守备 |
| `plan` | 使用具名机制，完整机制键见[技能总册](PRESET_SKILL_CATALOG.md) |
| `summon` | 召唤指定兵种 |
| `income` / `discount` | 资源收入／资源折扣 |
| `followup` | 后续行动 |

`event` 默认是 `activate`，用于主动技能。被动技能可选择 `start`、`combat`、`after_attack`、`after_defend`、`end`、`morale`。选择模式后，继续设置它需要的目标、参数和次数。

## 选择来源与受益部队

`source` 筛选发动者，`recipients` 筛选受益者，`enemy` 和 `secondaryEnemy` 用于需要敌方目标的机制。选择器可以按兵种类别、能力、地形、建筑、条件、生命比例和阵营筛选。

| 选择器字段 | 范围或含义 |
| --- | --- |
| `radius` | 0～64 格，默认 1 |
| `count` | 0～32，默认 1 |
| `minHealth` / `maxHealth` | 0～1 的生命比例，默认 0／1 |
| `own` / `allied` | 默认 `own:true`，选择本国单位；`allied:true` 包含外交友方；两者都为 false 时选择敌方 |
| `other` | true 时排除发动者自身，默认 false |
| `sort` | `health`、`morale`、`training`、`distance`；默认 `health` |

指令上的 `includesSelf`、`requiresFresh`、`selectSelf` 分别控制本部参与、首次行动资格和自身选择。

## 设置效果、持续时间和次数

`bonus` 配置攻防反击、治疗、士气、移动、地形消耗豁免、资源折扣和攻击上下界。比例通常用 0～1 的小数，例如 `defense:0.2` 表示 20% 的防御加成；治疗点数用整数。

`duration` 为 1～16，默认 1；`interval` 为 0～100；`uses` 为 0～32。`followup`、`plan`、`profiles`、`resource`、`income`、`incomeCap`、`price`、`sourceLimit`、`unlock` 按所选模式填写。`additional` 可附加最多 16 项指令，附加项只使用一层。

同一技能选择 `order` 后，效果写在指令内；普通 `effects`、`maneuver`、`territoryAura`、`recoveryNetwork` 使用各自的技能定义。AI 会使用符合行动条件的指令，指令状态随战局保存。

## 将领奖励资格

在局外配置中填写 `commanderRewardUnlocks`：值为 `null` 时锁定对应将领，值为目标 ID 时要求账户完成该目标。未列出的将领使用原规则。目标可设置内部标记及剧本、阵营范围，见[任务与成就](OBJECTIVES.md)。

修改后先校验 Mod，再在战局中核对目标选择、持续回合、使用次数和保存恢复。字段定义位于 `Ew4.Core/CommandOrders.cs`，模式和机制校验位于 `CommandOrderValidation.cs`。
