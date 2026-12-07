# 账户、商品、任务、成就与奖励

直接打开 APK 内的 `assets/rewrite/metagame.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`metagame`；JSON 中引用为 `rewrite/metagame.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/METAGAME_AND_BRIEFING.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema": 1,
  "objectives": [{
    "id": "demo.first-commander",
    "kind": "task",
    "name": "首位将领",
    "description": "获得任意一位将领",
    "conditions": [{"type": "commanderOwned", "count": 1}],
    "reward": {},
    "internal": true
  }]
}
```

## 同款装备

`equipment` 控制每位将领的同款装备。默认允许重复，只受装备槽与库存约束；`allowDuplicates:false` 将同款限制为一件。`maximumCopiesPerCommander` 可为任意正整数或null；上限可以大于当前槽数，实际取槽数与同款上限的较小值。例如上限8、槽数2时最多2件，扩展到10槽后最多8件。卸下操作每次移除一件。

```json
{"schema":1,"equipment":{"allowDuplicates":true,"maximumCopiesPerCommander":8}}
```
