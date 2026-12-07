# 物品与装备效果接口

包内位置：`assets/rewrite/EquipmentSettings.json`、`assets/rewrite/definitions/item-bindings.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

有两条路线，先选一条：

- **只改数值**：直接编辑 `rewrite/EquipmentSettings.json`，见[完整属性配置](NUMERIC_SETTINGS.md)。
- **给物品绑技能或换掉原效果**：用 API 2 的 `itemBindings`，见下文。

两条路线可以并存：内置的 `definitions/item-bindings.json` 继续保留为空的高级覆盖入口，可绑定独立技能或覆盖单个 ID。

## 路线一：直接编辑已有装备数值

包含本次更新的宿主及作者工程在 `rewrite/EquipmentSettings.json` 中按 54 款物品直接列出名称、价格、具名属性和特殊技能引用，LegacyIds 保留 228 个实际 ID。无需从空绑定开始编写；修改后保存回 APK 后签名安装，不需要重编 APK。

- 保持内置 `emptyTemplates:true` 和路径时，完整原值表沿用原规则。
- 未改条目不覆盖导入 Mod 已有的自定义数值，修改一条即应用到主 ID 和 LegacyIds。
- 旧 ID 没有删除，库存、商店、装备槽、剧本及存档仍保留实际 ID。不要直接删物品定义。
- 要拆出一个旧 ID 单独设置，应先从原组 LegacyIds 移出，再建独立条目；新增物品仍要先在基础物品表定义。
- JSON 只在加载、导入及校验时解析，运行规则使用已缓存的数值和按 ID 建立的绑定索引；没有局内文件轮询或热加载。
- 旧发行版不识别 equipmentSettings，须升级到包含本次改造的宿主。

## 路线二：itemBindings

在 API 2 的 `rewrite/extension.json` 增加 `itemBindings`，物品即可复用将领/兵种的技能 JSON、事件和外置 Lua。示例见[可打包模板](../../examples/item-effects/README.md)。需要包含本接口的新版引擎；旧 0.2.9 及更早发行版不识别该字段。

```json
{
  "schema": 1, "apiVersion": 2,
  "skills": ["rewrite/definitions/item-skills.json"],
  "itemBindings": "rewrite/definitions/item-bindings.json",
  "scripts": ["rewrite/scripts/items.lua"]
}
```

`itemBindings` 指向数组，每个完整物品 ID 只能配置一条。所有引用都使用包内 `rewrite/` 路径，沿用 JSON/Lua 的大小、语法、预算和异常校验。

```json
[
  {"target":"ew4.item.8", "replaceLegacyEffect":true,
   "skills":[{"id":"my.ward","instanceId":"ward","level":2}]},
  {"target":"ew4.item.13", "replaceLegacyEffect":true,
   "useSkill":{"id":"my.medicine","instanceId":"use","level":1}}
]
```

| 字段 | 规则 |
| --- | --- |
| target | `ew4.item.` 加 def_item.xml 的非负十进制 id。必须存在，不能用物品名称；同名的不同 ID 要分别配置 |
| skills | 非消耗装备授予的技能实例数组，可主动/被动，必须引用本包 skills/traits 中已注册的扩展定义，不接受未定义原技能编号 |
| useSkill | 消耗品使用时执行的一个技能实例，不能同时给消耗品配置 skills，也不能给装备配置 useSkill |
| replaceLegacyEffect | 默认 false，保留并叠加旧 function/value 效果；true 关闭整个旧效果，由绑定技能替代 |
| value | 可选非负整数，覆盖原效果数值；在原版装备说明修正之后应用。替换旧效果时此值不参与扩展技能计算，扩展数值写在 effects/level/Lua 中 |
| targetCategory | 可选类别 ID，如 infantry/cavalry/artillery/naval/fort；all 取消类别限制。装备仅在将领指挥相应类别时授予技能；消耗品只允许用于相应类别 |
| requiresFlagSkill | 可选布尔值，覆盖装备需要旗手技能的限制；不改变物品的消耗品类型 |

实例沿用 `id/instanceId/level/order/x/y` 格式，见[规则接口](RULE_EXTENSIONS.md)。系统会把本地 `instanceId` 前缀化为 `item.<物品数字ID>.<本地实例ID>`，完整长度不超过 64 字符；因此不同物品都可以写 `ward`，其状态和主动冷却分别保存。将领/兵种技能请保留原来的 `commander.`/`unit.` 前缀，避免与 `item.` 实例重名。未配置扩展时沿用原效果和旧存档内容指纹。

## 装备

- 装备仍通过指挥部库存和将领装备槽装卸；派遣或剧本初始任职时，把授予技能合入部队技能列表。
- 技能进入现有详情和主动技能栏；被动事件、战斗修正、移动上限、主动范围/召唤/传送及状态都遵循原技能 API 2。
- 卸任时移除装备授予的技能；已施加到单位上的持续状态按原时限消退。
- 参与本局的将领仍不能在指挥部中途换装。
- 装备主动技能保留自身费用、行动消耗和冷却。AI 照常受被动效果影响，目前仍不会主动选择自定义主动技能。
- 技能绑定只改变运行效果，不自动改写旧物品名称、描述或贴图，作者应配套维护原资源文字/图集。

## 消耗品

`useSkill` 必须是 `kind:active`、`target:self`、`endsAction:false`、`cooldown:0` 且三资源费用全 0。消耗品沿用现有使用界面：选择己方部队，消耗一件库存，可在已行动或移动耗尽后使用。它不会额外暴露一个可免费重复使用的主动技能按钮；执行事件为 `skill.activate`。

可组合治疗、资源、当前移动力和施加/解除状态；范围效果以所选己方部队为中心。需要选择敌方或格子的物品效果，可以改为装备授予主动技能，或用范围效果实现。召唤/传送仍要求 cell 主动技能，不能塞进 useSkill。

执行顺序：

- 保留旧效果时，先执行旧效果，并沿用旧效果的满血/满级/士气资格检查，再执行 useSkill；替换旧效果时只执行 useSkill。
- 失败不扣库存、不提交状态或随机数；成功只扣一件，并各推进一次账户/战局/会话修订。
- 状态和 Lua 计数随战局保存，阵亡会走共用死亡处理。

## 外置 Lua

```lua
function medicine(ctx)
    local uses = (ctx.state.uses or 0) + 1
    return {value = 10 * ctx.level + uses, state = {uses = uses}}
end
```

效果仍通过 `script` 和 `function` 引用。`ctx.itemId` 为完整物品 ID，`ctx.skillId` 为技能定义 ID，`ctx.instanceId` 为完整实例 ID；非物品技能的 itemId 为 nil。其余 ctx、确定性随机数、状态字典、指令预算和可用操作，与[技能 Lua 接口](RULE_EXTENSIONS.md#4-外置-lua-后端逻辑)一致。

外源代码使用包内离线 Lua；原 APK 的 SO/DEX 或外部 DLL 不能直接插入解释器。新增物品本体要继续在作者完整 def_item.xml 中增加唯一 ID，并配套名称/描述/贴图、商店或初始库存，再绑定新 ID；本入口不创建库存，也不自动把新物品上架。
