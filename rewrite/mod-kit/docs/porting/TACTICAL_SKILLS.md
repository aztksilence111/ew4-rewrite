# 制作机动技能、领土光环与恢复网络

包内位置：`assets/rewrite/definitions/skills.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这三类技能适合“带附近部队机动”“在特定领土作战获得加成”“按设施恢复兵力”等玩法。在 API 3 技能定义中选用对应字段，再绑定给需要的将领或兵种。

| 需求 | 字段 | 技能种类 |
| --- | --- | --- |
| 发动一次编队机动 | `maneuver` | 主动，目标为自身 |
| 在非友方领土提供攻防加成 | `territoryAura` | 被动 |
| 按设施和近身范围恢复部队 | `recoveryNetwork` | 被动 |

R 1.0.2 包含这些接口，源码入口为 `Ew4.Core/TacticalSkills.cs`。定义与绑定步骤见[技能接口](RULE_EXTENSIONS.md)。

## 编队机动：maneuver

### 发动和选人

`maneuver` 用于 `kind: active, target: self, endsAction: false`。额外目标通过 `/api/action` 的 `units` 数组提交，本部自动计入；不提交或空数组表示只作用本部。接口返回 `multiple`、`maximumTargets`、`includesSelf`、可选对象和冷却。服务端拒绝重复、自身、非本国、超距、已移动/攻击、运输态及不符合兵种配置的额外目标；客户端限制不替代服务端验证。

### 参数和持续时间

可配字段为 `maximumOthers`（0～16）、`movement`（0～2）、`protectionTurns`（固定 2）、`netDistance`、`attackPenalty`、`counteroffensive`、`evasion`、`evasionCeiling`、`ignoreRetention`、`recipientCategories`、`excludedAbilities`。百分比用 0～1 的小数。

本部须为地面机动队，在首次行动前发动。新增移动与既有扩展移动预算取高，移动路线和行动限制照常计算。保护与反攻实时检查来源距离；首轮进攻惩罚持续作用于首轮。

固定受益名单、授予格、首轮结束格、反攻资格与首次攻击履历保存在单位的 `maneuvers`。来源或受益者换将撤销；来源退场/解绑不再生效；升级保留，预览不消费，合法攻击提交才消费反攻。将领技能冷却按将领与实例保存，不能靠换部队刷新。移动/攻击履历阻止连击保留行动时再补开技能。第三个本方回合开始保护到期。

### 加成怎样合并

新增回避作用于地面机动队受到的普通主攻；反击、溅射、航空、舰艇和固定火力使用各自结算。先按原始回避算出可补部分，经过原破回避分支后保留配置份额；忽略建筑时，非建筑保护仍有效。

- 等价新增减伤与领土防护取高，共用专属 25%／总 40% 预算。
- 专属增伤上限 35%，与通用增伤合计上限 50%。
- 首轮负修正单独相乘，原地形、建筑回避及原版技能继续结算。

## 领土光环：territoryAura

`territoryAura` 用于被动，可配 `radius`、`attack`、`defense`。判断来源实际控制者，缺失时查辖区中心；本国和外交友方不触发，未知归属不触发。受益者限本部及指定半径内本国地面单位，同格其他单位不因共格受益。同名/同类光环取高；普通主攻与反击有效，溅射通道不接入。

## 恢复网络：recoveryNetwork

`recoveryNetwork` 用于被动，可配 `buildings`、`categories`、`excludedAbilities`、`facilityRadius`、`perFacility`、`facilityHealing`、`adjacentRadius`、`adjacentHealing`、`facilityEffect`、`adjacentEffect`。

每个本国有效设施独立选人，依次按生命比例、距离、稳定 ID 排序。全部名单取自恢复前的同一份状态，重叠选中后保留名单。近身恢复选择本部周围的其他格，可包含非步骑地面队。

按单位与效果类别取最高，再把不同类别相加，无额外总量封顶。类别名为Mod自定义稳定ID；设施类型、位置或来源不同不自动成为新类别。同类多个来源同一快照合并；所属国/类别/轮次履历防止读档或换将重复恢复。独立恢复技能保留各自效果，最终不超损失生命。

## 校验与保存

这三类配置各自写在专用字段中，同一技能的普通 `effects` 留空。导入时检查 API 版本、技能种类、范围、百分比和恢复类别；未配置的技能继续沿用原效果。

检查发动资格、受益名单、持续回合和恢复去重，再保存、读档复查。源码专项入口为 `--tactical-skills-only`，覆盖定义、战斗、回合、AI 和客户端命令。
