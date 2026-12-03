# 空地分层

入口字段：`unitLayers`；资源路径：`rewrite/unit-layers.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/UNIT_LAYERS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "enabled": true,
  "surfaceCapacity": 1,
  "airCapacity": 1,
  "profiles": {
    "ew4.unit.fra.light_infantry.0": {
      "layer": "air",
      "occupies": ["air", "surface"],
      "attackLayers": ["air", "surface"]
    },
    "ew4.unit.fra.militia.0": {
      "layer": "air",
      "attackLayers": ["air"]
    }
  }
}
```
