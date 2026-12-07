# AI设定界面

直接打开 APK 内的 `assets/rewrite/ai-control.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`aiControl`；JSON 中引用为 `rewrite/ai-control.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/AI_CONTROL.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "title": "AI设定",
  "buttons": ["指定战斗方针", "框选单位", "指定行动目标", "开始执行", "停止执行"],
  "policies": ["玩家指挥", "0 自由行动", "1 积极进攻", "2 消极进攻", "3 原地防守", "4 逃离战场"],
  "confirmText": "确认",
  "cancelText": "取消",
  "cancelSelectionText": "取消选择",
  "autoBattleText": "自动战斗",
  "unitCountText": "{count} 支部队",
  "goalText": "目标 {cell}",
  "noPolicyText": "未设方针",
  "noGoalText": "未设目标",
  "clearSelectionText": "取消全部选中",
  "goalOrderText": "目标优先顺序",
  "goalCountText": "{count} 个目标",
  "raisePriorityText": "提高优先级",
  "lowerPriorityText": "降低优先级",
  "removeTargetText": "移除目标",
  "targetLimitText": "最多设置32个目标",
  "targetListHeight": 180,
  "panelImage": null,
  "buttonImage": "client/ui/image_ui_hd/btn_common_green.png",
  "pressedButtonImage": "client/ui/image_ui_hd/btn_common_blue.png",
  "confirmImage": "client/ui/image_ui_hd/btn_common_green.png",
  "width": 224,
  "buttonHeight": 40,
  "fontSize": 16,
  "titleFontSize": 20,
  "gap": 10,
  "confirmWidth": 112,
  "confirmHeight": 46,
  "cancelWidth": 100,
  "policyWidth": 236,
  "policyButtonHeight": 36,
  "offsetRight": 0,
  "offsetY": 0,
  "panelColor": "#e9e7e1",
  "headerColor": "#414442",
  "textColor": "#303b36",
  "buttonTextColor": "#ffffff",
  "selectionColor": "#ffe995",
  "taskText": "任务{number}",
  "taskKinds": ["进攻地点", "防守地点", "沿线进攻", "沿线防守"],
  "taskColors": ["#ffe995", "#55d9e8", "#cf8cf3", "#ffad62", "#8ee17b", "#f38eb6", "#83afff", "#e3d36f", "#73d5b5", "#dba6ff", "#f0b69d", "#b3d86b", "#96c9ed", "#e89fe1", "#babdf7", "#dae7a0"],
  "previousTaskText": "上一个任务",
  "nextTaskText": "下一个任务",
  "addTaskText": "新增任务",
  "deleteTaskText": "删除当前任务",
  "radiusText": "防守范围",
  "lineText": "绘制部署线",
  "deployFirstText": "部署完成后进攻",
  "defendGoalText": "指定防守地点",
  "attackGoalText": "指定进攻目标",
  "transferredText": "已转入{count}支部队",
  "deployingText": "部署中",
  "advancingText": "推进中",
  "defendingText": "防守中",
  "unassignedText": "{count}支无可用站位",
  "badgeText": "AI",
  "badgeImage": null,
  "badgeWidth": 20,
  "badgeHeight": 12,
  "badgeX": -10,
  "badgeY": -27,
  "badgeColor": "#343e38",
  "badgeTextColor": "#fff4c5",
  "badgeBorderColor": "#d8d0a2",
  "arrowImage": "arrow_red.png",
  "lineColor": "#ffdb65",
  "lineWidth": 2,
  "dashLength": 8
}
```
