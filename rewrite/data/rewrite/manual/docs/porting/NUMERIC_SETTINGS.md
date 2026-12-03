# 直接编辑装备属性与将领技能数值

本次更新新增 API3 `equipmentSettings` 和 `skillSettings`，面向直接编辑JSON的作者。游戏与作者工程预填实际原值：`rewrite/EquipmentSettings.json` 每款一条，54款覆盖228个实际ID；`rewrite/SkillSettings.json` 每种技能一条，29种技能共36个参数。每行含Id与中文Name，装备另含价格、说明、具名属性及特殊技能引用。入口已注册；旧版宿主不认识这两个字段，需要包含本次更新的新宿主。此说明不表示已打包发行。

```json
{
  "schema": 1, "apiVersion": 3, "emptyTemplates": true,
  "equipmentSettings": "rewrite/EquipmentSettings.json",
  "skillSettings": "rewrite/SkillSettings.json"
}
```

已有入口只合并字段，不覆盖其他配置。两份配置的根均为数组。完整未改原值表、空数组和原空模板都表示沿用原规则，不改变原有效扩展／账户／战局身份。修改后才生效并参与规则指纹；没有实时热加载，仍需重新封包导入。运行时只用已解析的参数及按ID缓存的索引，局内不读取JSON。

## 将领技能

```json
[
  {"Id":4,"Name":"间谍","Multiplier":1.5},
  {"Id":6,"Name":"工程学","Bonus":2},
  {"Id":31,"Name":"攻击战术","Percent":10},
  {"Id":33,"Name":"步兵教学","Gain":1,"Maximum":5}
]
```

Id是原版内部0基技能编号。Name修改界面名称；Multiplier为倍率、Bonus为整数增量、Percent为概率或支付原价的百分比、Gain为教学增量、Maximum为教学上限。只填该技能已支持的字段，不用其他技能的字段凑数。所有技能名、原值、单位及范围见[29种技能对照](../../examples/legacy-skill-parameters/README.md)。倍率范围0～100；Bonus为0～1000整数；其他数值为0～100整数。逐项沿用浮点、取整、双随机数及优先级。

同种原版技能的所有持有者使用统一参数；某位将领需要不同强度时，在`skills`定义独立技能，通过nativeEffects或JSON/Lua实现，再由commanderBindings绑定。此表不自动授予技能。`legacySkillParameters`旧接口继续支持，显式填写的旧参数优先于此表同一项数值；省略项不重置其他数值。防火、领导力、回避忽略及满血攻击次数等未开放为数值的机制，仍按现有规则或独立扩展技能处理。

## 装备

每行描述完整物品；未填写的数值为0，布尔为false，经验倍率为null，价格为0，目标为all。编辑内置完整条目最方便；自行添加精简条目时应填写希望保留的全部属性与价格。

```json
[
  {
    "Id":8,"Name":"战地帐篷","Description":"野外回复6，防御增加2，并获得Lua定义的护卫技能。",
    "LegacyIds":[10801,10802,10803],"Price":250,"TargetCategory":"all",
    "FieldHealing":6,"DefenseBonus":2,
    "Skills":[{"id":"my.ward","instanceId":"ward","level":2}]
  }
]
```

| 字段 | 实际作用 |
| --- | --- |
| Id / LegacyIds | 主物品ID与同款旧ID；同一条对全部ID生效。每个实际ID只能属于一条，所有ID须已在物品基础表定义 |
| Name / Description | 两端物品界面的名称与说明；省略保留原资源文案。图片资源名仍沿用原定义 |
| Price | 指挥部和战局统一的基础售价，沿用商业星级及买卖计算，不另造固定回购价 |
| TargetCategory | all或实际兵种类别；攻击、防御、移动与技能授予沿用现有兵种匹配；其他效果沿用各自原规则 |
| RequiresFlagSkill / Consumable | 是否要求旗手、是否消耗品；旧库存/装卸继续由共用规则校验 |
| AttackBonus / DefenseBonus / MovementBonus | 装备攻击、防御和移动加值，可在同一装备组合 |
| FieldHealing / AdjacentHealing | 野外自身回复、相邻友军回复 |
| AdjacentAttack / AdjacentDefense | 相邻友军攻击、防御支援加值 |
| EconomicBonusPercent | 经济收益的额外百分比；多装备仍取原规则的最高一项 |
| RankExperiencePercent / TitleExperiencePercent | 军衔／爵位经验百分比；null无该效果，0表示明确给0%，200为原经验的200%；装备仍优先于经验技能 |
| Geography / SeaImmunity / FullAttackRolls / FireImmune | 地理学、海上免疫、满攻击次数、防火机制开关 |
| Heal / Morale / TrainNextLevel | 消耗品治疗量、士气none/raise/restore、提升下一训练等级。每个消耗品最多选一种原效果；复合效果用UseSkill |
| Skills / UseSkill | 装备授予的扩展技能列表／消耗品使用技能；均引用已在skills/traits注册的定义，并非Lua文件名 |
| ReplaceLegacyEffect | false保留本条数值效果并叠加技能；true只运行绑定技能，不应用本条的原效果属性 |

整数必须非负且不超过Int32；不支持的字段、重复ID、未知技能、未知物品及无效类别会拒绝导入。此表不创建库存、不自动新增商品位、不增加装备槽；新增物品本体仍在`legacy/items.json`或原XML定义，商品位通过metagame配置。

默认未改的条目继承导入Mod自己的原数值，不会强行把自定义物品重置为原版。改动某一条即将该条完整属性应用到其所有ID。删除配置行不会删除物品，也不迁移库存；删除物品基础定义会破坏旧引用。整款修改保留LegacyIds即可，同一条的数值和Lua技能均保持整组显示为一款；单独修改一个旧ID须先把它从原组LegacyIds移出，再另建独立条目。旧itemBindings中另行声明的独立绑定继续保留独立身份。

`itemBindings`旧接口仍可用，优先于此表设置的数值与目标；同一ID的特殊技能只在一个入口声明，重复技能绑定会报错，不能依赖隐式覆盖。

## Lua特殊效果

先在入口的skills注册定义文件，按现有规则为效果填写script/function；Lua放在包内并在scripts登记或由效果引用。然后在本表Skills或UseSkill引用技能ID。可直接复制[最小装备与消耗品示例](../../examples/equipment-settings/README.md)。

```json
{
  "id":"my.ward","nameKey":"护卫","descriptionKey":"承受普通战斗伤害减少4%。","kind":"passive",
  "effects":[{"event":"combat.modify_incoming_damage","operation":"damage_multiplier","value":1,
    "script":"rewrite/scripts/equipment.lua","function":"ward"}]
}
```

```lua
function ward(ctx)
    return 1 - 0.02 * ctx.level
end
```

ctx.itemId、实例冷却、状态、确定性随机数、预算和失败回滚全部复用[现有Lua接口](RULE_EXTENSIONS.md#4-外置lua后端逻辑)。不能直接写世界对象、加载DLL/SO、读取外部文件或联网。装备主动技能及消耗品目标限制仍遵守[物品接口](ITEM_EFFECTS.md)。

## 维护与验证

仓库数值来源为上述两份Settings.json。`python tools/sync_numeric_defaults.py`生成不可变缺省表与对照说明，避免Core添加JSON库；作者改配置不运行此维护工具。维护者同步后运行两个生成器的`--check`及数值、接口、装备、技能和封包回归。缺省表只作不读取配置时的原版兼容回退，不在局内解析JSON。不扩大CanTrust或脚本可信边界；未知Lua回调、条件依赖及候选失效仍走原回退。
