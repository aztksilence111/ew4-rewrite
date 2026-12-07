# 自定义技能（含原版效果组合、战术与指令）

直接打开 APK 内的 `assets/rewrite/definitions/skills.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`skills`；JSON 中引用为 `rewrite/definitions/skills.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `[]`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

原版技能拼接使用 [nativeEffects](../manual/docs/porting/NATIVE_SKILL_COMPOSITION.md)；普通效果、战术和指令均写在此技能数组内，无须另造入口。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
[
  {"id": "demo.teach.air", "nameKey": "航空教学", "descriptionKey": "整编时使接收将领的航空能力增加两星", "kind": "passive", "effects": []}
]
```
