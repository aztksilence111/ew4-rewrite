---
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

```json
{
  "schema": 1,
  "apiVersion": 3,
  "skills": [
    "rewrite/definitions/my-skills.json"
  ],
  "commanderBindings": "rewrite/definitions/commander-bindings.json",
  "unitBindings": "rewrite/definitions/unit-bindings.json",
  "itemBindings": "rewrite/definitions/item-bindings.json"
}
```

以下三个数组分别放进对应绑定文件。示例中的 `my.hydrology` 必须在技能文件中定义；不使用的绑定入口可省略。

将领调用，给拿破仑追加技能：

```json
[
  {
    "target": "ew4.commander.1",
    "mode": "append",
    "skills": [
      {
        "id": "my.hydrology",
        "instanceId": "commander.hydrology"
      }
    ]
  }
]
```

兵种调用，目标须填写完整档位ID：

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

装备调用，例中替换装备8的旧效果；保留旧效果时填写 `replaceLegacyEffect:false`：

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

`id` 是作者定义的技能ID；`instanceId` 是该技能实例的唯一身份。将领／兵种分别使用 `commander.`／`unit.` 前缀；装备的局部实例会由宿主补成 `item.8.hydrology`。`append` 追加，`replace` 替换，`remove` 按实例移除。

`preset` 或 `presets` 可与 `nativeEffects` 在同一技能定义中组合，占一个技能槽。战役字段和 `order` 使用独立定义。既有12类预设的Percent后缀参数使用0—100整数；新战术预设、军令和战役接口的比例字段沿用0—1小数，原版 `multiplier` 则是直接倍率。

## 新增12种具名预设

源码入口为 `Ew4.Core/SkillPresets.cs` 和 `Ew4.Legacy/SkillPresetLoader.cs`。它们属于R共用运行库，原版、导入Mod和内置Mod消费同一逻辑。示例ID `preset.*` 是可改名的定义ID；机制键 `hydrology` 等由R解释。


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


装备具名字段为 `movementBonus/attackBonus/defenseBonus/fieldHealing/adjacentAttack/adjacentDefense/adjacentHealing/fullAttackRolls/targetCategory`。固定加值0—1000，布尔项用true／false，`targetCategory` 可省略或写all。引用现有装备时把 `equipmentEffects` 换为 `equipmentItem:"ew4.item.7"`；按该Mod实际装备及数值覆盖加载。详细限制见 [预设技能指南](SKILL_PRESETS.md)。

## 20项完整JSON定义

下列整个数组可保存为 `rewrite/definitions/my-skills.json`。调用其中一项时，将该项 `id` 填进上述绑定。若使用本节 `preset.hydrology`，绑定中的 `my.hydrology` 也改为 `preset.hydrology`。省略 `descriptionKey` 会按当前参数自动生成说明；显式文案由作者维护。


```json
[
  {
    "id": "preset.march",
    "nameKey": "行军",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "movementBonus": 1
      }
    }
  },
  {
    "id": "preset.guard",
    "nameKey": "坚守",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "defenseBonus": 1
      }
    }
  },
  {
    "id": "preset.supply",
    "nameKey": "补给",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "fieldHealing": 3
      }
    }
  },
  {
    "id": "preset.attack",
    "nameKey": "强攻",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "attackBonus": 2
      }
    }
  },
  {
    "id": "preset.attack_flag",
    "nameKey": "进攻军旗",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "adjacentAttack": 1
      }
    }
  },
  {
    "id": "preset.defense_flag",
    "nameKey": "防御军旗",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "adjacentDefense": 1
      }
    }
  },
  {
    "id": "preset.healing_flag",
    "nameKey": "救护军旗",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "adjacentHealing": 2
      }
    }
  },
  {
    "id": "preset.drum",
    "nameKey": "军鼓",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "fullAttackRolls": true
      }
    }
  },
  {
    "id": "preset.item_reference",
    "nameKey": "引用军鼓装备",
    "preset": {
      "type": "equipment",
      "equipmentItem": "ew4.item.7"
    }
  },
  {
    "id": "preset.hydrology",
    "nameKey": "水文学",
    "preset": {
      "type": "hydrology"
    }
  },
  {
    "id": "preset.instructor",
    "nameKey": "教官",
    "preset": {
      "type": "instructor",
      "trainingDiscountPercent": 10,
      "unitExperienceMultiplier": 2
    }
  },
  {
    "id": "preset.anti_cavalry",
    "nameKey": "骑兵克制",
    "preset": {
      "type": "anti_unit",
      "targetCategories": [
        "cavalry"
      ],
      "damageBonusPercent": 10
    }
  },
  {
    "id": "preset.crossfire",
    "nameKey": "交叉火力",
    "preset": {
      "type": "crossfire",
      "counterattackBonusPercent": 10
    }
  },
  {
    "id": "preset.artillery_close",
    "nameKey": "炮兵冲锋",
    "preset": {
      "type": "artillery_close",
      "damageBonusPercent": 10
    }
  },
  {
    "id": "preset.tactical_mastery",
    "nameKey": "战术精通",
    "preset": {
      "type": "tactical_mastery",
      "chancePercent": 10
    }
  },
  {
    "id": "preset.surprise",
    "nameKey": "出其不意",
    "preset": {
      "type": "surprise",
      "chancePercent": 10
    }
  },
  {
    "id": "preset.arrogant",
    "nameKey": "傲慢",
    "preset": {
      "type": "arrogant",
      "incomingDamagePercent": 5,
      "targetPriorityBonus": 10
    }
  },
  {
    "id": "preset.reckless",
    "nameKey": "鲁莽",
    "preset": {
      "type": "reckless",
      "damageBonusPercent": 10,
      "counterattackPenaltyPercent": 10
    }
  },
  {
    "id": "preset.aged",
    "nameKey": "衰老",
    "preset": {
      "type": "aged",
      "defensePenalty": 1
    }
  },
  {
    "id": "preset.careless",
    "nameKey": "疏忽大意",
    "preset": {
      "type": "careless",
      "chancePercent": 5,
      "incomingDamagePercent": 100
    }
  }
]
```

## 10类战术预设与组合

R 1.0.4起支持以下10类，`presets` 最多16项，可与既有12类及 `nativeEffects` 组合。数值、来源条件和光环半径均由JSON配置。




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

`source` 和 `recipients` 沿用[通用军令](COMMAND_ORDERS.md)的选择器：categories、abilities、terrains、buildings、conditions、minHealth、maxHealth，以及recipients的radius、count、other、own、allied、sort。省略recipients时只作用本部，半径0。默认本国；allied:true包含外交友军。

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



以下4项覆盖全部10类机制，可作为独立技能定义注册；[完整示例](../../examples/tactical-presets/README.md)含注册和三种绑定。[完整参数、叠加与保存规则](TACTICAL_PRESET_COMPOSITION.md)。


```json
[
  {
    "id": "example.breakthrough",
    "nameKey": "突击行军",
    "descriptionKey": "本部步兵每个所属方回合开始移动预算+2，主攻结束后额外获得1次完整行动。对要塞伤害乘1.5。",
    "nativeEffects": [
      {
        "type": "ew4.skill.4",
        "parameters": {
          "multiplier": 1.5
        }
      }
    ],
    "presets": [
      {
        "type": "movement_support",
        "source": {
          "categories": [
            "infantry"
          ]
        },
        "bonus": {
          "movement": 2
        }
      },
      {
        "type": "extra_action",
        "source": {
          "categories": [
            "infantry"
          ]
        },
        "perTurn": 1
      }
    ]
  },
  {
    "id": "example.layered_command",
    "nameKey": "梯次协同",
    "descriptionKey": "本国步兵在来源3格内主攻伤害+15%，2格内所受反击伤害−15%，1格内最大射程+1；1格内无将步兵按满血档位结算攻击次数。",
    "presets": [
      {
        "type": "combat_support",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "radius": 3,
          "count": 32
        },
        "bonus": {
          "attack": 0.15
        }
      },
      {
        "type": "combat_support",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "radius": 2,
          "count": 32
        },
        "bonus": {
          "counterDefense": 0.15
        }
      },
      {
        "type": "range_support",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "radius": 1,
          "count": 32
        },
        "bonus": {
          "range": 1
        }
      },
      {
        "type": "full_strength",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "conditions": [
            "no_commander"
          ],
          "radius": 1,
          "count": 32
        }
      }
    ]
  },
  {
    "id": "example.cohesion",
    "nameKey": "整队互助",
    "descriptionKey": "所属方回合开始，为2格内生命比例最低的3支受损本国步兵各恢复6点或最大生命的8%，取较大值；另使2格内士气最低的3支本国步兵恢复至正常。",
    "presets": [
      {
        "type": "recovery_support",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "conditions": [
            "damaged"
          ],
          "radius": 2,
          "count": 3
        },
        "bonus": {
          "heal": 6,
          "healFraction": 0.08
        }
      },
      {
        "type": "morale_support",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "radius": 2,
          "count": 3,
          "sort": "morale"
        },
        "bonus": {
          "moraleFloor": 0
        }
      }
    ]
  },
  {
    "id": "example.pursuit",
    "nameKey": "战果接续",
    "descriptionKey": "1格内处于高昂士气的本国步兵主攻击毁目标后恢复攻击并保留战前剩余移动，每队每个所属方回合1次。本部击毁后为1格内生命比例最低的2支其他本国步兵各恢复最大生命的10%，并为士气最低的1支其他本国步兵鼓舞一级；两种支援各每回合1次。",
    "presets": [
      {
        "type": "kill_continuation",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "conditions": [
            "high_morale"
          ],
          "radius": 1,
          "count": 32
        },
        "perTurn": 1
      },
      {
        "type": "battle_recovery",
        "trigger": "kill",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "other": true,
          "radius": 1,
          "count": 2
        },
        "bonus": {
          "healFraction": 0.1
        },
        "perTurn": 1
      },
      {
        "type": "battle_morale",
        "trigger": "kill",
        "recipients": {
          "categories": [
            "infantry"
          ],
          "other": true,
          "radius": 1,
          "count": 1,
          "sort": "morale"
        },
        "bonus": {
          "moraleChange": 1
        },
        "perTurn": 1
      }
    ]
  }
]
```

## 原版40种技能效果

R内置类型为 `ew4.skill.0`—`ew4.skill.39`，内部编号从0开始。直接给绑定的 `skills[].id` 填原版类型即可沿用原规则；需要单独调数值并组合成新技能时，使用 `nativeEffects`：


```json
[
  {
    "id": "my.siege_supply",
    "nameKey": "攻城补给",
    "kind": "passive",
    "nativeEffects": [
      {
        "type": "ew4.skill.4",
        "parameters": {
          "multiplier": 1.5
        }
      },
      {
        "type": "ew4.skill.26",
        "parameters": {
          "percent": 50
        }
      }
    ]
  }
]
```

| 类型ID | 原版名称／效果 | 原版默认参数 |
| --- | --- | --- |

| `ew4.skill.0` | 旗手资格 | 无数值参数 |

| `ew4.skill.1` | 地理学：普通地形机动 | 无数值参数 |

| `ew4.skill.2` | 防火 | 无数值参数 |

| `ew4.skill.3` | 领导力：低落士气保护 | 无数值参数 |

| `ew4.skill.4` | 间谍：对要塞伤害倍率 | `multiplier: 1.5` |

| `ew4.skill.5` | 炮兵忽略回避 | 无数值参数 |

| `ew4.skill.6` | 工程学：炮兵移动加成 | `bonus: 2` |

| `ew4.skill.7` | 弹道：炮兵攻击下限加成 | `bonus: 1` |

| `ew4.skill.8` | 炸药：炮兵攻击上限加成 | `bonus: 1` |

| `ew4.skill.9` | 骑兵忽略回避 | 无数值参数 |

| `ew4.skill.10` | 奇袭：骑兵攻击上限加成 | `bonus: 1` |

| `ew4.skill.11` | 机动：骑兵攻击下限加成 | `bonus: 1` |

| `ew4.skill.12` | 阵型：步兵攻击上限加成 | `bonus: 1` |

| `ew4.skill.13` | 步兵战术：步兵攻击下限加成 | `bonus: 1` |

| `ew4.skill.14` | 步兵忽略回避 | 无数值参数 |

| `ew4.skill.15` | 步兵残血时保持攻击档位 | 无数值参数 |

| `ew4.skill.16` | 舵手：舰船承伤倍率 | `multiplier: 0.9` |

| `ew4.skill.17` | 水手：运输海战保护 | 无数值参数 |

| `ew4.skill.18` | 航海术：舰船移动加成 | `bonus: 1` |

| `ew4.skill.19` | 贵族：爵位经验倍率 | `multiplier: 1.5` |

| `ew4.skill.20` | 战争专家：军衔经验专家 | `multiplier: 1.4` |

| `ew4.skill.21` | 战争大师：军衔经验大师 | `multiplier: 1.8` |

| `ew4.skill.22` | 后勤学：免粮与缺粮保护 | 无数值参数 |

| `ew4.skill.23` | 经济专家：驻地经济专家 | `multiplier: 1.4` |

| `ew4.skill.24` | 经济大师：驻地经济大师 | `multiplier: 1.8` |

| `ew4.skill.25` | 伪装：碉堡金币支付比例 | `percent: 50` |

| `ew4.skill.26` | 运输：运输／补充金币支付比例 | `percent: 50` |

| `ew4.skill.27` | 战壕：战壕金币支付比例 | `percent: 50` |

| `ew4.skill.28` | 栅栏：栅栏金币支付比例 | `percent: 50` |

| `ew4.skill.29` | 围城术：建筑回避处理 | 无数值参数 |

| `ew4.skill.30` | 建筑学：建筑升级金币／工业支付比例 | `percent: 60` |

| `ew4.skill.31` | 攻击战术：主攻按上限取值概率 | `percent: 10` |

| `ew4.skill.32` | 防御战术：受主攻时伤害降至最低的概率 | `percent: 10` |

| `ew4.skill.33` | 步兵教学：步兵整编传授 | `gain: 1`、`maximum: 5` |

| `ew4.skill.34` | 骑兵教学：骑兵整编传授 | `gain: 1`、`maximum: 5` |

| `ew4.skill.35` | 炮兵教学：炮兵整编传授 | `gain: 1`、`maximum: 5` |

| `ew4.skill.36` | 海军教学：海军整编传授 | `gain: 1`、`maximum: 5` |

| `ew4.skill.37` | 要塞教学：要塞整编传授 | `gain: 1`、`maximum: 5` |

| `ew4.skill.38` | 商业教学：商业整编传授 | `gain: 1`、`maximum: 5` |

| `ew4.skill.39` | 行军教学：移动整编传授 | `gain: 1`、`maximum: 5` |


`parameters` 省略时继承本Mod的原版技能参数覆盖。`multiplier` 直接乘算，`bonus` 为整数加值，费用 `percent:50` 表示支付原价50%，触发 `percent:10` 表示10%概率。整编使用 `gain/maximum`。原版兵种、将领、账户和行动资格保留；同类型参数按既有优先级取强值。完整规则见 [原版效果组合](NATIVE_SKILL_COMPOSITION.md)。

## 3种战役技能接口

以下是三个独立定义，可加入同一技能数组。比例0.15表示15%；每项的完整参数和状态寿命见 [战役技能](TACTICAL_SKILLS.md)。


```json
[
  {
    "id": "my.maneuver",
    "nameKey": "协同机动",
    "kind": "active",
    "target": "self",
    "range": 2,
    "endsAction": false,
    "maneuver": {
      "maximumOthers": 3,
      "movement": 2,
      "protectionTurns": 2,
      "netDistance": 2,
      "attackPenalty": 0.15,
      "counteroffensive": 0.2,
      "evasion": 0.15,
      "evasionCeiling": 0.5,
      "ignoreRetention": 0.5,
      "recipientCategories": [
        "infantry",
        "cavalry"
      ],
      "excludedAbilities": []
    }
  },
  {
    "id": "my.territory_aura",
    "nameKey": "领土支援",
    "kind": "passive",
    "territoryAura": {
      "radius": 1,
      "attack": 0.15,
      "defense": 0.15
    }
  },
  {
    "id": "my.recovery_network",
    "nameKey": "恢复网络",
    "kind": "passive",
    "recoveryNetwork": {
      "buildings": [
        "city",
        "industry",
        "stable",
        "farmland"
      ],
      "categories": [
        "infantry",
        "cavalry"
      ],
      "excludedAbilities": [],
      "facilityRadius": 1,
      "perFacility": 2,
      "facilityHealing": 4,
      "adjacentRadius": 1,
      "adjacentHealing": 6,
      "facilityEffect": "my.network.facility",
      "adjacentEffect": "my.network.adjacent"
    }
  }
]
```

`maneuver` 是可选择额外本国部队的主动机动，后端验证距离与行动资格；`territoryAura` 按实际领土归属和位置提供支援；`recoveryNetwork` 按设施／近身范围选择受益者，同类别恢复取高。恢复类别使用作者稳定ID。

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


```json
[
  {
    "id": "example.summon",
    "nameKey": "召集步兵",
    "descriptionKey": "在三格内友方或无主空地生成一队法国线列步兵，新部队本回合不可行动。",
    "kind": "active",
    "target": "cell",
    "range": 3,
    "cooldown": 3,
    "cost": {
      "money": 5,
      "industry": 0,
      "food": 0
    },
    "effects": [
      {
        "event": "skill.activate",
        "operation": "summon",
        "profile": "ew4.unit.fra.line_infantry.0",
        "value": 1
      }
    ]
  },
  {
    "id": "example.teleport",
    "nameKey": "战术转移",
    "descriptionKey": "传送到三格内友方或无主空地，不占领沿途领土，结束行动。",
    "kind": "active",
    "target": "cell",
    "range": 3,
    "cooldown": 2,
    "cost": {
      "money": 3,
      "industry": 0,
      "food": 0
    },
    "effects": [
      {
        "event": "skill.activate",
        "operation": "teleport"
      }
    ]
  },
  {
    "id": "example.blast",
    "nameKey": "范围炮击",
    "descriptionKey": "对选定地块及相邻一圈非友军造成15乘技能等级的直接伤害。",
    "kind": "active",
    "target": "cell",
    "range": 3,
    "cooldown": 2,
    "cost": {
      "money": 4,
      "industry": 2,
      "food": 0
    },
    "effects": [
      {
        "event": "skill.activate",
        "operation": "damage",
        "scope": "area",
        "radius": 1,
        "relation": "enemy",
        "value": 15,
        "script": "rewrite/scripts/abilities.lua",
        "function": "blast"
      }
    ]
  },
  {
    "id": "example.rally",
    "nameKey": "群体急行军",
    "descriptionKey": "自身及相邻友军获得两回合鼓舞，并恢复3点移动力。不会重置已经结束的行动。",
    "kind": "active",
    "target": "self",
    "range": 0,
    "cooldown": 2,
    "endsAction": false,
    "effects": [
      {
        "event": "skill.activate",
        "operation": "apply_status",
        "scope": "area",
        "radius": 1,
        "relation": "ally",
        "status": "example.vigor",
        "duration": 2
      },
      {
        "event": "skill.activate",
        "operation": "movement",
        "scope": "area",
        "radius": 1,
        "relation": "ally",
        "value": 3
      }
    ]
  },
  {
    "id": "example.poison",
    "nameKey": "毒弹",
    "descriptionKey": "对三格内非友军施加三回合中毒，最多三层。",
    "kind": "active",
    "target": "enemy",
    "range": 3,
    "cooldown": 1,
    "effects": [
      {
        "event": "skill.activate",
        "operation": "apply_status",
        "status": "example.poisoned",
        "duration": 3
      }
    ]
  },
  {
    "id": "example.cleanse",
    "nameKey": "解毒",
    "descriptionKey": "清除三格内一支友军的中毒状态。",
    "kind": "active",
    "target": "ally",
    "range": 3,
    "cooldown": 1,
    "endsAction": false,
    "effects": [
      {
        "event": "skill.activate",
        "operation": "remove_status",
        "status": "example.poisoned"
      }
    ]
  }
]
```

原文件的完整入口、状态与Lua位于 [六技能示例](../../examples/common-skills/README.md)。这六项是可复制的内容定义，R执行它们的通用操作；引用含script的定义时，把配套脚本和状态一起加入包。其他可用普通操作还有 `heal/money/industry/food/morale` 以及伤害、移动和属性修正，见 [完整事件与操作接口](RULE_EXTENSIONS.md)。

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


```json
[
  {
    "id": "my.first_river",
    "nameKey": "渡河准备",
    "kind": "passive",
    "order": {
      "mode": "plan",
      "event": "start",
      "plan": "first_river"
    }
  }
]
```

`first_river` 是每回合首条渡河的已有军令机制；新增 `hydrology` 预设持续忽略河流的满移动预算消耗。两者使用不同配置入口。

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

| `advance` | 攻击后推进 |

| `advance_inspire` | 推进并鼓舞 |

| `advance_two_stage` | 两段推进 |

| `air_close_support` | 近距航空支援 |

| `air_evasion` | 航空回避 |

| `air_kill_shock` | 航空歼敌震慑 |

| `air_morale` | 航空士气 |

| `air_spotting` | 航空侦察标记 |

| `air_spot_action` | 侦察后的行动 |

| `payload_action` | 载荷行动 |

| `artillery_handoff` | 炮兵观测交接 |

| `assault_suppress` | 突击压制 |

| `attack_or_kill_shock` | 攻击或歼敌震慑 |

| `attacker_morale` | 主攻士气 |

| `battle_confusion_escape` | 战斗混乱后脱离 |

| `bombard_confusion` | 炮击混乱 |

| `bombard_suppress` | 炮击压制 |

| `calibration` | 射击校准 |

| `choose` | 分支选择 |

| `choose_artillery_mark` | 选择炮兵标记分支 |

| `choose_confusion_protection` | 选择混乱防护分支 |

| `choose_infantry_mark` | 选择步兵标记分支 |

| `choose_intel_protection` | 选择情报防护分支 |

| `choose_low_morale_cover` | 选择低士气掩护分支 |

| `choose_morale_chain` | 选择士气连锁分支 |

| `choose_morale_city` | 选择城市士气分支 |

| `choose_reactivate_intel_kill` | 选择恢复行动／情报／歼敌分支 |

| `choose_swap_on_defend` | 受击后选择换位 |

| `choose_swap_on_shock` | 震慑后选择换位 |

| `city_direction` | 城市方向协同 |

| `city_rally` | 城市集结鼓舞 |

| `combined_breach` | 合兵突破 |

| `combined_shock` | 合兵震慑 |

| `confuse_half` | 混乱联动 |

| `construction_finish` | 完成建设 |

| `counter_heal` | 反击恢复 |

| `counter_resolve` | 反击决心 |

| `counter_shock` | 反击震慑 |

| `damage_redirect` | 伤害分担 |

| `different_type_terrain` | 异兵种地形协同 |

| `discipline` | 纪律 |

| `encircled_target` | 围攻目标 |

| `enemy_terrain` | 敌方地形联动 |

| `engineer_construction` | 工兵建设 |

| `extract_vulnerable` | 撤出脆弱部队 |

| `extract_weaker` | 撤出较弱部队 |

| `first_river` | 首条渡河豁免 |

| `food_income` | 粮食收入 |

| `forest_ambush` | 森林伏击 |

| `forest_escape` | 森林脱离 |

| `forest_shock` | 森林震慑 |

| `industry_income` | 工业收入 |

| `infantry_artillery` | 步炮协同 |

| `intel_range` | 情报射程 |

| `intel_range_city` | 城市情报射程 |

| `intel_terrain` | 情报地形联动 |

| `intelligence_warning` | 情报预警 |

| `kill_shock_advance` | 歼敌震慑与推进 |

| `landing_guard` | 登陆防护 |

| `landing_recovery` | 登陆恢复 |

| `lateral` | 横向机动 |

| `master_training_health` | 高级训练生命 |

| `morale_guard` | 士气防护 |

| `mutual_guard` | 相互掩护 |

| `naval_block` | 舰船封锁 |

| `naval_swap` | 舰船换位 |

| `net_movement_attack` | 净位移攻击 |

| `net_movement_shock` | 净位移震慑 |

| `next_ally_movement_on_kill` | 歼敌后友军机动 |

| `next_attack_on_defend` | 受击后下次攻击 |

| `next_attack_on_kill` | 歼敌后下次攻击 |

| `next_movement_on_defend` | 受击后下次机动 |

| `own_road` | 本方道路机动 |

| `pre_morale` | 先行士气 |

| `rear_city_road` | 城市／道路后撤 |

| `rear_guard` | 后卫掩护 |

| `road_recipient` | 道路受益部队 |

| `siege_followup` | 攻城后续行动 |

| `splash_protection` | 溅射防护 |

| `survive` | 生存保留 |

| `swap_flank` | 换位侧击 |

| `teaching_income` | 教学收入 |

| `terrain_sequence` | 地形序列 |

| `training_health` | 训练生命 |

| `transport_protection` | 运输防护 |

| `vulnerable_pair` | 脆弱组合换位 |

| `weaker_guard` | 掩护较弱部队 |

| `op_swap` | 参谋换位 |

| `op_recruit` | 招军行动 |

| `op_relocate` | 转移阵地 |

| `op_entrench` | 阵地固守 |

| `op_mountain` | 山地行动 |

| `op_retreat` | 撤退行动 |

| `op_recover` | 恢复整顿 |

| `op_delay` | 迟滞行动 |

| `op_artillery` | 炮兵协同动作 |

| `op_contact` | 联络行动 |

| `op_air_ground` | 空地协同动作 |

| `op_cavalry` | 骑兵协同动作 |

| `op_sabotage` | 破袭行动 |

| `op_armor` | 装甲协同动作 |


## 军令选择与战斗条件

`source/recipients/enemy/secondaryEnemy.conditions` 使用下列58个选择条件；同一数组为AND。


`ground`、`mobile`、`self`、`armor`、`not_armor`、`infantry_or_armor`、`engineer`、`own`


`city`、`settled`、`city_near`、`city_two`、`port_two`、`port_near`、`airport`、`no_building`


`damaged`、`fresh`、`not_attacked`、`spent`、`stationary`、`last_stationary`、`low_morale`、`normal_morale`


`vulnerable`、`weaker`、`morale_susceptible`、`infantry_near`、`artillery_near`、`armor_near`、`naval_near`、`no_artillery_two`


`river_near`、`city_or_river`、`city_or_road`、`city_or_forest`、`infantry_field_near`、`two_categories_near`、`infantry_armor_pair`、`port_or_coast_near`


`enemy_territory`、`air_ground_weapon`、`fighter`、`own_enemy_adjacent`、`siege_flanker`、`fortified`、`under_construction`、`city_or_mountain`


`infantry_pair_if_cavalry`、`fighter_near`、`city_or_port`、`attacked_since_end`、`attacked_fort`、`killed_city`、`air_attack`、`naval_attack`


`landed`、`two_allies`



`order.conditions` 还可使用下列35个战斗条件。


`main`、`counter`、`first`、`first_attack`、`first_defense`、`first_air_defense`、`adjacent`、`distant`


`enemy_ground`、`enemy_mobile`、`enemy_infantry`、`enemy_naval`、`enemy_air`、`enemy_cavalry`、`enemy_armor`、`enemy_fort`


`enemy_city_nonfort`、`enemy_siege`、`enemy_building`、`enemy_field`、`enemy_nonarmor_field`、`enemy_low`、`enemy_healthy`、`enemy_low_morale`


`enemy_isolated`、`enemy_mountain_forest`、`enemy_forest_fort`、`flanking`、`two_flanking`、`infantry_flanking`、`other_type_flanking`、`first_against_target`


`other_type_hit`、`infantry_hit`、`kill`


## 维护与校验

此册由 `tools/build_preset_catalog.py` 从R通用层的预设类型、原版默认参数、实际示例JSON及军令校验名单生成。新增机制后同步用途索引，再运行脚本；`--check` 校验文档是否与当前源一致，并检查全部JSON代码块。

预设类型、原版类型和军令机制使用各自的稳定键；Mod作者自定的技能ID通过注册与绑定调用这些键。后续Mod继续继承R的原查询、分片、随机序列、资源寿命和存档入口。
