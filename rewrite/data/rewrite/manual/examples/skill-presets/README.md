# 20项预设技能：可直接复制的最小源码

此目录展示12种预设，拆成20项可读技能定义。完整参数和三步调用见 [预设技能指南](../../docs/porting/SKILL_PRESETS.md)。适用于R 1.0.0及后续兼容宿主，旧R0.2.58不支持。

## 文件与实际调用

- [入口](rewrite/extension.json.md)：注册技能，并引用下列三个绑定文件。
- [技能定义](rewrite/definitions/preset-skills.json.md)：按名称分段，每项一组参数；百分比直接写10表示10%，数值可修改。
- [将领调用](rewrite/definitions/commander-bindings.json.md)：给拿破仑 `ew4.commander.1` 追加水文学与教官。
- [兵种调用](rewrite/definitions/unit-bindings.json.md)：给法国一编线列步兵 `ew4.unit.fra.line_infantry.0` 追加交叉火力。
- [装备调用](rewrite/definitions/item-bindings.json.md)：把装备8的旧效果替换为军鼓技能。

其他技能只注册，不自动绑定。需要哪项，把它的 `id` 写入目标绑定的 `skills`，同时给一个唯一的 `instanceId`。`mode:append` 保留原技能；改为replace会替换目标的技能列表。

## 合入自己的Mod

1. 复制此目录下的 `rewrite/definitions/` 到作者覆盖包，按需要选取／重命名技能。
2. 将入口中的新技能路径和绑定路径合并到自己的 `rewrite/extension.json`；已有绑定文件时合并数组条目。
3. 修改绑定的将领／兵种／装备ID及数值，使用原作者工具校验并封包。

JSON使用标准双引号、两空格缩进，不放注释。省略 `descriptionKey` 后，宿主会按数值自动生成说明，便于调参；自定义文案可显式填写该字段。`equipmentItem` 会引用该Mod真实的装备效果；`equipmentEffects` 则用具名字段直接组合。两者二选一。

兵种、将领及装备的调用可以分开使用。只保留需要的入口字段和绑定文件即可；不要把本例的拿破仑／法国步兵／装备8绑定原样加入正式Mod而忘记修改目标。
