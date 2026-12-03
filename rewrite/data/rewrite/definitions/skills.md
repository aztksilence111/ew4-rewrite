# 自定义技能（含原版效果组合、战术与指令）

入口字段：`skills`；资源路径：`rewrite/definitions/skills.json`。已在 `extension.json` 注册。

空文件应写 `[]`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

原版技能拼接使用 [nativeEffects](../manual/docs/porting/NATIVE_SKILL_COMPOSITION.md)；普通效果、战术和指令均写在此技能数组内，无须另造入口。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
[
  {"id": "demo.teach.air", "nameKey": "航空教学", "descriptionKey": "整编时使接收将领的航空能力增加两星", "kind": "passive", "effects": []}
]
```
