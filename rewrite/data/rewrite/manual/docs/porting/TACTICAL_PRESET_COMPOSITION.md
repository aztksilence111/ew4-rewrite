---
tags: [R平台, Mod开发, 预设技能, 组合技能]
---

# 战术预设与组合技能

本接口从R 1.0.4起提供，使用API 3。可以在一个技能定义的 `presets` 数组中组合预设，并同时填写 `nativeEffects`。名称、说明、图标、人物归属和强度由Mod配置；宿主提供通用机制。

[[SKILL_PRESETS|既有12类预设]] · [[NATIVE_SKILL_COMPOSITION|原版40类效果组合]] · [[../../examples/tactical-presets/README|完整最小源码]]

## 一个技能槽组合多个预设

```json
{
  "id": "my.advance",
  "nameKey": "突击行军",
  "descriptionKey": "本部步兵回合开始移动预算+2，主攻结束后额外获得1次完整行动；对要塞伤害乘1.5。",
  "kind": "passive",
  "presets": [
    {"type": "movement_support", "source": {"categories": ["infantry"]}, "bonus": {"movement": 2}},
    {"type": "extra_action", "source": {"categories": ["infantry"]}, "perTurn": 1}
  ],
  "nativeEffects": [{"type": "ew4.skill.4", "parameters": {"multiplier": 1.5}}]
}
```

按既有流程在 `rewrite/extension.json` 的 `skills` 注册定义文件，再通过 `commanderBindings`、`unitBindings` 或 `itemBindings` 引用该ID。组合占一个可见技能实例，保留稳定的实例ID；组成项不会额外占槽或出现在技能列表。

`presets` 最多16项，也可组合既有的equipment、hydrology、crossfire等预设。单项的旧 `preset` 写法继续有效；同一定义选择 `preset` 或 `presets` 一种。`nativeEffects` 可与新组合并用。`order`、`maneuver`、`territoryAura`、`recoveryNetwork`、普通 `effects` 与新组合分开定义。

## 新增10类

| type | 用途 | 生效时间与配置 |
| --- | --- | --- |
| movement_support | 自身或范围移动／地形减耗 | 来源所属方回合开始取样；bonus.movement为0—8；waivers可填mountain、forest、river、road |
| combat_support | 自身或范围攻防、反击、压制 | 按当前来源、受益者及敌军条件实时判断；bonus使用下表的战斗字段 |
| range_support | 自身或范围射程 | bonus.range为0—8；按当前位置判断，进出覆盖范围立即变化 |
| full_strength | 维持残部攻击骰数 | 按满生命档位取攻击次数；当前生命与生命上限保持原值 |
| extra_action | 完整额外行动 | 普通主攻结束后恢复当下完整移动预算和1次主攻资格；perTurn为1—6，默认1 |
| kill_continuation | 战果续攻及续攻光环 | 主攻击毁主目标后恢复主攻资格，保留该次攻击前的剩余移动；perTurn为1—6，默认1 |
| recovery_support | 自身或范围恢复 | 回合开始，恢复max(bonus.heal,ceil(最大生命×bonus.healFraction))，以缺失生命为上限 |
| morale_support | 自身或范围士气 | 回合开始，沿用正常士气、领导力免疫与包围／缺粮重算 |
| battle_recovery | 战后恢复自身或周围部队 | trigger为kill（默认）、after_attack或after_defend；恢复口径同recovery_support，perTurn默认1 |
| battle_morale | 战后鼓舞或士气影响 | trigger和perTurn同上；bonus使用morale、moraleFloor、moraleChange |

以上预设的来源与受益者须已经部署、完成施工。运输态部队不参与。造兵／召唤当回合的行动封锁保留，预设通过正常主攻结果触发，不能主动替未行动的新兵领取机会。

## 条件、范围与单位

`source` 和 `recipients` 沿用[[COMMAND_ORDERS|通用军令]]的选择器：categories、abilities、terrains、buildings、conditions、minHealth、maxHealth，以及recipients的radius、count、other、own、allied、sort。省略recipients时只作用本部，半径0。默认本国；allied:true包含外交友军。

新增选择条件：`high_morale`表示有效士气高昂（+1），`no_commander`表示当前无将领，`deployed`表示已部署且完成施工。已有self、mobile、ground、city、fortified、stationary、infantry_near、two_categories_near等条件可继续使用。categories与abilities分别判断兵种及能力分支，避免把全部骑兵当作装甲。

回合开始与战后取样效果按count、sort选人，count最大32，默认按生命比例、生命点数、稳定ID排序。持续战斗／射程／行动能力的范围判断作用于覆盖内全部匹配部队；其count不用于截取一个随血量变化的名次。需要只支援一队时采用独立的军令授予效果。

`conditions` 数组沿用军令战斗条件，表示对当前交战的限制，例如main、counter、enemy_siege、enemy_infantry、other_type_hit。movement_support、range_support、full_strength只接受来源／受益者选择条件，不接受依赖某个敌军的conditions。所有填写的条件同时成立。

| bonus字段 | 数值与含义 |
| --- | --- |
| attack / defense | 0—1；普通主攻加伤／受到敌军主攻减伤 |
| counterAttack / counterDefense | 0—1；反击加伤／本队主攻时所受反击减伤 |
| suppressCounter / ignoreEvasion | 布尔；取消本次普通反击／无视回避 |
| ignoreTerrain / ignoreBuilding | 0—1；忽略对应地形／建筑防御比例 |
| lowerAttack / upperAttack | 0—100整数；基础攻击上下限加值 |
| movement / range | 0—8整数；移动预算／最大射程加值 |
| heal / healFraction | 0—10000整数与0—1比例；两者取较大值 |
| morale / moraleFloor / moraleChange | 前两项−3至+1；变化−4至+4级 |

新战术预设的bonus沿用军令比例：0.15表示15%。既有12类预设的Percent后缀参数继续使用0—100整数，原版nativeEffects的multiplier仍是直接倍率。

## 多项与多个来源

同一个组合技能内，各攻防通道取适用项的最高值，例如3格增伤与1格反击保护能同时生效；同通道的嵌套圈不重复相加。同一技能的多个来源也按技能ID去重。不同技能沿用现有军令上限：原创主攻／反击增伤合计最高35%，原创普通承伤／反击保护取最高且至多25%；通用军令继续采用原有独立上限。射程对同一技能取最高，不同技能相加。

回合取样的移动加成与已有军令新增移动取最高，地形减耗沿用正常基础格耗、禁行、海陆与运输检查。恢复的同项来源、来源身份和取样时点沿用军令，多个不同恢复技能各自结算。

完整额外行动与歼敌续攻分别使用受益单位在所属方回合内的共享次数，不按来源叠加。多个适用来源取最高可用上限；离开来源、换将、重复任命、存读均不重置已用次数。骑兵原有歼敌续击优先，随后为既有战术精通、歼敌续攻、完整额外行动；已有机会未耗尽时不领取第二份。两种新增机会都保留移动／主攻历史、技能冷却、主动完整再动记录和显式移动／攻击锁。

战果恢复与鼓舞按来源单位、技能和组成项分别记录每个来源所属方回合区间的次数。防守存活的触发可发生在敌方回合，直到下次来源所属方回合开始才重置。击毁触发仅统计普通主攻的主目标，溅射击毁与反击击毁不触发kill。

## 保存与性能边界

预设在加载时编译为既有CommandOrder及Additional，继续使用既有军令授予、来源有效性、受益国回合、普通战斗和存档序列化。行动次数写入已有TurnUses，修改定义参与内容指纹。旧档不需要新的必填字段；进行中战局继续按既有内容身份读取。

未启用新增预设时，范围与行动接口直接走原有路径。新增位置查询复用PlanningScope的空间索引；不放宽输入所有权或校验信任，不添加逐行动Lua脚本。AI普通目标、移动后候选、战略接近范围、主动技能合法目标和客户端射程／攻击目标共用实际射程查询。

跨包升级后先按新内容开局验证定义。双端包及设备验证范围见R 1.0.4发行记录；R 1.0.3及更早版本不支持本接口。
