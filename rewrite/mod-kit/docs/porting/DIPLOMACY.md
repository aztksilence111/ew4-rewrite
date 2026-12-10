# 征服外交、核心地区与首都国库

## R 1.0.4剧本招降资格

可在本文件增加 `scenarioEligibility`，按剧本ID设置招降门槛；`*`为默认，具体剧本优先，未配置时继承 `rules.eligibility`。未启用时沿用原规则。

```json
{
  "schema": 1,
  "scenarioEligibility": {
    "conquest16": {
      "minimumRound": 20,
      "maximumRemainingBuildingPercent": 30,
      "minimumOccupiedBuildings": 2,
      "maximumTargetUnits": 5,
      "minimumUnitRatio": 2,
      "requirePayment": true
    }
  }
}
```

这些条件同时成立：已到最低轮次，目标剩余开局据点不超过指定百分比，发起方占领目标据点达到数量，目标现有部队不超上限，发起方部队至少为目标的指定倍数。`requirePayment:true`关闭随机劝降，改用已定价的资源招降；付费招降仍须满足相同资格、交战、部队定价和资源条件。

默认最低轮次／占领数量为0、剩余据点百分比100、目标部队上限2147483647、兵力倍数1、无需强制付费。百分比0—100、倍数1—100，其余数量为非负整数。已存在的剧情锁定和第三方归属规则继续生效。

包内位置：`assets/rewrite/diplomacy.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这套接口给征服模式加外交：宣战、付费招降、随机劝降，以及攻陷首都时的一次性国库缴获。仅支持包含本次实现的新引擎。

重要边界：外交窗口、宣战、付费招降、随机劝降及首都缴获**只在征服启用**，战役不能通过此配置开启。AI 不能主动招降，但可以军事攻陷首都，也可以通过作者事件模拟投降。

覆盖包根路径为 `rewrite/diplomacy.json`，不加 `data/`。可以只提供修改的字段。下面的组合与格号只是格式示例，须按实际剧本修改。

```json
{
  "schema": 1,
  "rules": {
    "lossWeight": 75, "occupationWeight": 25, "maximumChance": 95,
    "coreWeight": 25, "capitalLootPercent": 20, "coreLootBonus": 20,
    "pressure": {
      "commanderBonus": 25, "legionAdvantageBonus": 5, "legionAdvantageCap": 25,
      "buildingLevelPenalty": 2, "buildingPenaltyCap": 50, "superiorityBonus": 15
    }
  },
  "scenarioLocks": {},
  "scenarioPairs": {
    "conquest1": [{"actor":"fra", "target":"rus", "surrenderBonus":15, "lootBonus":10}]
  },
  "scenarioCapitals": {"conquest1":{"fra":1234}},
  "presentation": {"title":"外交", "width":440, "rowHeight":96, "buttonSize":30}
}
```

## 选择器与覆盖顺序

- `scenarioLocks`、`scenarioPairs`、`scenarioCapitals` 的剧本键只能是现有征服 ID 或 `*`。
- 配置中的势力选择器支持运行势力 ID、国家 ID 或 `@player`；同一国家有多个运行势力时会展开匹配。
- 组合有方向：A 对 B 不会自动影响 B 对 A。组合修正为百分点，分别允许 -100..100；要改反方向请另写一条。
- 未知组合选择器不匹配；未知首都选择器会拒绝开局。事件新建势力应通过创建/后续事件指定首都。

同一有向组合按 `rules.pairModifiers`、`scenarioPairs["*"]`、当前剧本的顺序覆盖。规则和配置组合随新局冻结，更新文件不会重写旧局；事件修正按对应字段覆盖该局配置，未修改的另一个字段保留。设 `value:0` 表示把该字段的组合修正设为零。

## 核心地区

界面中的"本土建筑"统一改称"核心地区"。默认在开局剧情及初始归属完成后，记录每个势力持有的城市、工厂、马厩、港口：每座计 1，不按等级加权；农田、要塞、空地不计。

普通占领、改名、换旗、改色、切换玩家和迁都都不重算核心。核心可以重叠，并且独立绑定势力 ID。

用到的四个量：

- **N**：目标核心建筑总数，默认来自开局；事件修改核心后以新集合为准。
- **R**：目标仍持有的核心数。
- **K**：发起国目前占领的目标核心数。
- **S**：发起国与目标的核心集合交集数，**不需要发起国实际占领**这些重叠核心。

## 付费招降

外交窗口里的金币图标是付费招降，卷轴图标保留原概率劝降。

招降成功后，被招降势力当前持有的建筑、工事和普通陆地全部交给发起方，目标部队解散；第三方地块与驻军保持。无建筑海格沿用海域释放规则。R 1.0.3修复了付费招降后普通陆地被置为无主的问题；修复适用于后续操作，旧档中已失去前属记录的无主格需结合较早备份核对恢复。

条件：目标须为敌对且存续、有存活部队的 AI 势力；仍遵守玩家回合、剧情冻结、保护势力及资源检查。确认时重新计算费用，不信任前端报价。全部部队须能匹配招募模板的基础金币/工业价格，缺价时禁止招降，不按零价处理。

`rules.purchase` 可局部配置，默认如下：

```json
{"commanderReduction":25,"legionAdvantageReduction":5,"legionAdvantageCap":25,"buildingLevelPercent":2,"buildingPercentCap":50,"superiorityReduction":15}
```

价格计算：

- 基价为目标全部存活单位的原始招募价之和，不按剩余生命打折，不收粮食。
- 修正相加后，金币和工业各自乘 `max(0,100+修正)/100`，四舍五入，中点远离零。

四项修正：

1. **首将阵亡**：开局按军衔选出的首位指挥官不再在该势力存活部队中，减 25%。初始无将领不减价；该指挥官身份存档，其他将领存活不取消此折扣。旧档缺少初始身份时，按存档中的最高军衔将领回退识别。
2. **阵营军团优势**：我方阵营存活势力数多于目标阵营时，每多 1 支减 5%，累计最多减 25%。按存档的阵营归组，统计含各自本国，不以"目标部队不超过 5 支"代替。
3. **建筑抵抗**：目标全部建筑等级合计，每级加 2%，最多加 50%，包含农田等设施。
4. **兵力优势**：我方存活部队数多于目标时，减 15%。

付费成功后：目标全部部队解散、退出其回合，其建筑/设施移交玩家，其他原属目标的无设施地块转为无主，第三方军队保持。这个付费分支不触发首都国库缴获，也不移交败方资源余额。原概率劝降及事件投降仍按下文移交领土的原规则运行。

## 概率劝降

```text
劝降概率 = clamp(0, maximumChance,
  roundAway((lossWeight*(N-R) + occupationWeight*K + coreWeight*S)/N
    + 指挥官阵亡加成 + 阵营军团优势 + 兵力优势 - 建筑抵抗 + surrenderBonus))

默认 = clamp(0, 95, roundAway((75*(N-R) + 25*K + 25*S)/N
    + (初始将领数>0?25*初始将领中已阵亡数/初始将领数:0) + min(25,5*阵营存活军团正差)
    + (我方部队数更多?15:0) - min(50,2*目标建筑等级总和) + 组合修正))
```

公式来源：将荣整合版源码只有付费定价，没有随机劝降概率。这里是 R 版把它四项军事条件转换成概率百分点的扩展，**不是将荣原公式**。

R 版概率不设首将，按初始已上场将领的阵亡比例计算：

- 开局剧情及初始归属完成时，冻结各国已上场将领 ID 名单。
- 以其中进入 `deadScenarioCommanders` 的数量除以初始名单数量，乘 `pressure.commanderBonus`（默认 25，允许 0..25）。
- 分子只统计初始名单内的阵亡者，比例最大 1；后续增援不改变分子或分母，其阵亡不会增加劝降概率。
- 开局无将领为 0；卸任、替换、剧情退场、未上场后备都不算初始将领阵亡。军衔高低不影响权重。
- 名单随存档、复制时独立保存；缺历史名单的旧档该项为 0，按旧档已有的开局记录处理。

其余三项判定复用付费分支：同阵营未灭亡势力数、双方存活部队数、目标目前拥有的全部建筑等级（含非核心建筑）。双方部队数相等不计兵力优势；目标建筑被第三方夺取后也不再计入其抵抗。

当前 AI 不会主动卸任或替换已有将领，只会给无将部队部署可用将领；上面的卸任/退场口径用于区分事件接口与实际阵亡。

取整与范围：

- `roundAway` 表示中点远离零取整；将领比例保留小数，与其他项合算后只取整一次。
- 除 `pressure.commanderBonus` 允许 0..25 外，原六个 `rules` 数值和其余五个 `pressure` 数值都允许 0..100。
- `pressure:null` 关闭军事修正。
- 概率与付费系数独立可调，付费费用不乘核心折扣。

示例：默认核心完全重叠额外增加 25 个百分点。N=20、R=10、K=5、S=10、组合 +10 时，核心与组合合计 66.25 个百分点；若初始 4 将阵亡 2 将（+12.5）、我方阵营多 2 国、兵力占优、目标建筑合计 20 级，则最终 64%。显示分项保留最多两位小数，服务端按原精度计算。系数尚未经过整局平衡验证。

触发条件：双方敌对、目标为存续 AI 势力、N>0、K 至少 1，且玩家本回合可操作。核心声明和组合加成不绕过实际占领要求。

失败后的重试：须军事攻占此前从未攻占过、当前仍属于目标核心的建筑，并在重试时持有。重复夺城、事件赠地、增删核心、农田或等回合都不解锁。每次消耗全部新增占领资格；历史和独立随机种子存档，重载不重新抽取。

## 事件修改核心与投降

```json
[
  {"type":"core_add", "faction":"@player", "cells":[1234,1250]},
  {"type":"core_remove", "faction":"@player", "cells":[1250]},
  {"type":"faction_core", "faction":"civil.rebels", "cells":[1234,1260]},
  {"type":"surrender_modifier", "faction":"@player", "otherFaction":"civil.rebels", "value":-15},
  {"type":"loot_modifier", "faction":"@player", "otherFaction":"civil.rebels", "value":10}
]
```

- `core_add` 并入、`core_remove` 移除；`faction_core` 完整替换，`[]` 清空。
- 旧接口 `faction_homeland` 继续作为完整替换别名，存档字段保留兼容。
- 允许指定未被自己控制的建筑，不转移领土，也不修改其他势力的核心、名称、旗帜、颜色或资源。
- 事件使用运行势力 ID、`@player`、`@active`，不能直接用配置中的国家选择器。
- 格号必须是当前地图有效建筑；重复、越界、农田和空地拒绝。

模拟投降：

```json
{"type":"faction_surrender","faction":"loser.id","otherFaction":"winner.id"}
```

双方须已创建且存续。这直接执行投降，不抽概率、不要求玩家回合，也不产生军事占领资格或首都缴获。它是作者显式结果，能够影响玩家，须由事件条件约束。实际投降会移交目标现有领土、撤销目标部队并退出回合，不移交资源余额，不删除第三方部队。

## 首都与一次性国库缴获

### 首都的确定

开局首都依次采用：事件显式指定 → 配置指定 → 原剧本首都标记。都没有时取所持最高等级城市；仍无城市则取其他有效建筑，等级相同取较小格号。完全无有效建筑的势力显示"未设首都"，可在获得建筑后由事件设置。

事件迁都：

```json
{"type":"faction_capital", "faction":"civil.rebels", "cells":[1234]}
```

`cells` 必须恰好一个有效建筑。

### 缴获公式

军事行动把首都从该势力手中攻陷时，按攻陷前比例转移其当时金币、工业、粮食余额。玩家和 AI 使用相同规则。

```text
缴获比例 = clamp(0, 100, roundAway(capitalLootPercent + coreLootBonus*S/N + lootBonus))
各项缴获量 = floor(max(0, 对方该项余额) * 缴获比例 / 100)
```

目标 N=0 时核心加成为 0。默认基础 20%，完全重叠核心额外 20 个百分点；组合还能提高或降低，最终绝不超过 100%。三项资源等额从败方扣除、转给进攻方。负债不转移，不扣成更大的负债；整数向下取整。

### 触发与消耗

- 每个势力 ID 终身仅触发一次，空国库或 0% 也消耗机会。
- 夺回再丢、复国、改名、变旗、换色和迁都都不重置。记录随存档保存；触发缴获的移动不能撤回。
- 判定发生在军事归属变化时、自动灭亡和事件结果之前，因此最后一城被攻陷也能正常缴获。
- 事件赠地和劝降接收首都不触发、也不消耗此机会；第三国占领的首都被另一国夺走时，不从原势力国库扣钱。

变身生成**新势力 ID** 时，有独立机会和初始国库，不复制模板余额或旧缴获记录：

```json
[
  {"type":"faction_create", "faction":"civil.republic", "name":"新共和国", "camp":"republic",
   "templateFaction":"@player", "initialResources":{"money":500,"industry":200,"food":300}, "capital":1234},
  {"type":"faction_core", "faction":"civil.republic", "cells":[1234,1250]}
]
```

`initialResources` 是三个非负整数，省略时三项为 0；`capital` 是单个建筑格号。这两个字段只用于 `faction_create`；转交驻军/地盘、玩家控制仍需显式事件，见[势力接口](SCENARIO_FACTIONS.md)。开局创建的势力若未显式给核心/首都，按开局结束时领土初始化；局中创建后须显式给核心和首都，不继承模板核心。

## 界面与兼容

盟友与中立可以直接双边宣战，不牵连第三方。窗口只显示本国/盟友资源，敌对/中立无余额；首都名称、缴获比例和已触发标记不会泄露实际国库。列表显示核心剩余/总数、我方占领和资格；劝降确认显示核心三项贡献、重叠核心及组合修正、将领已阵亡数/初始数及其贡献、阵营/兵力/建筑贡献与概率上限。缺初始将领历史时会注明记录缺失。

| 表现字段 | 默认或范围 |
| --- | --- |
| `width` / `rowHeight` | 440 / 96，范围 320..640 / 74..140；窄屏约束 |
| `fontSize` / `titleFontSize` / `font` | 14 / 18 / `font_text_2_cn_hd`；尺寸 12..22 / 14..28 |
| `gap` / `entryGap` | 8 / 8；范围 2..20 / 4..32 |
| `buttonSize` / `entrySize` | 30 / 27；范围 24..64 / 20..64，触控区最低 44 |
| `textColor` / `headerColor` / `headerTextColor` | `#41413e` / `#414442` / `#ffffff` |
| `rowColor` / `borderColor` | `#d5d5cf` / `#999b94`；六位 HEX 色 |
| `titleImage` / `closeImage` / `patternImage` | 原版 `form_title.png` / `button_close.png` / `common_pattern.png` |
| `entryIcon` / `warIcon` / `demandIcon` | `client/ui/diplomacy/` 下 `handshake.png` / `swords.png` / `scroll-text.png` |
| `entryBackground` / `warBackground` / `demandBackground` | 灰工具底图 / 原版红按钮 / 原版绿按钮 |
| `backgroundImage` | 默认原版标记以灰底和 1 像素灰边呈现；自定义 PNG 才完整缩放 |

PNG 须在 `client/` 内，最大 4MiB；禁止越界和非 PNG。文字包括原宣战/劝降/结果/原因，以及 `coreText`、`capitalText`、`capturedText`、`noCapitalText`、`lootedText`、`lostTreasuryText`；可用对应的 `{name}`、`{remaining}`、`{initial}`、`{count}`、`{chance}`、`{bonus}`、`{pair}`、`{percent}`、`{used}`、`{money}`、`{industry}`、`{food}`。`relations` 固定四项，`reasons` 可部分覆盖。

旧档兼容：

- 旧征服档缺少开局数据时只可宣战；需要劝降时从新开局开始。
- 旧档缺少首都时，不根据当前领土补造历史首都/缴获记录，可由后续事件指定。
- 旧版外交规则快照缺少核心/国库系数时，使用 25／20／20 默认值；缺少 `pressure` 时保持原核心概率，不自动启用军事修正。
- 新开局默认启用 `pressure`，新档冻结实际系数，读档不被当前配置覆盖。
- 更新配置及 UI 不会改变账户/存档目录，规则随局保存，表现随当前 Mod 读取。事件逻辑的修改仍参与规则指纹，不能给旧规则存档直接换一份事件文件。
