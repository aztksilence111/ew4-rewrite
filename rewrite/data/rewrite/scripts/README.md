# Lua 脚本

脚本放在本目录，按 `rewrite/scripts/名称.lua` 引用。extension.json 的 scripts 默认空数组，可填脚本路径；技能或事件中的 script 引用也会加载脚本。

[函数、上下文与预算](../manual/docs/porting/RULE_EXTENSIONS.md)。空脚本不会自动提供 handler，不生成可执行示例。
