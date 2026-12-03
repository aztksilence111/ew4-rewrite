# 将领技能名称与原数值

入口字段：`skillSettings`；资源路径：`rewrite/SkillSettings.json`。已在 `extension.json` 注册。

空文件应写 `[]`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/NUMERIC_SETTINGS.md)。

## 直接编辑原属性

本文件已展开原版实际使用的属性和数值，不再只提供空模板。保留 `emptyTemplates:true` 与现有路径；完整原值表表示继承默认规则，不改变原存档身份。修改后重新封包导入，无须重编 APK；加载后使用缓存，局内不读取 JSON。

共29种技能、36个参数，每行包含Id、Name和具名参数。[技能数值对照](definitions/numeric-skills.md)。

该接口的完整示例与相关子接口见上述说明，填写后重新校验、封包并导入。
