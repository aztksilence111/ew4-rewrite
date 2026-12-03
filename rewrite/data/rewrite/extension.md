# 扩展注册入口

[全部内置接口](README.md)。入口只登记路径，技能对象应写在 definitions/skills.json 的数组中。

`schema:1`、`apiVersion:3`、`emptyTemplates:true` 保留。空配置继承原规则，已有字段和路径不能重复。scripts 是 Lua 路径数组。其他字段的类型与内容见各同名 .md。
