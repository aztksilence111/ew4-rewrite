# 技能、特性与胜负规则扩展（API 1/2/3）

包内位置：`assets/rewrite/extension.json`、`assets/rewrite/definitions/skills.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这是 rewrite 的规则扩展总入口。想加新技能、兵种特性、被动光环、持续状态或自定义胜负条件，都从这里开始。

先按需要选版本：

- **API 1**：自定义技能、特性、绑定、外置 Lua、自定义胜负规则的基础能力。
- **API 2**：增加地块目标、召唤、传送、范围效果、持续状态、移动力和军费/外交等通用操作。
- **API 3**：增加被动回合事件、友军光环、最大生命/射程/免粮/地形移动、士气、原生效果组合与条件式 `when`。

`rewrite/extension.json` 使用 `schema:1 / apiVersion:1、2 或 3`。API 1 继续兼容；使用 API 2、API 3 的新字段要分别声明对应版本。电脑与 Android 共用 C# 加载器和 MoonSharp Lua 解释器，做好离线包后两端都能导入，不需要服务器。

原 APK 的 SO、DEX、DLL 不能作为这里的脚本执行；需要把行为移植到下面的事件和操作。

**路径提醒**：下文 `rewrite/definitions/skills.json` 是 **Mod 包内部路径**。源码仓库同名的顶层 `rewrite/` 是项目目录，两者不是同一层。不要把扩展放进 `client/` 或工具的 `data/`。

## 按用途选择接口

R 1.0.0 起，API 3 的 `preset` 提供十二类可读技能预设，也可引用装备效果。数值使用具名参数，百分比直接写整数；按[三步调用](SKILL_PRESETS.md)完成定义与绑定，全部类型、参数和调用方式见[技能总册](PRESET_SKILL_CATALOG.md)。

- 2026-12-01 API 3：新增[原版效果组合](NATIVE_SKILL_COMPOSITION.md)。被动技能的 `nativeEffects` 可拼接原版 40 种类型，其中 29 种可独立调参；无需 Lua，可绑定将领、部队或装备。
- 2026-11-02 API 3：被动回合事件可施加/移除状态，支持友军光环；增加最大生命、最大射程、免粮、忽略普通地形消耗及士气操作，兵种/距离/地形/建筑条件可直接写 JSON `when`，复杂逻辑可选 Lua。见下文及[最小示例](../../examples/passive-auras/README.md)。须使用包含此次实现的新客户端；旧版即使支持其他 API 3 功能，也可能拒绝新操作。
- 2026-10-22 增补：[局外配置与战役说明](METAGAME_AND_BRIEFING.md)，API 2 的 `metagame` 支持初始资源、商品位/库存及刷新恢复条件；`stageIntroPresentation` 支持任务窗口布局和目标文字，实际目标沿用胜负规则。
- 上将名额：API 2 的 `deploymentLimits` 引用 JSON，支持全局默认与指定剧本覆盖；不配置保持当前限制，见[上将名额模板](../../examples/deployment-limits/README.md)。
- 编制数量：API 2 的 `formationCounts` 引用 JSON（`schema:1`、`profiles` 按完整兵种档位 ID 设置 1–99 的整数），服务端校验后在 catalog 返回，超过三编显示士兵图标 × 数字。空配置保持原版数量，实际战斗属性仍由兵种数据定义；见[模板和边界](../../examples/formation-counts/README.md)。
- 物品与装备：API 2 的 `itemBindings` 复用本指南的技能、事件和 Lua，支持保留/替换原效果、装备主动/被动技能及消耗品使用效果，见[物品接口](ITEM_EFFECTS.md)及[模板](../../examples/item-effects/README.md)。
- 将领专属台词：`apiVersion:2` 的 `commanderDialogues`，见[字段、条件规则及可打包模板](../../examples/commander-dialogues/README.md)。killRules 支持目标将领、兵种、剧本、回合、血量条件、概率和固定/随机选句；未配置时保持原喊话行为，占领、退场数组仅预留。
- 原版技能参数：`apiVersion:2` 的 `legacySkillParameters`，可调倍率、概率、移动/攻击加成、折扣、经验/经济及七种教学数值，见[完整字段、范围和可打包模板](../../examples/legacy-skill-parameters/README.md)。这只调整原版机制的数值；同 ID 的完整扩展定义仍优先替换原机制。未配置时保留旧规则和存档指纹；旧引擎需要升级后才识别该字段。
- 2026-10-21 增补：[多阶段胜负与结算界面](VICTORY_MODDING.md)，复用 `victory_rules` 动态更新，新增 `victoryPresentation` 布局及数据/命令绑定。
- 2026-10-21 增补：[剧本条件、直接结果与多按钮弹窗](SCENARIO_EVENTS.md)，入口 `scenarioEvents`，包括资源、城市、死亡、回合、阵营、组合条件及 Lua。

## API 3 被动光环、属性与条件

以下事件支持 `apply_status` 和 `remove_status`：

`turn.start`、`turn.end`、`scenario.start`、`unit.recruited`、`unit.move_end`、`unit.captured`、`combat.after`、`unit.damaged`、`unit.destroyed`。

范围由 `scope`、`radius`、`relation` 选择。施加和移除状态的操作写在技能中，状态定义不能递归施加或移除状态。API 3 新开局完成本方回合初始化后执行首个 `turn.start`；读档从保存状态继续，已经发生的事件不重放。

被动回合事件可以给周围单位施加状态，下面这个例子不需要 Lua 或额外兵种标签：

```json
{"event":"turn.start","operation":"apply_status","status":"my.support",
 "duration":2,"value":1,"scope":"area","radius":1,"relation":"ally",
 "when":{"targetCategories":["infantry"]}}
```

光环规则：

- 按触发时位置取样，默认包含自身；加 `when.minDistance:1` 则排除来源同格。
- 盟友按外交关系判断。
- duration 按受益方回合结束递减：1 会在当前回合结束到期，2 可覆盖之后的敌方行动。
- 不同来源的同 ID 状态遵守 stacking，默认 refresh 不重复叠加。
- 移动后要实时跟随的持续光环，需要另行定义移动事件与清理策略。

| event | operation | 语义 |
| --- | --- | --- |
| unit.attributes | max_health_add | 整数增减有效最大生命；最终至少 1 |
| unit.attributes | range_add | 整数增减普通攻击/反击最大射程；最终不得小于兵种最小射程 |
| unit.attributes | food_exempt | value:1 免本单位回合粮耗，并沿用后勤的缺粮士气豁免；0 不提供此效果 |
| unit.attributes | ignore_terrain | value:1 按基础陆地代价移动；保留禁行、山口最低代价、渡河/上下船及海陆限制 |
| 上述普通事件或 skill.activate | morale | 整数 -3～1，设定士气基线，沿用原三回合持续/领导力/局部惩罚/缺粮结算；支持范围；设定值不乘状态层数 |

属性效果放在被动技能或状态里，固定整数，不用 Lua。多层状态的加值乘层数，布尔效果任意一项为 1 即生效。兵种、将领、装备及状态组合后计算；更换将领、状态刷新/移除/到期、招募/召唤/事件生成与存读档共用有效值。基础兵种表不会被改写。生命上限变化保留缺失生命量，下降最低保留 1 HP；重复刷新不会加血。最大生命和最大射程同步给战斗、AI 及客户端状态。原无扩展属性存档仍可读。

### 条件 when

每条效果可加可选 `when`，各字段之间是 AND；数组内是 OR，省略或空数组表示不限制。未匹配时跳过该效果，不运行脚本，也不修改脚本计数。

| when 字段 | 值 |
| --- | --- |
| sourceCategories / targetCategories | 兵种 category 数组，如 infantry/cavalry/artillery/naval/fort 或自定义类别 |
| sourceTerrains / targetTerrains | 实际 DefenseTerrain 数组，原版为 land/sea/plant/forest/desert/hill/mountain |
| sourceBuildings / targetBuildings | 实际 BuildingKind 数组，如 city/farmland 或 Mod 自定义建筑 |
| sourceInBuilding / targetInBuilding | true 要求有建筑；false 要求无建筑，工事与建筑区分 |
| minDistance / maxDistance | 非负整数，包含边界；实际六角格距离 |

来源与目标的方向：

- 普通事件的 source 是技能来源，target 是每个实际受影响单位；cell 技能的位置条件指向落点。
- 伤害修正的 source 是伤害发起方，target 是被攻击方。
- incoming 修正的 source 是承伤方，target 是伤害发起方；反击同样按实际双方判定。
- 纯 `unit.attributes`/`movement.modify` 查询只允许稳定的兵种条件，位置条件会在导入时拒绝。

例：对骑兵增伤 25%。

```json
{"event":"combat.modify_damage","operation":"damage_multiplier","value":1.25,
 "when":{"targetCategories":["cavalry"]}}
```

例：平原上的部队在距离 2 攻击城市驻军时增伤 25%。

```json
{"event":"combat.modify_damage","operation":"damage_multiplier","value":1.25,
 "when":{"sourceTerrains":["land"],"targetBuildings":["city"],"minDistance":2,"maxDistance":2}}
```

复杂条件仍可选 Lua。战斗回调新增 `ctx.distance`、source/target 的 `terrain/building/buildingLevel/installation/cell`、`morale/maximumRange/maxHealth`，都来自实际战斗位置，反击双方自动互换。直接调用无地图的纯战斗时没有位置数据，distance 仍可用。战斗查询仍无可写世界，round=0，返回的 state 不保存。

完整演示见[被动光环示例](../../examples/passive-auras/README.md)。源码专项：`dotnet run --project rewrite/Ew4.Verify -- <仓库根> --passive-interfaces-only`。

## 1. 最小入口与目录

```text
APK 内的 assets/
  rewrite/
    extension.json
    definitions/
      skills.json
      traits.json
      unit-bindings.json
      commander-bindings.json
      victory-rules.json
    scripts/abilities.lua
    presentation/layout.json
    presentation/icons/repair.png
```

扩展入口示例：

```json
{
  "schema": 1,
  "apiVersion": 1,
  "skills": ["rewrite/definitions/skills.json"],
  "traits": ["rewrite/definitions/traits.json"],
  "unitBindings": "rewrite/definitions/unit-bindings.json",
  "commanderBindings": "rewrite/definitions/commander-bindings.json",
  "victoryRules": "rewrite/definitions/victory-rules.json",
  "presentation": "rewrite/presentation/layout.json",
  "scripts": ["rewrite/scripts/abilities.lua"]
}
```

- 除 schema/apiVersion 外都可省略；未提供入口时完全沿用原规则。
- 所有引用路径从包根开始，大小写精确匹配，必须以 `rewrite/` 开头。
- 只支持 JSON、Lua、PNG，不接受 `..`、反斜线或绝对路径。
- JSON 单文件不超过 2 MiB；拒绝重复键、未知字段和过深结构。不要靠猜字段来启用功能。

`skills` 和 `traits` 指向定义数组，使用同一结构与注册表。`scripts` 用于显式预载脚本，尤其是仅被 BTL 的 VICT 引用的脚本；技能和 JSON 胜利条件直接引用的脚本也会自动预载。脚本语法、模块初始化预算及处理函数是否存在，会在加载时检查。

## 2. 技能定义与兵种特性

```json
[
  {
    "id": "my.repair", "nameKey": "name_my_repair", "descriptionKey": "desc_my_repair",
    "icon": "rewrite/presentation/icons/repair.png",
    "kind": "active", "target": "self", "range": 0,
    "cooldown": 2, "endsAction": false,
    "cost": {"money": 3, "industry": 2, "food": 1},
    "effects": [{"event": "skill.activate", "operation": "heal", "value": 12}]
  },
  {
    "id": "my.anti_fort", "nameKey": "攻坚", "descriptionKey": "对指定特性目标提高伤害",
    "kind": "passive",
    "effects": [{"event": "combat.modify_damage", "operation": "damage_multiplier",
                 "value": 1.25, "targetTag": "my.armored"}]
  },
  {"id": "my.armored", "nameKey": "装甲", "descriptionKey": "自定义兵种标签", "kind": "tag"}
]
```

| 字段 | 语义与默认值 |
| --- | --- |
| id | 跨定义唯一、最长 128 字符，含点；字符为 ASCII 字母/数字/点/下划线/横线。推荐使用作者命名空间 |
| nameKey / descriptionKey | 当前文字表键；查不到时按原字符串显示，所以也可以写直接文本。字体仍由 rewrite 统一绘制 |
| icon | 可选 PNG，最大 4 MiB。未指定显示信息图标。图标经包版本资源地址加载 |
| kind | passive 被动；active 主动；tag 仅用于分类和描述。tag 不自动执行 effects |
| target / range | 主动技能 self/ally/enemy；默认 self、距离 1。ally 包含己方及同阵营，enemy 包含可被主动挑衅的中立；距离按六角格计算，不自动检查视线 |
| cooldown | 非负整数，按完整回合 Round 计时，默认 0。同一实例一回合最多一次，即 0 也不能在当回合无限重复 |
| endsAction | 默认 true；使用后消耗该单位行动和剩余移动。false 仍受单位已行动、回合和冷却限制 |
| cost | money/industry/food，默认均 0；必须非负。执行前后端检查资金并扣除 |
| effects | 有序效果数组，默认空；每个效果独立执行 |
| targetTag | 可选，对方 profile 的 traits 必须含此 ID 才执行该效果；不读取贴图或名称判断兵种 |

同一 ID 可以引用多次，用 instanceId 区分等级/冷却/状态。兵种原特性可以绑定：`no_retaliation`、`line_splash`、`siege_gun`、`coastal_gun`、`consumed_on_attack`、`ai.rocket`、`ai.direct_artillery`、`ai.counter_mounted`。自定义标签先以 `kind=tag` 注册；标签不会仅凭名称产生行为。

### 支持的事件与操作

| event | operation | 执行位置 |
| --- | --- | --- |
| combat.modify_damage | damage_multiplier / damage_add | 发起伤害的一方，被动修正每次伤害；反击同样经过此入口 |
| combat.counterattack | counterattack | 进攻方限制对方能否反击，0 禁止，1 保留原资格；不能强制已死或原本不合格的目标反击 |
| combat.attack_count | attack_count_add | 进攻方的伤害取样次数追加，不是新增可点击攻击次数 |
| scenario.start | heal / money / industry / food | 新局初始化后，每个持有技能的初始单位各执行一次 |
| turn.start / turn.end | heal / money / industry / food | 该单位所属方开始/结束回合 |
| unit.move_end / unit.captured | heal / money / industry / food | 移动完成；目的格归属变化后的移动单位 |
| combat.after | heal / money / industry / food | 参战且仍存活的单位，战斗结算后 |
| unit.recruited | heal / money / industry / food | 客户端共享事务中新出现的单位，包括玩家及 AI 招募/事件生成 |
| unit.damaged / unit.destroyed | heal / money / industry / food | 客户端共享事务的伤害/死亡通知；死亡可读取死亡前来源，但 heal 不会复活 |
| skill.activate | heal / damage / money / industry / food | 后端验证通过的主动技能实例 |

效果 value 默认 1，必须为有限非负数；heal/damage/资源操作取整。heal 封顶最大生命；damage 经过统一死亡处理，包括将领退场、事件及势力存活判定。资源奖励给技能来源的国家；heal/damage 作用于所选目标。

战斗数值修改顺序是 damage_multiplier 后 damage_add，不跟随 effects 中跨操作的排列；同类效果按绑定和数组顺序处理。最终值必须在 0～Int32.MaxValue 之间，越界拒绝事务。

伤害与死亡始终以后端结算为准，界面只能发出请求。自定义伤害也不能让已被主动攻击杀死的受击方反击。没有声明的事件/操作会拒绝导入；API 2 提供下文受校验的召唤等操作，仍不提供任意世界对象写入、改建造资格或替代 AI 规划的 Lua 接口。

## 3. 绑定单位与将领，移除四技能限制

兵种绑定：

```json
[
  {"target": "ew4.unit.fra.heavy_artillery.1", "mode": "append",
   "traits": ["my.armored"],
   "skills": [{"id": "my.repair", "instanceId": "unit.repair", "level": 2, "order": 0}]}
]
```

将领绑定：

```json
[
  {"target": "ew4.commander.1", "mode": "replace", "skills": [
    {"id": "my.anti_fort", "instanceId": "commander.siege", "level": 1, "order": 1, "x": 0, "y": 0},
    {"id": "my.repair", "instanceId": "commander.repair", "level": 3, "order": 0, "x": 0, "y": 28}
  ]}
]
```

目标 ID 从当前 Mod 的 `legacy/units.json.units`、`legacy/commanders.json.commanders` 读取，不能用显示名称替代。旧完整目录仍使用 profiles/commanders；原格式将领编号、国家兵种编号都不等于本接口的完整 ID。

规则：

- `append` 追加，`replace` 替换该目标技能列表，`remove` 按 instanceId 移除。traits 按 ID 操作；将领没有 traits 绑定字段。
- 将领技能数量不固定；未配扩展时沿用原四格。level 为正整数，order 控制显示排序，缺省分别为 1 和 0；排序不改变后端效果执行顺序。
- instanceId 必填，最长 64，不含 `/`；同一单位的兵种技能和已任命将领技能合并后不得重复。建议分别用 `unit.`、`commander.` 前缀。原将领槽 ID 从 `legacy.0` 起。
- x/y 必须同时出现且为有限数；单位是原版 568×320 逻辑界面像素，由前端整体缩放。只在 positioned 模式使用。
- 新旧技能可以混用。原技能引用为 `ew4.skill.0`～`ew4.skill.39`。要替代原效果，用同 ID 注册定义；对应的原生技能判定及经验/继承加成会停用，再执行扩展定义，不是在原效果上再叠一次。
- 旧 XML 四技能字段仍用于兼容原包；超过原格式的数量和布局写在绑定 JSON 里。源 SO 中的未知技能不会被自动解释，须自行定义并绑定。
- 移植原 XML 的技能 40 等新原生编号：先在作者副本把该 skill 字段设为 -1，再注册如 `my.skill40` 的定义及 Lua，按将领完整 ID 绑定；不能保留旧解析器不支持的编号并期待加载后补救。

### 自定义显示位置

presentation 引用的 JSON：

```json
{
  "commander": {"mode": "grid", "columns": 2, "gap": 4, "iconSize": 19, "maxHeight": 74},
  "unit": {"mode": "list", "columns": 1, "gap": 4, "iconSize": 19, "maxHeight": 130}
}
```

- 键只支持 commander/unit。
- mode 为 list/grid/positioned；columns 1～16，gap 0～32，iconSize 12～64，maxHeight 40～400。
- 可选 left/top/width/height 覆盖容器位置与尺寸，范围分别为 0～560 / 0～300 / 40～560 / 20～300。设置 height 时也作为最大高度。
- 位置相对于弹窗内容区；不要覆盖肖像、属性或确认按钮，需在手机横屏验证。
- list 使用单列；grid 按 columns；positioned 按每个技能的 x/y 并提供滚动范围。
- 将领默认容器 74px，高度变更可显式指定 height。

兵种信息窗预留标签/技能列表及说明入口；主动技能显示在底部工具栏，图标可横向滚动，执行前显示目标和费用。AI 会应用相同被动规则，**本版本 AI 不会主动选择自定义主动技能**。

## 4. 外置 Lua 后端逻辑

在 effect 上同时填写 script 和 function，用脚本返回的数替代该效果的 value：

```json
{"event": "skill.activate", "operation": "heal", "value": 12,
 "script": "rewrite/scripts/abilities.lua", "function": "repair"}
```

```lua
function repair(ctx)
    local uses = (ctx.state.uses or 0) + 1
    return { value = ctx.value * ctx.level, state = { uses = uses } }
end

function anti_fort(ctx)
    if ctx.target.category == "fort" then return 1.5 end
    return 1
end
```

| ctx 字段/调用 | 可读内容 |
| --- | --- |
| event / level / round / value | 事件名、实例等级、回合、当前值。数值修正事件 round=0，value 为当前累计伤害/次数；普通事件 value 为本 effect.value |
| source / target | health、maxHealth、category、profile、atSea；`ctx.target:has_tag("my.armored")` 查 profile 标签。缺少来源时为空表 |
| sourceId / targetId | 普通事件和主动技能的单位 ID；数值修正及胜利检查为 nil |
| state | 此单位/此技能实例的已保存整数字典；首次为空 |
| `ctx:random(bound)` | 0～bound-1，bound 为 1～Int32.MaxValue 整数，使用后端确定性随机序列 |
| `ctx:cell(index)` | 绝对格 ID；返回 id/owner/camp/kind/level/objective/active/sea 快照；越界拒绝 |
| `ctx:unit(id)` | 单位不存在返回 nil；否则为 source 类型字段加 id/owner/cell/camp |
| `ctx:faction(id)` | 不存在返回 nil；否则 id/camp/defeated/human/money/industry/food |
| playerCamp | 仅胜利检查提供玩家阵营 |

`cell/unit/faction` 仅在带 world 的普通事件及胜利检查可用，伤害取样/反击资格/次数修正中不可用。快照修改不会改写世界；要改变实际值，需返回允许的 effect 操作结果。

每次执行创建新 VM；Lua 全局变量不跨调用保留。返回 number，或 `{value=number,state={uses=1}}`；胜利条件也允许 boolean。

- 普通事件返回的 state 合并保存到 `WorldState.ExtensionState[单位ID/实例ID/键]`，随战局保存。
- 数值修正和胜利查询是无状态计算，返回 state 不落盘。
- state 最多 128 个整数键值，键长 1～64 且不含 `/`，数值绝对值不超过 2^53-1。
- `ready` 是冷却保留键，请用自己的键名。

每个脚本不超过 256 KiB；模块初始化和处理函数合用 200000 条 VM 指令预算。没有文件、网络、系统或 CLR 对象接口；禁用 load/require、math.random/randomseed 及部分原生批量字符串函数。Lua 标准库并非完整开放，不要依赖 string.rep/format/gsub 或 table.concat。指令预算不是进程级内存配额，避免构造巨型字符串/表。运行异常会使当前动作不提交，原资金和原世界保留；修好脚本并保存并签名安装后再试。

## API 2 通用技能

### 入口与新增字段

```json
{
  "schema": 1, "apiVersion": 2,
  "skills": ["rewrite/definitions/skills.json"],
  "statuses": ["rewrite/definitions/statuses.json"],
  "unitBindings": "rewrite/definitions/unit-bindings.json",
  "commanderBindings": "rewrite/definitions/commander-bindings.json",
  "scripts": ["rewrite/scripts/abilities.lua"]
}
```

这些路径按实际文件选择，未使用的字段应省略。`statuses` 是状态定义数组，技能/特性/状态 ID 共用唯一命名空间。

`target` 新增 `cell`，仅主动技能可用。前端从后端提供的 `cells` 中选择坐标；请求为：

```json
{ "op":"skill", "unit":"单位实例ID", "offer":"技能实例ID", "cell":1234, "revision":8 }
```

把示例的单位 ID、技能实例 ID、格号和 `revision` 换成当前响应中的值。地块目标填写 `cell`，单位目标填写 `target`，两种目标分别提交。

| effect 字段 | 默认值与限制 |
| --- | --- |
| scope | `target` 作用于选定单位或选定格上的单位；`source` 作用于施法者；`area` 以所选单位/格为中心选取范围单位。未单独选目标时中心为自身 |
| radius | `area` 专用，0～32，包含中心及距离不超过该值的单位；施法距离由技能的 range 控制，范围可延伸到 range 之外 |
| relation | `any/ally/enemy`，默认 any；相对技能来源单位判断，按当前双边外交。enemy 包含未结盟的中立，伤害或施加状态会触发相应外交 |
| profile | summon 专用，完整 catalog profiles ID，加载时检查存在 |
| status | apply_status/remove_status 专用，引用 statuses 中的 ID |
| duration | apply_status 专用，1～1000 个受影响单位所属方回合结束；不按全图各国轮流行动次数递减 |

`scope/radius/relation` 对治疗、伤害、状态、当前移动力有效。金钱/工业/粮食只能用默认 scope 和 relation，每条效果给来源国家奖励一次，不能按范围单位重复发放。战斗数值和移动上限修正也使用默认 scope 和 relation，按当前参与计算的单位工作。

### 新操作与触发点

| event | 新增 operation | 说明 |
| --- | --- | --- |
| skill.activate | summon / teleport | 仅 active 且 target=cell；默认 scope/radius/relation |
| skill.activate | apply_status / remove_status / movement | 支持单目标、自身和范围 |
| 原有开局/回合/移动/占领/战后/招募/受伤/死亡事件 | damage / movement | 在原 heal 和资源操作之外开放；死亡来源不会被治疗复活 |
| combat.modify_incoming_damage | damage_multiplier / damage_add | 普通战斗伤害的承受方被动修正；此时 ctx.source 是防守方，ctx.target 是伤害来源 |
| movement.modify | movement_add | 被动技能或状态修改移动上限，支持负数，最终下限 0；不自动赠送当前移动力 |

执行细节：

- 效果按数组顺序执行，每条范围效果按单位 ID 的序数顺序固定目标；每个受影响单位分别运行 Lua。
- 每条效果开始时选取目标快照，执行时已不存在的单位跳过。
- 一次主动施法只扣一次资源、写一次冷却、提交一次 revision；任何计算/校验异常都不提交。
- 施法者死亡后不再执行余下的主动效果。

`damage` 是直接扣血，不走普通攻击护甲、减伤、反击或攻击次数；`combat.modify_incoming_damage` 只影响普通战斗伤害。直接致死共用将领退场、死亡事件、势力存活处理。伤害通知不会无限递归触发新的伤害通知。

召唤规则：

- 每条效果固定生成一支部队，`value` 必须为 1；Lua 也必须返回 1。
- 模板取自完整兵种 ID，包含基础兵种属性、兵种绑定技能和粮食消耗，不复制将领、装备或当前单位状态，不额外调用普通招募费用/建筑资格。
- 落点必须有效、海陆合法、有容量且属于友方或无主；不支持召唤要塞。
- 新单位本回合已行动且移动为 0，之后按普通单位存活，不自动消失。召唤受势力单位上限约束。

传送规则：

- 传送施法者自身，绕过路径消耗；仍检查 range、地形、容量、外交与海陆适配，不能传送要塞、不能落在敌方领土或原格。
- 无主或友方目的地不被占领，沿途没有领土变化；到达后剩余移动为 0，更新海上/设施/局部士气并触发 unit.move_end。
- `endsAction:false` 可保留攻击资格。
- 技能动作会清理此前的移动撤回记录，防止撤回绕过费用和状态。

### 持续状态

`statuses.json` 示例：

```json
[
  {
    "id": "my.haste", "nameKey": "急行军", "descriptionKey": "移动力上限增加3。",
    "stacking": "refresh", "maxStacks": 1,
    "effects": [{"event":"movement.modify","operation":"movement_add","value":3}]
  },
  {
    "id": "my.poison", "nameKey": "中毒", "descriptionKey": "每层每回合受到4点伤害。",
    "stacking": "stack", "maxStacks": 3,
    "effects": [{"event":"turn.start","operation":"damage","value":4}]
  }
]
```

施加一层：

```json
{"event":"skill.activate","operation":"apply_status","status":"my.poison","duration":3,"value":1}
```

`value` 为层数，取整后须在 1～maxStacks；`maxStacks` 默认 1、最大 32。每单位最多 64 种状态。状态定义可以有 nameKey/descriptionKey/icon，图标路径和预算同技能。

| stacking | 同 ID 再次施加时 |
| --- | --- |
| refresh（默认） | 保留原层数，剩余时长取原值与新值的较大者 |
| stack | 层数相加并封顶 maxStacks，剩余时长取较大者 |
| replace | 用新层数、时长替换，清除旧脚本计数 |

再次施加时更新来源和技能等级；移除状态会清除该状态的脚本计数，到期同样清除。相同 ID 不按施法者分成多个独立状态。状态在受影响单位的 turn.end 效果执行后减 1，到 0 移除；当前己方回合施加的 duration=1 状态会在本回合结束就到期。

状态效果只允许：战斗修正、反击资格、攻击取样次数、移动上限、API 3 unit.attributes、turn.start 和 turn.end。不能在状态内施加/移除状态、召唤或传送。状态随战局保存；切换/更换将领不清除单位状态，也不写入局外将领培养数据。部队信息列表中的状态名称后显示"层数/剩余回合"。

数值计算：

- 没有 Lua 时，固定加值/治疗/伤害按层数相乘，倍率按 `value^层数` 计算。
- 有 Lua 时返回值直接使用，脚本自行按 `ctx.stacks` 计算，不再自动乘层数。
- 状态脚本中的 ctx.source 是持有状态的单位，ctx.target 是本次实际目标；伤害结算保留最近施加者的国家来源。

### 移动力与 Lua

`movement` 只增减当前剩余移动，封顶当前有效移动上限，下限 0；不重置 Acted，不解除混乱，也不恢复攻击次数。`movement.modify/movement_add` 改变上限，参与回合刷新和寻路；施加减速或清除加速后会裁剪超出的剩余移动。要立即获得加速收益，先 `apply_status`，再 `movement`，见群体急行军示例。

API 2 新增的 Lua 上下文：

| 字段 | 语义 |
| --- | --- |
| ctx.targetCell | 普通事件/主动技能所选中心的绝对格 ID；范围效果各目标共享该中心。战斗和移动上限查询为 nil |
| ctx.stacks / ctx.remainingTurns | 当前状态层数和剩余时长；普通技能分别为 1 和 0 |
| ctx.source.statuses / ctx.target.statuses | 以状态 ID 为键的快照，每项有 turns/stacks/level；修改快照不影响实际世界 |

普通事件及范围施法可用 `ctx:unit(id)`、`ctx:cell(id)`、unitIds 等查询。战斗和 movement.modify 仍是无状态查询，没有世界快照，round=0，返回 state 不保存。移动上限查询使用独立固定随机种子，不推进战斗 RNG，建议只写纯数值逻辑。

```lua
function blast(ctx)
    return { value = ctx.value * ctx.level,
             state = { hits = (ctx.state.hits or 0) + 1 } }
end

function poison_tick(ctx)
    return ctx.value * ctx.stacks
end
```

技能自身的计数按"施法单位/技能实例"共享，范围内逐目标累积；状态计数按"受影响单位/status.状态ID"分别保存。`status.` 是实例 ID 保留前缀，作者的技能实例不要使用。原 Lua 脚本大小、VM 指令预算、禁用库和事务约束继续适用。脚本不能返回任意世界操作列表，也不加载外部 DLL。

完整可打包文件见[API 2 六技能示例](../../examples/common-skills/README.md)。新增通用操作只需引擎实现一次，作者随后可自行组合新技能；未列出的新操作仍需更新引擎。AI 会结算被动及状态，尚不会主动选择这些自定义主动技能。

## 5. 征服、战役胜负条件

没有扩展时保留原规则：征服击败所有敌对战斗阵营国家（未被玩家挑衅的中立不计）；战役按敌方红点清除及己方关键目标保护等原判定。自定义配置可以覆盖这套胜负条件。

`victory-rules.json` 是剧本 ID 到规则的对象，ID 不带 .btl：

```json
{
  "conquest1": {
    "descriptionKey": "坚守到第十回合",
    "win": {"type": "round_reached", "round": 10},
    "lose": {"type": "cells_lost", "cells": [1920]},
    "priority": "defeat", "roundLimit": 20, "requirePlayerSurvival": true
  }
}
```

判断顺序与默认值：

- `roundLimit` 默认不设置，不继承原剧本的回合上限；设置后 `round > roundLimit` 失败。
- `requirePlayerSurvival` 默认 true，无存活玩家国家则失败。
- 以上两项在 win/lose 之前判断。
- `priority` 决定自定义 win/lose 同时满足时胜利还是失败，默认 defeat。
- `lose` 可以省略；不会自动额外叠加原红点失败条件，要保护目标就显式列进 lose。
- `descriptionKey` 只是接口元数据；当前战场没有额外的自定义目标说明面板。

| type | 参数与含义 |
| --- | --- |
| all / any | conditions 非空子条件数组；全部/任一满足。最多 12 层，合计最多 1024 条件 |
| enemy_factions_defeated | 活着的非玩家阵营战斗国家全部失败；includeProvokedNeutrals 默认 true，计入被玩家挑衅的中立，false 排除中立阵营 |
| factions_defeated | factions 中的国家 ID 全部被判失败，不以空格或仅失去一座城市代替失败 |
| units_destroyed / units_lost | units 中的初始单位 ID 全部/任一不再存在 |
| cells_owned / cells_lost | cells 绝对格 ID 全部属玩家阵营/任一不属玩家阵营；同阵营盟友算持有 |
| enemy_objectives_cleared | 非玩家战斗阵营不再持有红点单位/设施，不要求消灭无红点部队 |
| round_reached | round 正整数，当前回合达到阈值 |
| resources | resources 中 money/industry/food 非负阈值；玩家某个人类国家同时达到三项 |
| script | script 路径/function 函数名；返回非 0 或 true 表示满足 |

ID 写法：国家和单位 ID 从剧本启动后的 API/存档查，不是国家简称；格子编号 = `y * 底图宽度 + x`，以整个地图计算，不是 BTL 裁切区内编号。引用的单位须开局存在，格子须在有效区域内，国家须在该剧本中，导入/开局会检查。想检测后续事件生成的单位，可写 Lua 快照查询。所有自定义条件在开局初始化后及后续动作/回合结算时检查。

Lua 胜利示例（把格子编号改成自己的）：

```lua
function win(ctx)
    local city = ctx:cell(1920)
    return city.camp == ctx.playerCamp and ctx.round >= 10
end
```

胜利 Lua 是只读查询，返回的状态与随机状态不会写入世界；推荐用回合/归属/已保存实例状态判断，不要用随机胜负。

### BTL 内嵌 VICT 扩展

优先级：该 BTL 的 VICT > 当前 Mod 的 `victory-rules[剧本ID]` > 原规则。JURI 辖区块与 VICT 可以共存。旧原生引擎不认识这个尾部，保留不带扩展的原 BTL 作为原版兼容副本。

```powershell
.\Ew4.ModTool.exe victory-export "D:\mods\conquest1.btl" "D:\mods\victory.json"
.\Ew4.ModTool.exe victory-apply "D:\mods\conquest1.btl" "D:\mods\victory.json" "D:\mods\output\conquest1.btl"
.\Ew4.ModTool.exe victory-strip "D:\mods\output\conquest1.btl" "D:\mods\restored\conquest1.btl"
```

- export 产生规则本身，不是按剧本 ID 嵌套的字典；apply/strip 保留其他扩展与原主体。
- 输出文件必须不存在。
- 自定义地图/规则依赖可用 `--content=作者覆盖目录` 提供；BTL 单独引用 Lua 时，同时在该目录 extension.json 的 scripts 数组登记。
- 工具会验证实际开局，不接受只存在于编辑器、但没有可加载依赖的脚本。

二进制容器与 [JURI 指南](BTL_JURISDICTIONS.md)相同：主体后接 8 字节 `EW4XBTL\0`、u32 LE 容器版本 1、u32 块数；每块 16 字节头为 ASCII 四字母 tag、u32 版本、u32 flags、u32 payload 长度。VICT 的 tag=`VICT`、版本 1、flags=1（必需块）。payload 为 UTF-8 JSON：

```json
{"schema":1,"baseSha256":"原BTL主体字节的SHA256小写十六进制","rules":{"win":{"type":"round_reached","round":10}}}
```

主体哈希不含任何尾部块；主体改变后必须重新导出/写回。拒绝未知必需块、重复块、截断、重复 JSON 字段、非法规则和来源不符。只删 VICT 不会删 JURI。建议使用 CLI，而不是手工拼接二进制。

## 6. 生效、隔离与验证

可参考[完整示例](../../examples/rule-extension/README.md)，把定义、绑定、脚本和图片放到 APK 的对应位置。扩展 JSON／Lua 和界面坐标会参与逻辑指纹；保存后签名安装，新开局检查完整技能效果。已有账户和战局按[进度规则](SAVE_PROGRESS.md)读取，图标 PNG 作为表现资源加载。

直接修改 R 版 APK 时，文件放在 `assets/rewrite/` 下。先在 `assets/rewrite/extension.json` 注册，再保存定义、绑定和脚本，最后签名安装。JSON 中的文件引用继续写 `rewrite/...`。

最少验收：

- 新局的技能数量、排序和说明。
- 不同等级。
- 费用不足和错误目标被拒绝。
- 冷却、保存重载。
- 玩家和 AI 的被动战斗。
- 主动致死不反击。
- 关键目标/中立及同时满足胜负。
- 退出 Mod 回到原版。

保存并签名安装后，在对应剧本检查这些项目。

## 7. 文件与函数对照

以下路径相对源码仓库根，发行工具包不含源码。

| 工作 | 文件与函数 |
| --- | --- |
| 扩展路径导入/封包/逻辑隔离 | `rewrite/Ew4.Mods/LegacyModImporter.cs` Convert；`ModFiles.cs` RuntimePath；`ModStore.cs` Seal/Validate/Activate |
| 清单/JSON/绑定/原技能覆盖 | `rewrite/Ew4.Legacy/ExtensionLoader.cs` Load/ParseJson/PatchCatalog/ValidateVictory/ValidateVictoryScripts |
| Lua 装载/预算/快照 | `rewrite/Ew4.Legacy/ExtensionScriptRuntime.cs` ValidateHandler/Run/Execute |
| 技能槽/事件/事务 | `rewrite/Ew4.Core/RuleExtensions.cs` SkillSlot.Validate、RuleEventBus.Slots/Bound/Modify/Dispatch、WorldSkillActions.Execute |
| API 2 通用操作/状态/移动力 | `rewrite/Ew4.Core/SkillWorldEffects.cs` RegisterUnitTemplates/ValidCellTarget/ApplyEffect/MovementBudget/ExpireStatuses/ChangeNotices |
| 原生伤害接入/致死判断 | `rewrite/Ew4.Core/Combat.cs` Ew4Combat.Calculate；`WorldBattle.cs` Attack/Preview |
| 移动/回合/客户端事务事件 | `rewrite/Ew4.Core/WorldActions.cs` Move；`WorldTurns.cs` EndTurn/Resume；`rewrite/Ew4.Client/ClientGame.cs` Commit |
| 动态将领与原效果禁用 | `rewrite/Ew4.Core/Commanders.cs` Ew4Commander.Attach/Resolve；`AccountCommanders.cs` Inherit |
| 胜负评估/默认回退 | `rewrite/Ew4.Core/ExtensionVictory.cs` Evaluate；`WorldVictory.cs` Evaluate；`rewrite/Ew4.Client/ClientContent.cs` Start |
| VICT 二进制读写/工具 | `rewrite/Ew4.Legacy/LegacyBattleExtensions.cs` Victory/WriteVictory；`LegacyResources.cs` LegacyBattle.WithVictory；`rewrite/Ew4.ModTool/VictoryCommands.cs` Run |
| 客户端技能视图/按钮状态 | `rewrite/Ew4.Client/ClientExtensions.cs` SkillView/SkillViews/ActiveSkills；`ClientHeadquarters.cs` |
| UI 布局/说明/主动请求 | `rewrite/Ew4.Web/wwwroot/skill-ui.js` Ew4SkillUI.layout/icon；`menus.js` commanderInfo/skillTip；`app.js` openUnitInfo/openSkillAction |
| 回归与离线包验证 | `rewrite/Ew4.Verify/ExtensionChecks.cs` Run；`rewrite/Ew4.ModChecks/ExtensionModChecks.cs` Run；`tools/verify_extensions_web.cjs` |

机动支援、领土攻防光环与设施恢复网络的 API 3 可选配置见[战术技能接口](TACTICAL_SKILLS.md)。人物专属定义应放在各 Mod 自己的源码目录。

验证命令：`dotnet run --project rewrite/Ew4.Verify -- <仓库根> --extension-only`；再运行 `Ew4.ModChecks` 同参数，两者都包含 API 1/2 专项。API 1 浏览器脚本使用独立 5185；API 2 为 `tools/verify_common_skills_web.cjs`，使用独立 5206 及独立存档。运行前确认端口属于本次预览进程，禁止对玩家服务执行自动化动作。Android 用 Compile 验证共享接口，实机运行需另行验收。
