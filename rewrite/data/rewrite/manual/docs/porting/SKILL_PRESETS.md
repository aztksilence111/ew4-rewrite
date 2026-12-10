# 预设技能：定义、调数值与调用

R 1.0.4新增接口见[战术预设与组合技能](TACTICAL_PRESET_COMPOSITION.md)：10类战术预设可通过presets数组与既有预设及nativeEffects组合成一个技能槽。

包内位置：`assets/rewrite/extension.json`、`assets/rewrite/definitions/skills.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

[全部预设技能总册](PRESET_SKILL_CATALOG.md)汇总新增预设、原版技能、战术接口、主动技能和军令机制；每类均标注调用入口，可直接查阅复制。

这些 API 3 预设适合直接改参数制作技能，包括装备效果、水文学、教官、兵种克制、反击、概率效果和四类负面技能。R 1.0.0 起提供，R 1.0.2 可直接使用。按下面三步完成注册、定义和绑定。

所有百分比直接写整数：`10` 表示10%，`100` 表示100%。省略数值时使用下表默认值。`level` 沿用普通技能实例格式，预设数值不会自动乘等级；不同强度可另建定义。完整可复用文件见 [20项技能与三种调用示例](../../examples/skill-presets/README.md)。

## 从零调用：三步

### 1．在包内入口注册技能文件

打开 APK 内的 `assets/rewrite/extension.json`。把新技能文件的引用加入 `skills` 数组，并保留已有入口与绑定。JSON 中仍按下例填写 `rewrite/...` 路径。

```json
{
  "schema": 1,
  "apiVersion": 3,
  "skills": [
    "rewrite/definitions/my-skills.json"
  ],
  "commanderBindings": "rewrite/definitions/commander-bindings.json"
}
```

### 2．用 preset 定义一个技能

包内文件 `rewrite/definitions/my-skills.json`：

```json
[
  {
    "id": "my.hydrology",
    "nameKey": "水文学",
    "preset": {
      "type": "hydrology"
    }
  },
  {
    "id": "my.instructor",
    "nameKey": "教官",
    "preset": {
      "type": "instructor",
      "trainingDiscountPercent": 10,
      "unitExperienceMultiplier": 2
    }
  }
]
```

`id` 是作者自定的稳定技能ID。`nameKey` 可写中文名称或本包已有文本键；省略时采用预设名称。省略 `descriptionKey` 会按当前参数生成中文说明，修改百分比后说明同步变化；显式提供该字段时由作者维护文字。`kind` 默认 `passive`，预设均为被动。

### 3．绑定后才生效

包内文件 `rewrite/definitions/commander-bindings.json`：

```json
[
  {
    "target": "ew4.commander.1",
    "mode": "append",
    "skills": [
      {
        "id": "my.hydrology",
        "instanceId": "commander.hydrology"
      },
      {
        "id": "my.instructor",
        "instanceId": "commander.instructor"
      }
    ]
  }
]
```

此例给原版拿破仑追加水文学和教官，原有技能保留。换人物只改 `target`；换预设改技能文件的 `preset.type` 与相应参数。定义文件中出现技能不会自动授予任何单位。将领任职后由其部队获得效果，卸任／换将继续走原有绑定与刷新入口。

## 兵种与装备也能调用

入口改用／增加 `unitBindings` 指向兵种绑定文件，`target` 写完整档位ID：

```json
[
  {
    "target": "ew4.unit.fra.line_infantry.0",
    "mode": "append",
    "skills": [
      {
        "id": "my.hydrology",
        "instanceId": "unit.hydrology"
      }
    ]
  }
]
```

只有这个档位得到技能。需要二编／三编时分别添加对应档位。兵种与将领的 `instanceId` 必须不同，分别使用 `unit.`、`commander.` 前缀。

入口增加 `itemBindings` 指向装备绑定文件，例：

```json
[
  {
    "target": "ew4.item.8",
    "replaceLegacyEffect": true,
    "skills": [
      {
        "id": "my.hydrology",
        "instanceId": "hydrology"
      }
    ]
  }
]
```

此例把装备8的旧效果替换为水文学；`false` 则保留旧效果并加上技能。装备实际装到将领上并任职后生效。系统自动把局部实例ID改为 `item.8.hydrology`。消耗品不适合这些被动预设，仍使用 [物品接口的主动 useSkill](ITEM_EFFECTS.md)。

## 装备效果：直接写具名属性，或引用装备ID

`type: equipment` 的两种写法二选一。

```json
{
  "id": "my.supply_flag",
  "nameKey": "行军补给旗",
  "preset": {
    "type": "equipment",
    "equipmentEffects": {
      "movementBonus": 1,
      "fieldHealing": 3,
      "adjacentAttack": 1,
      "fullAttackRolls": true
    }
  }
}
```

| equipmentEffects字段 | 效果 |
| --- | --- |
| movementBonus | 增加本部每回合移动预算，示例1 |
| attackBonus | 本部攻击计算的固定加值，示例2 |
| defenseBonus | 本部防御的固定加值，示例1 |
| fieldHealing | 本方回合结束的野外补给，示例3；沿用原补给的行动／缺粮／地块结算条件 |
| adjacentAttack / adjacentDefense | 距离恰好1格的友军获得攻击／防御固定加值，示例1；随当前位置变化 |
| adjacentHealing | 距离恰好1格的友军在其回合结束恢复生命，示例2 |
| fullAttackRolls | true使所有兵种按满血攻击档位结算，保留当前生命值 |
| targetCategory | 可选来源兵种限制；省略或all作用全部兵种，例如artillery只让炮兵本部产生上述效果 |

光环包含外交友军，排除来源自身、同格其他单位与空中单位。多个来源的固定加值相加，真实装备原光环仍沿原规则结算。绑定在兵种上的军旗也可以生效，无须将领装备槽或旗手技能。

直接引用本Mod的装备定义：

```json
{
  "id": "my.drum",
  "nameKey": "军鼓",
  "preset": {
    "type": "equipment",
    "equipmentItem": "ew4.item.7"
  }
}
```

`ew4.item.7` 为原版军鼓。读取实际 Mod 装备XML及本包 `equipmentSettings/itemBindings` 的数值和类别覆盖；加载时一次解析，原输入纳入内容校验身份。引用的是效果，不赠送物品、不占装备槽、不复制装备授予的其他技能，也不要求原装备的旗手资格。被引用装备须为永久装备，且只包含上表对应效果；经济、消耗品或其他类型会在导入时明确拒绝。使用这些效果组合时直接写 `equipmentEffects` 更方便。

## 全部预设与默认值

| type | 名称 | 参数与行为 |
| --- | --- | --- |
| equipment | 装备效果 | equipmentEffects或equipmentItem；见上表 |
| hydrology | 水文学 | 无参数。渡河按普通地形消耗；海陆转换、禁行、海上运输和山口最低代价保留 |
| instructor | 教官 | trainingDiscountPercent:10，训练各资源消耗减少10%，整数向下取整；unitExperienceMultiplier:2，战斗部队经验翻倍，将领军衔／爵位经验沿用原规则 |
| anti_unit | 兵种克制 | targetCategories必填数组，如["cavalry"]；damageBonusPercent:10；主攻与反击命中任一目标兵种时加伤一次 |
| crossfire | 交叉火力 | counterattackBonusPercent:10；仅实际反击加伤 |
| artillery_close | 炮兵冲锋 | damageBonusPercent:10；炮兵在距离1时主攻或反击加伤 |
| tactical_mastery | 战术精通 | chancePercent:10；主攻结算后概率获得额外攻击，每个本方回合最多成功一次；骑兵歼灭续击优先，额外攻击不补移动力 |
| surprise | 出其不意 | chancePercent:10；本方主动攻击时概率阻止敌方反击 |
| arrogant | 傲慢 | incomingDamagePercent:5，承伤增加5%；targetPriorityBonus:10，敌方AI的合法攻击候选增加10点评分 |
| reckless | 鲁莽 | damageBonusPercent:10，主攻加伤10%；counterattackPenaltyPercent:10，反击伤害降低10% |
| aged | 衰老 | defensePenalty:1；扣除防御加值与护甲合计，最低0；地形／建筑回避规则保留 |
| careless | 疏忽大意 | chancePercent:5；incomingDamagePercent:100，触发时本次承伤增加100%，即翻倍 |

兵种ID使用 `infantry/cavalry/artillery/naval/fort` 或当前Mod的自定义兵种类别；多类别单位命中任一配置类别只计算一次。每种预设只接受本行参数，拼错字段、错用其他预设参数、负数或超范围均拒绝导入。

加伤／承伤／概率／折扣为0—100整数；经验倍数1—10；固定装备加值与防御惩罚0—1000；AI目标评分加值0—10000。两个教官预设取最高折扣与最高经验倍数；同单位多个战术精通取最高概率并共用一次成功额度。其他重复实例按各自效果结算，应使用唯一实例ID控制叠加。

战术精通成功履历写入已有阵营 `turnUses`，随存档保存，在下次该阵营开始回合时清空；读档、反复查询与战斗预览不清额度。预览只对私有随机数副本计算，正式行动才提交随机状态。概率0与100采用确定结果；其余概率使用原战斗随机序列。连击表示重新获得一次手动／AI攻击资格，不递归自动打一遍。

预设与普通 `effects/nativeSkills/nativeEffects`、战役机动／军令等分成不同技能定义，再一起绑定。前端继续使用原技能详情和装备界面。未注册／未绑定时不产生新效果，普通与快进、玩家与AI使用相同规则。

源码回归入口：`dotnet run --project rewrite/Ew4.Verify -- <仓库根> --skill-presets-only`。
