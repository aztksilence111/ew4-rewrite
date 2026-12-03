# 原版效果组合示例

需要支持 `nativeEffects` 的新版 R，现有正式版 0.2.52 不支持。

此目录是 API 3 最小作者覆盖源码：向 `ew4.commander.1` 追加攻城补给和坚毅传习，分别组合攻城／炮兵移动／补充费用，以及领导力／防御战术／步兵整编传授。

把 `rewrite/` 合并到作者工程，已有 `extension.json` 时合并注册字段。修改绑定的将领 ID、新技能 ID 和 `instanceId`，通过普通作者工具封包、验证、导入。名称和说明使用直接中文，可另补 `icon`。

`rewrite/definitions/skills.json` 中每个 `nativeEffects` 项包含原版内部零基编号 `type` 和可选 `parameters`。修改参数无需 Lua 或引擎重编译。字段、全部类型、取值和适用条件见[接口文档](../../docs/porting/NATIVE_SKILL_COMPOSITION.md)。
