# 技能界面排列

直接打开 APK 内的 `assets/rewrite/presentation/skill-layout.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`presentation`；JSON 中引用为 `rewrite/presentation/skill-layout.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "commander": {"mode": "grid", "columns": 2, "gap": 4, "iconSize": 19, "maxHeight": 74},
  "unit": {"mode": "list", "columns": 1, "gap": 4, "iconSize": 19, "maxHeight": 130}
}
```
