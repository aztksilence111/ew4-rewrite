# 势力创建、复国与改名换旗

包内位置：`assets/rewrite/events.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这组结果用于在剧本事件中创建新国家、恢复已灭亡国家，以及修改名称、国土颜色、旗帜和核心地区。它们都走现有的 scenarioEvents 条件与结果接口，不需要新增触发器或定时系统。

几个前提：

- `faction_create` 是普通结果，可以放在事件 `effects` 里直接执行，也可以放在某个 `popup.choices[].effects` 里，选择该按钮才执行；其他按钮可以不创建势力。注册方式见[剧本事件接口](SCENARIO_EVENTS.md)。
- 原有的一次性/周期、弹窗和整体事务规则都继续适用。
- 创建后可以选择转为扮演新势力，并调整胜负条件或结局，见[角色与结局接口](SCENARIO_CONTROL.md)。始终只有同一个玩家，切换的是所扮演的势力。
- 国家默认色、事件新增势力色以及 API 3 阵营地图配色的入口与优先级见[地块颜色指南](MAP_COLORS.md)。

2026-10-28 增补：原"本土建筑"更名为"核心地区"，可用 `faction_core` 替换、`core_add`/`core_remove` 增删，兼容旧 `faction_homeland`。新增有向组合概率、首都及一次性国库缴获，见[外交接口](DIPLOMACY.md)。这些与名称、国旗、国土颜色和实际领土归属相互独立。

## 创建新势力

```json
{
  "type": "faction_create",
  "faction": "civil.rebels",
  "name": "独立共和国",
  "camp": "civil.rebels",
  "unitVariant": "rus",
  "flag": "rus",
  "color": "#237A4D"
}
```

| 字段 | 规则 |
| --- | --- |
| faction | 新运行 ID，1～128 个英文字母、数字、点、下划线或短横线；不可使用 @player/@active，不可与开局国家或其他创建声明重复 |
| name / camp | 必填名称及阵营；name 最多 128 字，不接受空白或控制字符；camp 最多 128 字 |
| templateFaction | 可选，开局已有势力运行 ID 或 @player；不是必选，不能引用另一个待创建势力或 @active |
| unitVariant | 可选，运行目录 `legacy/catalog.json` 的 variants 键；可以引用 Mod 新增的变体，未登记的变体拒绝开局。指定后独立决定招募兵种；不指定则用模板兵种，无模板时用 others |
| recruitment | 可选招募卡授权字典，如 `{"ew4.card.0":{"veterancy":"0","transport":false}}`；显式空字典表示不能招募。省略时沿用模板授权；指定 unitVariant 或无模板时默认授权该变体所有可用招募卡 |
| flag / flagImage / color | 可独立指定，覆盖模板的对应显示；无模板时必须指定旗帜和颜色。规则见下一节 |
| initialResources | 可选三项非负整数对象，如 `{"money":500,"industry":200,"food":300}`；省略时三项为 0，不继承模板国库 |
| capital | 可选首都建筑格号，仅城市/工厂/马厩/港口；新 ID 获得独立的一次国库被缴获机会，不继承模板已触发标记 |

创建结果执行前，该势力不在世界国家列表、回合和胜利统计中；执行后作为 AI 国家追加在当前国家顺序末尾，按正常回合交接行动，不强制跳转。它不会自动获得城市、部队或将领，初始国库只按 `initialResources` 设置。

无模板时：经济倍率为 1，无额外收入或闪避，部队或有效建筑都能维持存续。

使用模板时：继承经济倍率、收入加成、闪避、存续规则及未覆盖的显示和招募配置；不继承资源余额、击杀记录、缺粮和本轮使用次数。

2026-10-31 增补：[事件军队接口](SCENARIO_ARMIES.md)允许同一结果数组依次创建国家、配置落点领土、用 `unit_spawn` 添加有将或无将新军；也可以给既有国家单独增兵、任免或和平撤编。若落点全部阻塞，直接事件整体回滚后可重试，弹窗保留选择，不会留下半份国家。创建本身仍只创建国家实体。

同一结果数组可以继续调用 `money/industry/food`、`unit_owner`、`cells_owner` 和 `relation`。推荐顺序：先创建，再转交部队，最后转交对应地块。地块上存在敌对占军时不允许直接改主；`cells_owner` 不会自动扩张城市辖区，要把希望转交的地块逐项列入 `cells`。任职将领随部队转交，现有部队不会替换为新兵种。`unitVariant` 影响后续招募，新增单位定义及显示资源仍按[移植指南](README.md)登记。

每个新 ID 只声明一处 `faction_create`；其他事件可以提前引用该 ID，但创建前执行结果会报 `scenario.faction_missing`。重复创建报 `scenario.faction_exists`，周期事件应结合 `not(faction_exists)` 防止重建；已灭亡国家应复活。

判断用哪个条件：

- `faction_exists`：包括已灭亡国家。
- `faction_active`：存在且未灭亡。
- `active_faction`：正在行动。

未创建国家的资源、数量、所有权、阵营、灭亡和关系条件都为假。

## 修改名称、国土颜色与旗帜

```json
{
  "type": "faction_identity",
  "faction": "@player",
  "name": "新国号",
  "color": "#C43D4D",
  "flagImage": "rewrite/images/republic.png"
}
```

`name`、`color`、`flag`、`flagImage` 至少提供一项，省略的项目保持原值。适用于原有国家、事件新建国家及已灭亡国家。不改变 faction 运行 ID、玩家归属、camp、外交、领土/部队归属或招募兵种。

- **color**：接受 `#RRGGBB` 或 `#RRGGBBAA`；AA 为透明度，省略时不透明。国土填色与海岸颜色同步刷新，不改变敌友徽标的蓝/黑/红含义。
- **flag**：旗帜图集名称前缀，例如 `rus`；可用 Mod 新增前缀。需要提供 HUD 的 `client/ui/image_flag_hd/<flag>1.png`，以及 buildings 图集中的 `<flag>1.png`～`<flag>4.png`；使用原有前缀无需添加文件。
- **flagImage**：包内 `rewrite/` 下的独立 PNG 路径，单图不超过 4 MiB，例如 `rewrite/images/republic.png`，无需改旗帜图集。用于部队、城市/港口国旗及 HUD 国旗控件（沿用既有可见性）；战场旗面按 26×15 显示，建议使用相同比例。此模式为静态图片，港口不播放四帧旗面动画。
- 同一次操作中 `flag` 与 `flagImage` 互斥；之后指定 `flag` 会切回图集模式，指定 `flagImage` 会切到独立图片。远程 URL、目录越界和非 PNG 路径不支持。

变化随 WorldSave4/SessionSave2 保存。旧存档缺少 Appearance 时沿用原剧本显示，未使用扩展的原剧本指纹保持兼容。事件逻辑变更仍参与规则指纹，不能直接给旧规则存档套用改过的事件文件。旧 0.2.6 及更早发行包没有本增补，需要使用包含本接口的新宿主。

## 单独修改核心地区

```json
{"type":"faction_core","faction":"civil.rebels","cells":[1234,1250]}
```

`faction` 绑定运行势力 ID，也支持 `@player`、`@active`。示例里的 1234 等要换成当前地图实际的城市、工厂、马厩或港口格号；农田、空地、重复格和越界格会被拒绝。

- `cells` 完整替换该势力的核心地区名单，`[]` 显式清空；旧 `faction_homeland` 含义相同。
- `core_add` 增补、`core_remove` 移除，允许建筑当前由其他国家控制，不转交领土。
- 每个势力的名单独立，同一建筑可以列入不同势力的核心，修改其中一个不影响另一个；重叠核心按比例提高劝降和首都缴获，见[公式与事件](DIPLOMACY.md)。

这个结果只改变目标核心地区及外交统计，不改名、旗帜、颜色、camp、玩家身份、资源、部队或实际领土，也不会复活灭亡国家。`faction_identity` 只改显示并保留核心，`cells_owner` 只改领土并保留核心，`player_control` 切换扮演势力也保留各国原绑定。所有字段按势力 ID 存储，改名、换旗或换玩家都不会把核心名单转给另一个势力。

可以任意组合独立结果，未执行的项保持原值：

```json
[
  {"type":"faction_core","faction":"civil.rebels","cells":[1234,1250]},
  {"type":"faction_identity","faction":"civil.rebels","name":"新国号"},
  {"type":"faction_identity","faction":"civil.rebels","flag":"rus"},
  {"type":"faction_identity","faction":"civil.rebels","color":"#237A4D"}
]
```

只需改核心就只保留第一条；只需改名、旗帜或颜色，就只保留对应条。单条 `faction_identity` 也可以同时提供多个显示字段。切到独立 `flagImage` 时会清除互斥的图集 `flag`，其他显示字段保持。

开局剧情中执行的核心指定优先于自动记录；没有显式指定的势力仍以开局有效建筑初始化。局中更改立即刷新该势力 N/R/K 及重叠加成。局中新建势力不从模板继承核心，先 `faction_create` 再显式设置；复国保留原核心。名单、尝试次数和历史攻占记录随存档保存。

改核心不清除劝降失败次数、随机种子或历史攻占。失败后仍必须取得新的军事占领；删掉又加入旧城不刷新资格，被移出当前核心的建筑不能提供本次重试资格。旧征服档缺少整局开局记录时，新增核心后从新开局检查完整劝降流程。

支持直接事件、按钮选择、剧情结果及周期事件，沿用同一事务回滚；与扣款一起执行但扣款失败时，核心及通知也回滚。这些核心事件不支持 Lua 返回格子列表，请在明确的条件/分支中提供 `cells`。

## 直接结果示例

1234 仅作示意，须替换为实际城市地块 ID：

```json
{
  "id": "city.rebellion",
  "condition": {"type":"cells_owned","faction":"@player","cells":[1234]},
  "effects": [
    {"type":"faction_create","faction":"civil.rebels","name":"地方叛军","camp":"rebels","unitVariant":"rus","flag":"rus","color":"#237A4D"},
    {"type":"money","faction":"civil.rebels","value":500}
  ]
}
```

需要玩家选择时，把 effects 移入某个按钮的 effects，并让另一按钮 effects 为 `[]`。不要把有条件执行的创建操作放在事件公共 effects 里，因为公共结果会在任一按钮被选中后执行。双分支及转交驻军示例见[势力事件示例](../../examples/scenario-factions/README.md)。

## 复活已灭亡势力

```json
{"type":"faction_revive","faction":"conquest1.faction.2.koi"}
```

ID 仅为展示格式，需替换为目标国家运行 ID。国家必须存在且已灭亡；未创建或仍存续会拒绝事务。

复活后：Defeated=false，清空缺粮及本轮使用次数，保留国名、显示、阵营、外交、资源和击杀记录，在原顺序位置重新行动。不恢复旧部队、死亡将领或已转交地块，需要后续结果明确配置。已经结束的对局不会被这个操作重新打开。

## 原子性与入口

创建、复国、改名换旗、修改核心，以及同一数组里的扣款、转交和外交属于一次事务，全部成功才提交。资源不足兜底会撤回新势力、身份/核心修改和通知；等待按钮和读档不会提前创建或重复创建。复国和迁都保留已经被缴获的标记，不能刷新旧势力国库机会。

主要入口：

- `Ew4.Core/ScenarioRules.cs`、`ScenarioFactions.cs`
- 兵种/显示接入：`ClientContent.Start`、`ClientGame.View`
- 绘制：`app.js` 的 refreshHud 和 `battlefield.js` 的 Renderer.flag
- 专项：ScenarioFactionChecks，运行 `dotnet run --project rewrite/Ew4.Verify -- <仓库根目录> --scenario-only`
