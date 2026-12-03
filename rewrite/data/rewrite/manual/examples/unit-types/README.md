# 多主兵种与副兵种示例

法国一编轻步兵配置步兵、骑兵两个主类，再追加使用独立将领能力栏的摩托化副类。物理模板保留原步兵，主类星级取高；所有类别适用技能、装备加成。克制按本次命中的类别取高，单一克制不混入中性分支。

把 `rewrite/` 放入作者覆盖目录，通过正式作者工具 Seal／Validate，再在包含本接口的新宿主导入；既有 0.2.52 及更早宿主不支持。此处仅保留源码。

`stars.mode=max/weighted/sum` 允许副类也参与星级，`primaryStars` 仅设置多个主类之间的合并。`counters/primaryCounters` 同理。加权须为参与的每个类型填写正权重。

完整字段、公式和计算顺序见[多兵种接口](../../docs/porting/UNIT_TYPES.md)，能力培养见[将领能力栏](../../docs/porting/COMMANDER_ABILITIES.md)。
