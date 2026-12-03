# 多主副兵种属性

入口字段：`unitTypes`；资源路径：`rewrite/unit-types.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/UNIT_TYPES.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema":1,
  "types":{"demo.motorized":{"nameKey":"摩托化","ability":"demo.motorized","damageCategory":"cavalry"}},
  "profiles":{
    "ew4.unit.fra.light_infantry.0":{
      "primaryTypes":["infantry","cavalry"],
      "secondaryTypes":["demo.motorized"],
      "stars":{"mode":"primary"},
      "primaryStars":{"mode":"max"},
      "counters":{"mode":"max"},
      "counterScope":"matched",
      "categoryEffects":"stack"
    }
  }
}
```
