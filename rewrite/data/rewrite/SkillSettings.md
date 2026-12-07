# 将领技能名称与原数值

直接打开 APK 内的 `assets/rewrite/SkillSettings.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`skillSettings`；JSON 中引用为 `rewrite/SkillSettings.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `[]`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/NUMERIC_SETTINGS.md)。

## 直接编辑原属性

本文件已展开原版实际使用的属性和数值，不再只提供空模板。保留 `emptyTemplates:true` 与现有路径；完整原值表表示继承默认规则，不改变原存档身份。修改后保存 APK、签名安装；启动时解析配置，局内使用已加载的参数。

共29种技能、36个参数，每行包含Id、Name和具名参数。[技能数值对照](definitions/numeric-skills.md)。

填写格式和相关子接口见上述说明。改好后保存 APK 并签名安装。
