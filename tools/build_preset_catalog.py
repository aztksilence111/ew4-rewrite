"""Build/check the complete Markdown lookup from R's public skill catalogs."""
import argparse
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
TARGET = ROOT / 'rewrite/mod-kit/docs/porting/PRESET_SKILL_CATALOG.md'

PLAN_NAMES = dict(line.split('=', 1) for line in '''advance=攻击后推进
advance_inspire=推进并鼓舞
advance_two_stage=两段推进
air_close_support=近距航空支援
air_evasion=航空回避
air_kill_shock=航空歼敌震慑
air_morale=航空士气
air_spotting=航空侦察标记
air_spot_action=侦察后的行动
payload_action=载荷行动
artillery_handoff=炮兵观测交接
assault_suppress=突击压制
attack_or_kill_shock=攻击或歼敌震慑
attacker_morale=主攻士气
battle_confusion_escape=战斗混乱后脱离
bombard_confusion=炮击混乱
bombard_suppress=炮击压制
calibration=射击校准
choose=分支选择
choose_artillery_mark=选择炮兵标记分支
choose_confusion_protection=选择混乱防护分支
choose_infantry_mark=选择步兵标记分支
choose_intel_protection=选择情报防护分支
choose_low_morale_cover=选择低士气掩护分支
choose_morale_chain=选择士气连锁分支
choose_morale_city=选择城市士气分支
choose_reactivate_intel_kill=选择恢复行动／情报／歼敌分支
choose_swap_on_defend=受击后选择换位
choose_swap_on_shock=震慑后选择换位
city_direction=城市方向协同
city_rally=城市集结鼓舞
combined_breach=合兵突破
combined_shock=合兵震慑
confuse_half=混乱联动
construction_finish=完成建设
counter_heal=反击恢复
counter_resolve=反击决心
counter_shock=反击震慑
damage_redirect=伤害分担
different_type_terrain=异兵种地形协同
discipline=纪律
encircled_target=围攻目标
enemy_terrain=敌方地形联动
engineer_construction=工兵建设
extract_vulnerable=撤出脆弱部队
extract_weaker=撤出较弱部队
first_river=首条渡河豁免
food_income=粮食收入
forest_ambush=森林伏击
forest_escape=森林脱离
forest_shock=森林震慑
industry_income=工业收入
infantry_artillery=步炮协同
intel_range=情报射程
intel_range_city=城市情报射程
intel_terrain=情报地形联动
intelligence_warning=情报预警
kill_shock_advance=歼敌震慑与推进
landing_guard=登陆防护
landing_recovery=登陆恢复
lateral=横向机动
master_training_health=高级训练生命
morale_guard=士气防护
mutual_guard=相互掩护
naval_block=舰船封锁
naval_swap=舰船换位
net_movement_attack=净位移攻击
net_movement_shock=净位移震慑
next_ally_movement_on_kill=歼敌后友军机动
next_attack_on_defend=受击后下次攻击
next_attack_on_kill=歼敌后下次攻击
next_movement_on_defend=受击后下次机动
own_road=本方道路机动
pre_morale=先行士气
rear_city_road=城市／道路后撤
rear_guard=后卫掩护
road_recipient=道路受益部队
siege_followup=攻城后续行动
splash_protection=溅射防护
survive=生存保留
swap_flank=换位侧击
teaching_income=教学收入
terrain_sequence=地形序列
training_health=训练生命
transport_protection=运输防护
vulnerable_pair=脆弱组合换位
weaker_guard=掩护较弱部队
op_swap=参谋换位
op_recruit=招军行动
op_relocate=转移阵地
op_entrench=阵地固守
op_mountain=山地行动
op_retreat=撤退行动
op_recover=恢复整顿
op_delay=迟滞行动
op_artillery=炮兵协同动作
op_contact=联络行动
op_air_ground=空地协同动作
op_cavalry=骑兵协同动作
op_sabotage=破袭行动
op_armor=装甲协同动作'''.splitlines())

NATIVE_EFFECTS = [
    '旗手资格', '地理学：普通地形机动', '防火', '领导力：低落士气保护', '对要塞伤害倍率',
    '炮兵忽略回避', '炮兵移动加成', '炮兵攻击下限加成', '炮兵攻击上限加成', '骑兵忽略回避',
    '骑兵攻击上限加成', '骑兵攻击下限加成', '步兵攻击上限加成', '步兵攻击下限加成', '步兵忽略回避',
    '步兵残血时保持攻击档位', '舰船承伤倍率', '水手：运输海战保护', '舰船移动加成', '爵位经验倍率',
    '军衔经验专家', '军衔经验大师', '后勤学：免粮与缺粮保护', '驻地经济专家', '驻地经济大师',
    '碉堡金币支付比例', '运输／补充金币支付比例', '战壕金币支付比例', '栅栏金币支付比例', '围城术：建筑回避处理',
    '建筑升级金币／工业支付比例', '主攻按上限取值概率', '受主攻时伤害降至最低的概率', '步兵整编传授', '骑兵整编传授',
    '炮兵整编传授', '海军整编传授', '要塞整编传授', '商业整编传授', '移动整编传授',
]

def read_json(relative):
    return json.loads((ROOT / relative).read_text(encoding='utf-8-sig'))

def code(value):
    return '```json\n' + json.dumps(value, ensure_ascii=False, indent=2) + '\n```\n'

def build():
    presets = read_json('rewrite/mod-kit/examples/skill-presets/rewrite/definitions/preset-skills.json')
    settings = {row['Id']: row for row in read_json('rewrite/data/rewrite/SkillSettings.json')}
    validation = (ROOT / 'rewrite/Ew4.Core/CommandOrderValidation.cs').read_text(encoding='utf-8-sig')
    keys = lambda name: re.search(r'const string ' + name + r'\s*=\s*"([^"]*)"', validation).group(1).split()
    plans, operations = keys('Plans'), keys('operations')
    assert set(PLAN_NAMES) == set(plans + operations), 'Military mechanism names changed; update the lookup labels'
    preset_source = (ROOT / 'rewrite/Ew4.Core/SkillPresets.cs').read_text(encoding='utf-8-sig')
    names = preset_source.split('public static string Name(SkillPreset p)', 1)[1].split('public static string Description', 1)[0]
    types = set(re.findall(r'"([a-z_]+)"\s*=>', names))
    assert types == {p['preset']['type'] for p in presets} and len(types) == 12
    tactical = read_json('rewrite/mod-kit/examples/tactical-presets/rewrite/definitions/tactical-presets.json')
    tactical_source = (ROOT / 'rewrite/Ew4.Core/TacticalSkillPresets.cs').read_text(encoding='utf-8-sig')
    tactical_types = set(re.findall(r'"([a-z_]+)"', tactical_source.split('public static bool IsType', 1)[1].split(';', 1)[0]))
    assert len(tactical_types) == 10 and tactical_types == {p['type'] for s in tactical for p in s['presets']}
    guide = (ROOT / 'rewrite/mod-kit/docs/porting/SKILL_PRESETS.md').read_text(encoding='utf-8-sig')
    parameter_table = guide.split('## 全部预设与默认值', 1)[1].split('源码回归入口', 1)[0].strip()
    parts = ['''---
tags: [R平台, Mod开发, 预设技能, 调用手册]
---

# R 1.0.4 全部预设技能速查与调用

本手册随R 1.0.4提供，集中列出R通用层已经实现的技能机制。人物身份、技能名称、图标、强度和授予对象由Mod配置决定；JSON定义引用R机制，绑定文件决定谁获得技能。可按中文用途或完整英文机制键搜索。

包内修改时，打开 APK 的 `assets/rewrite/extension.json`、技能定义和绑定文件。配置内部仍填写 `rewrite/...` 引用；修改完成后保存 APK、签名安装，再进入游戏检查。

本册包含既有12种具名预设及20项定义、新增10类战术预设及4项组合定义、原版40种效果、3种战役技能接口、6种常用主动技能、8种内置特性，以及全部101个公开军令机制键。军令机制需与模式、时机、目标和数值组合使用。

## 导航

- [注册与三种绑定调用](#注册与三种绑定调用)
- [新增12种具名预设](#新增12种具名预设)
- [20项完整JSON定义](#20项完整json定义)
- [10类战术预设与组合](#10类战术预设与组合)
- [原版40种技能效果](#原版40种技能效果)
- [3种战役技能接口](#3种战役技能接口)
- [6种常用主动技能](#6种常用主动技能)
- [8种内置特性](#8种内置特性)
- [军令模式时机与参数](#军令模式时机与参数)
- [全部101个军令机制键](#全部101个军令机制键)
- [军令选择与战斗条件](#军令选择与战斗条件)

## 注册与三种绑定调用

先在 APK 的 `assets/rewrite/extension.json` 注册技能定义，再在绑定文件引用定义 ID。下例的技能文件放在 APK 的 `assets/rewrite/definitions/my-skills.json`，绑定文件也放到对应位置：
''']
    parts.append(code({'schema': 1, 'apiVersion': 3, 'skills': ['rewrite/definitions/my-skills.json'],
        'commanderBindings': 'rewrite/definitions/commander-bindings.json', 'unitBindings': 'rewrite/definitions/unit-bindings.json',
        'itemBindings': 'rewrite/definitions/item-bindings.json'}))
    parts.append('以下三个数组分别放进对应绑定文件。示例中的 `my.hydrology` 必须在技能文件中定义；不使用的绑定入口可省略。\n\n将领调用，给拿破仑追加技能：\n')
    parts.append(code([{'target': 'ew4.commander.1', 'mode': 'append', 'skills': [{'id': 'my.hydrology', 'instanceId': 'commander.hydrology'}]}]))
    parts.append('兵种调用，目标须填写完整档位ID：\n')
    parts.append(code([{'target': 'ew4.unit.fra.line_infantry.0', 'mode': 'append', 'skills': [{'id': 'my.hydrology', 'instanceId': 'unit.hydrology'}]}]))
    parts.append('装备调用，例中替换装备8的旧效果；保留旧效果时填写 `replaceLegacyEffect:false`：\n')
    parts.append(code([{'target': 'ew4.item.8', 'replaceLegacyEffect': True, 'skills': [{'id': 'my.hydrology', 'instanceId': 'hydrology'}]}]))
    parts.append('''`id` 是作者定义的技能ID；`instanceId` 是该技能实例的唯一身份。将领／兵种分别使用 `commander.`／`unit.` 前缀；装备的局部实例会由宿主补成 `item.8.hydrology`。`append` 追加，`replace` 替换，`remove` 按实例移除。

`preset` 或 `presets` 可与 `nativeEffects` 在同一技能定义中组合，占一个技能槽。战役字段和 `order` 使用独立定义。既有12类预设的Percent后缀参数使用0—100整数；新战术预设、军令和战役接口的比例字段沿用0—1小数，原版 `multiplier` 则是直接倍率。

## 新增12种具名预设

源码入口为 `Ew4.Core/SkillPresets.cs` 和 `Ew4.Legacy/SkillPresetLoader.cs`。它们属于R共用运行库，原版、导入Mod和内置Mod消费同一逻辑。示例ID `preset.*` 是可改名的定义ID；机制键 `hydrology` 等由R解释。

''')
    parts.append(parameter_table + '\n\n')
    parts.append('''装备具名字段为 `movementBonus/attackBonus/defenseBonus/fieldHealing/adjacentAttack/adjacentDefense/adjacentHealing/fullAttackRolls/targetCategory`。固定加值0—1000，布尔项用true／false，`targetCategory` 可省略或写all。引用现有装备时把 `equipmentEffects` 换为 `equipmentItem:"ew4.item.7"`；按该Mod实际装备及数值覆盖加载。详细限制见 [预设技能指南](SKILL_PRESETS.md)。

## 20项完整JSON定义

下列整个数组可保存为 `rewrite/definitions/my-skills.json`。调用其中一项时，将该项 `id` 填进上述绑定。若使用本节 `preset.hydrology`，绑定中的 `my.hydrology` 也改为 `preset.hydrology`。省略 `descriptionKey` 会按当前参数自动生成说明；显式文案由作者维护。

''')
    parts.append(code(presets))
    tactical_guide = (ROOT / 'rewrite/mod-kit/docs/porting/TACTICAL_PRESET_COMPOSITION.md').read_text(encoding='utf-8-sig')
    parts.append('## 10类战术预设与组合\n\nR 1.0.4起支持以下10类，`presets` 最多16项，可与既有12类及 `nativeEffects` 组合。数值、来源条件和光环半径均由JSON配置。\n\n')
    parts.append(tactical_guide.split('## 新增10类', 1)[1].split('## 多项与多个来源', 1)[0].replace('[[COMMAND_ORDERS|通用军令]]', '[通用军令](COMMAND_ORDERS.md)'))
    parts.append('\n以下4项覆盖全部10类机制，可作为独立技能定义注册；[完整示例](../../examples/tactical-presets/README.md)含注册和三种绑定。[完整参数、叠加与保存规则](TACTICAL_PRESET_COMPOSITION.md)。\n\n')
    parts.append(code(tactical))
    parts.append('''## 原版40种技能效果

R内置类型为 `ew4.skill.0`—`ew4.skill.39`，内部编号从0开始。直接给绑定的 `skills[].id` 填原版类型即可沿用原规则；需要单独调数值并组合成新技能时，使用 `nativeEffects`：

''')
    parts.append(code([{'id': 'my.siege_supply', 'nameKey': '攻城补给', 'kind': 'passive', 'nativeEffects': [
        {'type': 'ew4.skill.4', 'parameters': {'multiplier': 1.5}}, {'type': 'ew4.skill.26', 'parameters': {'percent': 50}}]}]))
    parts.append('| 类型ID | 原版名称／效果 | 原版默认参数 |\n| --- | --- | --- |\n')
    for i, effect in enumerate(NATIVE_EFFECTS):
        row = settings.get(i, {})
        params = {k[0].lower()+k[1:]: v for k, v in row.items() if k not in ('Id', 'Name')}
        name = row.get('Name', effect)
        label = effect if name == effect else name + '：' + effect
        value = '、'.join(f'`{k}: {v}`' for k, v in params.items()) or '无数值参数'
        parts.append(f'| `ew4.skill.{i}` | {label} | {value} |\n')
    parts.append('''
`parameters` 省略时继承本Mod的原版技能参数覆盖。`multiplier` 直接乘算，`bonus` 为整数加值，费用 `percent:50` 表示支付原价50%，触发 `percent:10` 表示10%概率。整编使用 `gain/maximum`。原版兵种、将领、账户和行动资格保留；同类型参数按既有优先级取强值。完整规则见 [原版效果组合](NATIVE_SKILL_COMPOSITION.md)。

## 3种战役技能接口

以下是三个独立定义，可加入同一技能数组。比例0.15表示15%；每项的完整参数和状态寿命见 [战役技能](TACTICAL_SKILLS.md)。

''')
    parts.append(code([
        {'id': 'my.maneuver', 'nameKey': '协同机动', 'kind': 'active', 'target': 'self', 'range': 2, 'endsAction': False,
         'maneuver': {'maximumOthers': 3, 'movement': 2, 'protectionTurns': 2, 'netDistance': 2, 'attackPenalty': .15,
             'counteroffensive': .2, 'evasion': .15, 'evasionCeiling': .5, 'ignoreRetention': .5, 'recipientCategories': ['infantry', 'cavalry'], 'excludedAbilities': []}},
        {'id': 'my.territory_aura', 'nameKey': '领土支援', 'kind': 'passive', 'territoryAura': {'radius': 1, 'attack': .15, 'defense': .15}},
        {'id': 'my.recovery_network', 'nameKey': '恢复网络', 'kind': 'passive', 'recoveryNetwork': {
            'buildings': ['city', 'industry', 'stable', 'farmland'], 'categories': ['infantry', 'cavalry'], 'excludedAbilities': [],
            'facilityRadius': 1, 'perFacility': 2, 'facilityHealing': 4, 'adjacentRadius': 1, 'adjacentHealing': 6,
            'facilityEffect': 'my.network.facility', 'adjacentEffect': 'my.network.adjacent'}}]))
    parts.append('''`maneuver` 是可选择额外本国部队的主动机动，后端验证距离与行动资格；`territoryAura` 按实际领土归属和位置提供支援；`recoveryNetwork` 按设施／近身范围选择受益者，同类别恢复取高。恢复类别使用作者稳定ID。

## 6种常用主动技能

已有示例提供召集步兵、战术转移、范围炮击、群体急行军、毒弹、解毒。通用操作为 `summon/teleport/damage/movement/apply_status/remove_status`，均通过普通 `effects` 调用。下表可快速定位：

| 示例ID | 用途 | 配套输入 |
| --- | --- | --- |
| `example.summon` | 召唤一支部队 | 模板profile、落点、费用 |
| `example.teleport` | 传送到目标格 | cell目标与范围 |
| `example.blast` | 范围伤害 | area半径、敌我关系、Lua函数blast |
| `example.rally` | 范围状态与当前移动力 | example.vigor状态 |
| `example.poison` | 给敌军施加中毒 | example.poisoned状态与poison_tick函数 |
| `example.cleanse` | 移除中毒 | 相同状态ID |

''')
    parts.append(code(read_json('rewrite/mod-kit/examples/common-skills/rewrite/definitions/skills.json')))
    parts.append('''原文件的完整入口、状态与Lua位于 [六技能示例](../../examples/common-skills/README.md)。这六项是可复制的内容定义，R执行它们的通用操作；引用含script的定义时，把配套脚本和状态一起加入包。其他可用普通操作还有 `heal/money/industry/food/morale` 以及伤害、移动和属性修正，见 [完整事件与操作接口](RULE_EXTENSIONS.md)。

## 8种内置特性

这些特性使用原始 `traits` 入口，不必另注册扩展技能定义。示例：`unitBindings` 的条目写 `{"target":"ew4.unit.fra.line_infantry.0","mode":"append","traits":["line_splash"]}`。

| 特性ID | 用途 |
| --- | --- |
| `no_retaliation` | 普通战斗反击资格处理 |
| `line_splash` | 横列溅射目标与伤害 |
| `siege_gun` | 攻城炮相关规则 |
| `coastal_gun` | 岸防炮相关规则 |
| `consumed_on_attack` | 攻击后消耗单位 |
| `ai.rocket` | 火箭炮AI分类 |
| `ai.direct_artillery` | 直射炮兵AI分类 |
| `ai.counter_mounted` | 反骑兵AI分类 |

特性沿用原结算语义；例如 `no_retaliation` 同时参与双方资格判定。概率禁止敌人反击应使用本册的 `preset.type:surprise`。

## 军令模式时机与参数

军令入口是技能定义的 `order`，共用实现位于 `Ew4.Core/CommandOrders*.cs`。`order.plan` 是机制键，`order.mode` 决定行为入口，`event` 决定时机。每个计划与其目标、条件、阶段和数值共同组成完整技能。

12种模式：`grant/heal/morale/swap/reactivate/assault/guard/plan/summon/income/discount/followup`。

7种时机：`activate/start/combat/after_attack/after_defend/end/morale`。主动技能使用 `activate`；被动技能使用其余时机。

首条渡河机制的定义写法：

''')
    parts.append(code([{'id': 'my.first_river', 'nameKey': '渡河准备', 'kind': 'passive',
        'order': {'mode': 'plan', 'event': 'start', 'plan': 'first_river'}}]))
    parts.append('''`first_river` 是每回合首条渡河的已有军令机制；新增 `hydrology` 预设持续忽略河流的满移动预算消耗。两者使用不同配置入口。

| 字段 | 配置方法 |
| --- | --- |
| source / recipients / enemy / secondaryEnemy | OrderSelector：categories、abilities、terrains、buildings、conditions、minHealth／maxHealth、other、own、allied、radius、count、sort |
| bonus | attack／defense／counterAttack／counterDefense、movement／movementPenalty、heal／healFraction、morale／moraleChange／moraleFloor、suppressCounter／ignoreEvasion、ignoreTerrain／ignoreBuilding、waivers、moneyDiscount／industryDiscount／foodDiscount、lowerAttack／upperAttack |
| duration / interval / uses | 持续回合、触发间隔、使用次数；duration为1—16，interval为0—100，uses为0—32 |
| followup | 后续机动距离0—6 |
| includesSelf / requiresFresh / selectSelf | 额外对象是否包含本部、首次行动资格、自选本部 |
| resource / income / incomeCap | 收入资源、收益比例和上限 |
| profiles / price / sourceLimit / unlock | 召唤／招军模板、价格比例、来源数量限制和解锁键 |
| conditions / plan / additional | 额外条件、机制键、至多16个独立附加军令；附加项不再递归嵌套 |

军令比例字段使用0—1小数，`radius` 为0—64，`count` 为0—32，排序支持 `health/morale/training/distance`。攻防及豁免等规则在加载时校验；行为、状态与阶段边界详见 [军令接口](COMMAND_ORDERS.md) 和源码的同名机制分支。

## 全部101个军令机制键

下表与R的 `Plans` 和操作名单逐项核对。用途列用于检索定位；实际效果由同名机制及所填军令参数共同决定，不预设人物或阵营。

| order.plan | 检索用途 |
| --- | --- |
''')
    for plan in plans + operations:
        parts.append(f'| `{plan}` | {PLAN_NAMES[plan]} |\n')
    parts.append('\n## 军令选择与战斗条件\n\n`source/recipients/enemy/secondaryEnemy.conditions` 使用下列58个选择条件；同一数组为AND。\n\n')
    for name in ['SelectorConditions', 'CombatConditions']:
        if name == 'CombatConditions':
            parts.append('\n`order.conditions` 还可使用下列35个战斗条件。\n\n')
        values = keys(name)
        for start in range(0, len(values), 8):
            parts.append('、'.join('`' + value + '`' for value in values[start:start+8]) + '\n\n')
    parts.append('''## 维护与校验

此册由 `tools/build_preset_catalog.py` 从R通用层的预设类型、原版默认参数、实际示例JSON及军令校验名单生成。新增机制后同步用途索引，再运行脚本；`--check` 校验文档是否与当前源一致，并检查全部JSON代码块。

预设类型、原版类型和军令机制使用各自的稳定键；Mod作者自定的技能ID通过注册与绑定调用这些键。后续Mod继续继承R的原查询、分片、随机序列、资源寿命和存档入口。
''')
    result = '\n'.join(parts).replace('\r\n', '\n')
    for block in re.findall(r'```json\n(.*?)\n```', result, re.S):
        json.loads(block)
    assert all('`ew4.skill.' + str(i) + '`' in result for i in range(40))
    assert all('`' + key + '`' in result for key in plans + operations)
    return result, dict(presetTypes=len(types), definitions=len(presets), tacticalPresetTypes=len(tactical_types), tacticalDefinitions=len(tactical), nativeTypes=40, tacticalTypes=3,
        commonActiveTypes=6, builtinTraits=8, militaryPlans=len(plans), militaryOperations=len(operations),
        selectorConditions=len(keys('SelectorConditions')), combatConditions=len(keys('CombatConditions')))

if __name__ == '__main__':
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    document, counts = build()
    if args.check:
        assert TARGET.read_text(encoding='utf-8-sig') == document, 'Regenerate PRESET_SKILL_CATALOG.md'
    else:
        TARGET.write_text(document, encoding='utf-8', newline='\n')
    print(json.dumps(dict(errors=0, checked=args.check, bytes=len(document.encode('utf-8')), **counts)))
