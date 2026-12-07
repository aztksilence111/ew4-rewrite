# 独立兵种招募

直接打开 APK 内的 `assets/rewrite/unit-recruitment.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`unitRecruitment`；JSON 中引用为 `rewrite/unit-recruitment.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/INDEPENDENT_UNITS.md)。

填写格式和相关子接口见上述说明。改好后保存 APK 并签名安装。
