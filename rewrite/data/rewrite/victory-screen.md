# 结算界面

直接打开 APK 内的 `assets/rewrite/victory-screen.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`victoryPresentation`；JSON 中引用为 `rewrite/victory-screen.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/VICTORY_MODDING.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "conquest1": {
    "victoryTitle":"阶段胜利",
    "defeatTitle":"阶段失败",
    "bindings":{
      "name":"scenario_name", "round":"round_value", "awardMedals":"reward_value",
      "collectedMedals":"collected_value", "stars":"rating", "generals":"officers",
      "continue":"next", "restart":"retry", "exit":"leave"
    },
    "layout":{
      "attributes":{"w":"420","h":"256"},
      "children":[
        {"attributes":{"id":"scenario_name","type":"text","x":"16","y":"32","w":"388","h":"22","font":"font_text_2","align":"center"}},
        {"attributes":{"id":"rating","type":"listbox","x":"175","y":"59","w":"75","h":"15","interval":"2"}},
        {"attributes":{"id":"round_label","type":"text","x":"20","y":"83","w":"75","h":"20","text":"text_round"}},
        {"attributes":{"id":"round_value","type":"text","x":"96","y":"83","w":"60","h":"20"}},
        {"attributes":{"id":"reward_label","type":"text","x":"160","y":"83","w":"50","h":"20","text":"text_award"}},
        {"attributes":{"id":"reward_icon","type":"image","x":"215","y":"85","w":"13","h":"13","name":"medals.png"}},
        {"attributes":{"id":"reward_value","type":"text","x":"234","y":"83","w":"55","h":"20"}},
        {"attributes":{"id":"collected_label","type":"text","x":"288","y":"83","w":"50","h":"20","text":"text_gain"}},
        {"attributes":{"id":"collected_value","type":"text","x":"342","y":"83","w":"62","h":"20"}},
        {"attributes":{"id":"officers","type":"listbox","x":"20","y":"118","w":"380","h":"62"}},
        {"attributes":{"id":"next","type":"tmp_button","x":"52","y":"202","w":"120","h":"35","frm1":"btn_common_green.png","text":"btn_continue","font":"font_text_3"}},
        {"attributes":{"id":"retry","type":"tmp_button","x":"52","y":"202","w":"120","h":"35","frm1":"btn_common_green.png","text":"btn_restart","font":"font_text_3"}},
        {"attributes":{"id":"leave","type":"tmp_button","x":"248","y":"202","w":"120","h":"35","frm1":"btn_common_blue.png","text":"btn_exit","font":"font_text_3"}}
      ]
    }
  }
}
```
