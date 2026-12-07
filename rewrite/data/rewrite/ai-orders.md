# 部队协防命令

直接打开 APK 内的 `assets/rewrite/ai-orders.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`aiOrders`；JSON 中引用为 `rewrite/ai-orders.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/AI_DEFEND_ORDERS.md)。

填写格式和相关子接口见上述说明。改好后保存 APK 并签名安装。
