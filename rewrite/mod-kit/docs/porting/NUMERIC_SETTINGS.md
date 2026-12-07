# 直接编辑装备属性与将领技能数值

包内位置：`assets/rewrite/EquipmentSettings.json`、`assets/rewrite/SkillSettings.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

只改数值时，在 APK 编辑器中打开上面两份 JSON：装备属性改 `EquipmentSettings.json`，将领技能倍率、概率等改 `SkillSettings.json`。包内已经预填原值，通常只需改对应几行，再保存并签名安装。

- `EquipmentSettings.json`：每款装备一条，54 款覆盖 228 个实际 ID。每行含 Id、中文 Name、价格、说明、具名属性及特殊技能引用。
- `SkillSettings.json`：每种技能一条，29 种技能共 36 个参数。每行含 Id、中文 Name 及该技能实际支持的参数。

入口已在 R 1.0.2 中注册，使用 API 3。改好对应条目后保存 APK、签名安装，重启时生效。

## 入口配置

```json
{
  "schema": 1, "apiVersion": 3, "emptyTemplates": true,
  "equipmentSettings": "rewrite/EquipmentSettings.json",
  "skillSettings": "rewrite/SkillSettings.json"
}
```

- 已有入口只合并字段，不覆盖其他配置。
- 两份配置的根都是数组。
- 完整未改的原值表、空数组和原空模板都表示沿用原规则，不改变原有效扩展、账户或战局身份。
- 修改会参与规则指纹；保存并签名安装后，重新启动游戏读取。
- 运行时只用已解析的参数及按 ID 缓存的索引，局内不读取 JSON。

## 将领技能

```json
[
  {"Id":4,"Name":"间谍","Multiplier":1.5},
  {"Id":6,"Name":"工程学","Bonus":2},
  {"Id":31,"Name":"攻击战术","Percent":10},
  {"Id":33,"Name":"步兵教学","Gain":1,"Maximum":5}
]
```

字段含义：

| 字段 | 作用 | 范围 |
| --- | --- | --- |
| Id | 原版内部 0 基技能编号 | 必须存在 |
| Name | 界面显示的名称 | — |
| Multiplier | 倍率 | 0～100 |
| Bonus | 整数增量 | 0～1000 |
| Percent | 概率或支付原价的百分比 | 0～100 |
| Gain | 教学增量 | 0～100 |
| Maximum | 教学上限 | 0～100 |

只填该技能已支持的字段，不要用其他技能的字段凑数。所有技能名、原值、单位及范围见[29 种技能对照](../../examples/legacy-skill-parameters/README.md)。逐项沿用浮点、取整、双随机数及优先级。

使用规则：

- 同种原版技能的所有持有者共用一套参数。
- 某位将领需要不同强度时，在 `skills` 里定义独立技能，通过 nativeEffects 或 JSON/Lua 实现，再用 commanderBindings 绑定。这张表不会自动授予技能。
- `legacySkillParameters` 旧接口继续支持；显式填写的旧参数优先于本表同一项，省略项不会重置其他数值。
- 防火、领导力、回避忽略及满血攻击次数等尚未开放为数值的机制，仍按现有规则或独立扩展技能处理。

## 装备

每行描述一件完整物品。未填写的数值为 0、布尔为 false、经验倍率为 null、价格为 0、目标为 all。编辑内置完整条目最方便；自行添加精简条目时，要写全希望保留的属性和价格。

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
| Id / LegacyIds | 主物品 ID 与同款旧 ID；同一条对全部 ID 生效。每个实际 ID 只能属于一条，所有 ID 须已在物品基础表定义 |
| Name / Description | 两端物品界面的名称与说明；省略保留原资源文案。图片资源名仍沿用原定义 |
| Price | 指挥部和战局统一的基础售价，沿用商业星级及买卖计算，不另造固定回购价 |
| TargetCategory | all 或实际兵种类别；攻击、防御、移动与技能授予沿用现有兵种匹配，其他效果沿用各自原规则 |
| RequiresFlagSkill / Consumable | 是否要求旗手、是否消耗品；旧库存/装卸继续由共用规则校验 |
| AttackBonus / DefenseBonus / MovementBonus | 装备攻击、防御和移动加值，可在同一装备组合 |
| FieldHealing / AdjacentHealing | 野外自身回复、相邻友军回复 |
| AdjacentAttack / AdjacentDefense | 相邻友军攻击、防御支援加值 |
| EconomicBonusPercent | 经济收益的额外百分比；多装备仍取原规则的最高一项 |
| RankExperiencePercent / TitleExperiencePercent | 军衔/爵位经验百分比；null 无该效果，0 表示明确给 0%，200 为原经验的 200%；装备仍优先于经验技能 |
| Geography / SeaImmunity / FullAttackRolls / FireImmune | 地理学、海上免疫、满攻击次数、防火机制开关 |
| Heal / Morale / TrainNextLevel | 消耗品治疗量、士气 none/raise/restore、提升下一训练等级。每个消耗品最多选一种原效果；复合效果用 UseSkill |
| Skills / UseSkill | 装备授予的扩展技能列表／消耗品使用技能；都引用已在 skills/traits 注册的定义，不是 Lua 文件名 |
| ReplaceLegacyEffect | false 保留本条数值效果并叠加技能；true 只运行绑定技能，不应用本条的原效果属性 |

限制与边界：

- 整数必须非负且不超过 Int32；不支持的字段、重复 ID、未知技能、未知物品及无效类别会拒绝导入。
- 这张表不创建库存、不自动新增商品位、不增加装备槽。新增物品本体仍在 `legacy/items.json` 或原 XML 定义，商品位通过 metagame 配置。
- 默认未改的条目继承导入 Mod 自己的原数值，不会把自定义物品重置为原版。
- 改动某一条，会把该条完整属性应用到它的所有 ID。
- 删除配置行不会删除物品，也不迁移库存；删除物品基础定义会破坏旧引用。
- 整款修改保留 LegacyIds 即可，同一条的数值和 Lua 技能整组显示为一款。单独修改一个旧 ID 时，先把它从原组 LegacyIds 移出，再另建独立条目。
- 旧 `itemBindings` 里另行声明的独立绑定继续保留独立身份。

`itemBindings` 旧接口仍可用，优先于这张表设置的数值与目标。同一 ID 的特殊技能只能在一个入口声明，重复技能绑定会报错，不能依赖隐式覆盖。

## Lua 特殊效果

1. 先在入口的 skills 注册定义文件，按现有规则为效果填写 script/function。
2. Lua 放在包内，并在 scripts 登记或由效果引用。
3. 在本表的 Skills 或 UseSkill 引用技能 ID。

可直接复制[最小装备与消耗品示例](../../examples/equipment-settings/README.md)。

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

ctx.itemId、实例冷却、状态、确定性随机数、预算和失败回滚全部复用[现有 Lua 接口](RULE_EXTENSIONS.md#4-外置-lua-后端逻辑)。不能直接写世界对象、加载 DLL/SO、读取外部文件或联网。装备主动技能及消耗品目标限制仍遵守[物品接口](ITEM_EFFECTS.md)。

## 维护与验证

- 仓库数值来源就是上面两份 Settings.json。
- `python tools/sync_numeric_defaults.py` 生成不可变缺省表与对照说明，避免 Core 引入 JSON 库；作者改配置时不需要运行这个维护工具。
- 维护者同步后运行两个生成器的 `--check`，以及数值、接口、装备、技能和封包回归。
- 缺省表只在没有读取配置时提供原版兼容回退，不在局内解析 JSON。
- 不扩大 CanTrust 或脚本可信边界；未知 Lua 回调、条件依赖及候选失效仍走原回退。
