# 多兵种属性、主副兵种与结算函数

包内位置：`assets/rewrite/unit-types.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这个接口让一个单位拥有多个主兵种和零个或多个副兵种，并分别控制星级与克制如何合并。API 3 新增，通过 `rewrite/extension.json` 的 `unitTypes` 引用。

适用范围：R 0.2.53 起支持，0.2.52 及更早版本不支持。未配置的 Mod 保持单兵种规则。

基本概念：

- 一个单位允许一个或多个主兵种，以及零个或多个副兵种，总计最多 32 种。
- 默认主兵种沿用原 `category`。
- 各主类的适用加成保留，副类再追加技能、装备加成。同一件通用装备只算一次。
- 海陆通行、招募位置、运输、要塞固定等结构规则独立按物理模板判定，多个主类不会自动更改它。

## 接入示例

`rewrite/extension.json`：

```json
{"schema":1,"apiVersion":3,"unitTypes":"rewrite/unit-types.json"}
```

`rewrite/unit-types.json`：

```json
{
  "schema":1,
  "profiles":{
    "ew4.unit.fra.light_infantry.0":{
      "secondaryTypes":["cavalry"],
      "stars":{"mode":"primary"},
      "counters":{"mode":"max"},
      "counterScope":"matched"
    }
  }
}
```

这个例子保留原步兵主类，追加骑兵副类。星级读主类，技能和装备适用步骑两类。只克制步兵的攻击直接按步兵分支结算，只克制骑兵的也一样；同时命中则取最高分支。

## 主、副类别与物理模板

| profile 字段 | 意义 |
| --- | --- |
| `primaryTypes` | 主类别数组，允许多个，不得为空或重复 |
| `primaryType` | 单主类简写，与 `primaryTypes` 互斥 |
| 省略主类字段 | 主类为原 `category`，不从副类列表猜测 |
| `secondaryTypes` | 副类别数组，不得与主类重复 |
| `types` | 追加属性的简写列表；未列为主类的属性作为副类，不与 `secondaryTypes` 重复登记 |
| `physicalCategory` | 可选原五类物理模板，省略保留原 `category` |
| `categoryEffects` | `stack` 默认使主、副类技能装备生效；`primary` 仅所有主类生效 |

多个主兵种的写法：

```json
{
  "primaryTypes":["infantry","cavalry"],
  "secondaryTypes":["artillery"],
  "stars":{"mode":"primary"},
  "primaryStars":{"mode":"sum"},
  "counters":{"mode":"primary"},
  "primaryCounters":{"mode":"max"}
}
```

这个例子保留原物理模板，两项主类加成保留，再追加炮兵效果。攻击星级把两个主类相加，克制只在主类中取高。副类是否参与星级和克制，分别设置。

## 独立合并函数

| 函数 | 默认 | 范围 |
| --- | --- | --- |
| `stars` | `primary` | 所有属性的将领攻击／反击星级 |
| `primaryStars` | `max` | `stars.mode=primary` 时多个主类之间的星级 |
| `counters` | `primary` | 承伤单位的类别伤害分支，反击与普通溅射同样适用 |
| `primaryCounters` | `max` | `counters.mode=primary` 时多个主类之间的分支 |

- `stars/counters` 可选 `primary/max/weighted/sum`；两项主类函数可选 `max/weighted/sum`。
- `max` 取最高，`weighted` 归一化加权平均，`sum` 直接相加。
- 加权示例：`"stars":{"mode":"weighted","weights":{"infantry":3,"cavalry":1}}`。
- 每个参与函数的类别须有有限、严格大于零的权重；拒绝缺项、未知键、零或负数。
- 主类函数只填主类权重，全部属性函数填写全部类别。
- `starRounding` 可选 `floor`（默认）、`nearest`（半数向上）、`ceiling`。只对最终星级取整，不截五星，超出受支持整数范围会报错。

### counterScope 的两种语义

- `matched`（默认）：只合并本次存在非中性基础倍率或命中分类技能的属性。只克制一个属性时不混入其他中性分支。没有命中时，普通伤害只算一次。
- `all`：把所选主类/全部属性分支都纳入，包括中性分支。

数值示例：10 点基础伤害的两个分支分别为 15、20 时，`max=20`，等权 `weighted=17.5`，`sum=35`，最终伤害按原规则截为整数。

**相加针对完整分支伤害**，不是只相加倍率的增益部分。`all+sum` 会让中性类别也贡献一次基础分支，作者要据此平衡。

同一属性上的多件装备、多个技能先按原规则叠加，随后合并各属性分支。单位的基础倍率和分类技能在同一分支计算，避免把不同类别的最大值分别抽出后相乘。无类别限定的通用伤害效果在合并后只执行一次；同一条效果条件列多个属性时，每个命中分支分别执行。

## 新类别与将领能力栏

原属性为 `infantry/cavalry/artillery/naval/fort`。新类别须带命名空间，对应能力由 [commanderAbilities](COMMANDER_ABILITIES.md) 声明，并在同一个 extension 清单引用。

```json
{
  "schema":1,
  "types":{
    "my.motorized":{"nameKey":"摩托化","ability":"my.motorizedCommand","damageCategory":"cavalry"}
  },
  "profiles":{
    "ew4.unit.fra.light_infantry.0":{
      "secondaryTypes":["my.motorized"],
      "stars":{"mode":"max"},
      "counters":{"mode":"max"}
    }
  }
}
```

- `ability` 必须为原五类能力或本 Mod 已声明的能力。
- 不同属性可以独立绑定能力；两属性绑定同一能力时，`sum` 会按两个属性贡献两次该值。
- 多属性 profile 的星级规则替代旧的 `commanderAbilities.units` 单项绑定，未配置 profile 沿用原绑定。
- 攻击者 `damage_multipliers` 存在新属性 ID 时优先使用该值，否则读取该属性的 `damageCategory`。此回退只解释倍率，不自动授予回退类别的技能或通行行为。省略回退则使用新 ID；所有可能攻击者都须有相应倍率，否则导入拒绝。

## 技能、Lua、筛选与保存

识别属性集合的地方：

- 技能 `sourceCategories/targetCategories`
- 装备目标、消耗品
- 事件 `unit_count.category`
- 分层目标类别
- 通用战术接收/指令选择及 AI 战术筛选

一支部队不会按类别数量重复计数。原生步骑炮攻击上下限技能按类别叠加；忽略闪避等布尔能力任一适用即生效。海陆运输、要塞固定等结构判定沿用物理模板。

分类攻击用 `combat.modify_damage` 的 `when.targetCategories`；分类防护用 `combat.modify_incoming_damage` 的 `when.sourceCategories`。同一类的效果先叠加，多类结果按承伤单位函数合并。普通被动、装备和状态继续使用原绑定接口。

伤害 Lua 回调提供 `ctx.source.types/ctx.target.types`、`primaryTypes`，并保留物理 `category`；`primaryType` 是主类数组第一项的简写。分支回调还提供 `ctx.targetType`（攻击属性）或 `ctx.sourceType`（防护属性）。作者可以继续用现有受限 Lua 函数定义每类具体效果，再交给配置函数合并。

配置参与规则指纹；账户保存新能力，战局和模板保存完整类别、主副关系、权重与函数。旧单类存档不会自动套用新规则。配置变化后保存回 APK 后签名安装，在新开局检查完整类别关系；已有战局按[进度继承](SAVE_PROGRESS.md)校验。Windows 与 Android 共用核心，分别检查目标设备的显示和操作。

可运行源码见[多兵种示例](../../examples/unit-types/README.md)。
