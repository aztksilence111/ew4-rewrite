# 多阶段胜负条件与结算界面

包内位置：`assets/rewrite/victory-screen.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这个接口做两件事：让胜负条件随剧情分阶段变化，以及替换胜利/失败结算界面。适用于包含本增补的宿主，旧 0.2.6 发行包不含结算界面绑定。电脑和 Android 共用规则与前端。

完整可打包源码见[三阶段示例](../../examples/victory-stages/README.md)。

多人规则：本地多人保留动态 `victory_rules`。战役由实际外交同盟合计目标、共享胜负；征服按单国完成 `win` 确定胜者；单人失败条件不结束整局。多人使用独立各国结果窗口，不套用本页单人 `victoryPresentation`。事件和当前席位语义见 [SCENARIO_CONTROL](SCENARIO_CONTROL.md)。

## 分阶段更新条件

沿用 `scenarioEvents`，每个阶段执行一次 `victory_rules`，完整替换当前条件；`victory_default` 恢复剧本原规则。条件树字段见[RULE_EXTENSIONS](RULE_EXTENSIONS.md)，事件和选择语义见[SCENARIO_CONTROL](SCENARIO_CONTROL.md)。

阶段用 `event_completed` 或 `state` 记录先后顺序；事件在同一判定点可以连锁执行。一次性阶段不填 `repeat`；需要循环修改时用已有的 `repeat`。阶段条件、已执行事件、当前规则、待选弹窗都随存档保存。

```json
{
  "id":"stage.capture",
  "condition":{"type":"all","conditions":[
    {"type":"event_completed","key":"stage.prepare"},
    {"type":"cells_owned","faction":"@player","cells":[1234]}
  ]},
  "effects":[{"type":"victory_rules","victoryRules":{
    "win":{"type":"round_reached","round":20},
    "lose":{"type":"cells_lost","cells":[1234]},
    "descriptionKey":"守住目标至第20回合"
  }}]
}
```

要点：

- `1234` 必须换成目标剧本的有效格号，`stage.prepare` 必须已声明。
- 中间阶段不要设置"已能立即满足"的最终胜利条件，否则本局会正常结束，不能在结束后再切阶段。可以用未来回合门槛暂缓结算，或由最终事件的 `ending` 明确提交胜负。
- 切换后的规则没有隐含的原版红点限制；若仍需原条件，要显式写进新的组合树。
- 弹窗等待玩家时暂停判定；放在按钮内的更新到确认后才提交。
- `requirePlayerSurvival` 默认 true，胜负同时满足时默认失败优先。

示例流程：第 1 回合安装最终回合门槛；第 2 回合追加资源条件；第 3 回合确认后再替换为存续至第 4 回合。前两阶段都不结束对局。实际 Mod 可以把阶段触发换成占城、击杀、外交、资源或 Lua 条件。

### 条件评级（当前源码）

可选的条件评级：

- 在 `victoryRules` 中设置 `majorVictory` 条件树、`victoryStars`（默认 3）和 `majorVictoryStars`（默认 5）。
- 战役实际获胜后才检查 `majorVictory`：满足用重大胜利星数，否则用普通胜利星数。
- 两值均为 1 至 5，且重大胜利星数要高于普通胜利星数。
- 谓词、引用及 Lua 处理与胜负条件相同，随当前规则和存档保留；正常结算、奖励差额与重复领取保护共用原流程。
- 没有 `majorVictory` 时仍按原版回合阈值评级；征服及本地多人不使用这项覆盖。
- 需要包含此接口的新宿主，尚未进入正式发行包。

例：同在第 10 回合结算，`win` 为第 10 回合且控制接应点，`majorVictory` 为同时控制接应点与主城，`lose` 为司令部队被消灭或期限到仍未控制接应点。主城失守只降评级，不能同时列为即时失败。界面可用 `victoryText`、`bestVictoryText` 分别写简短条件，日期和失败条件留在任务说明中。

## 注册结算界面

在 `rewrite/extension.json` 增加可选路径，与技能布局 `presentation` 分开：

```json
{"schema":1,"apiVersion":1,"scenarioEvents":"rewrite/events.json","victoryPresentation":"rewrite/victory-screen.json"}
```

`victory-screen.json` 是剧本 ID 到界面的字典。`"*"` 是全局默认，精确剧本 ID 优先；普通关和隐藏关 ID 分别配置。没有匹配配置则使用原版完整结算。规则和界面可以分别注册，也可以同时注册。

每个界面配置：

| 字段 | 含义 |
| --- | --- |
| `layout` | 可选完整原生布局树；省略时使用当前 manifest 的 `form_victory` |
| `defeatLayout` | 可选失败布局树；省略时沿用 `layout`，再回退原版 |
| `bindings` | 数据和命令到控件路径的映射；省略整项使用下表原控件名，显式填写时为完整映射 |
| `victoryTitle` / `defeatTitle` | 字符串表键或文字，默认 `title_victory` / `title_failure` |
| `starImage` / `emptyStarImage` | 已登记图集的图片名，默认 `star_middle.png` / `diffcult_1.png` |

| binding 键 | 默认控件 | 数据/操作 |
| --- | --- | --- |
| `name` | `text_battle` | 剧本名 |
| `round` | `text_roundval` | 结束回合 |
| `awardMedals` / `collectedMedals` | `text_award_val` / `text_gain_val` | 后端奖励/当前获得记录 |
| `minimumRatingRound` / `highestRatingRound` | `text_star` / `text_star2` | 评分回合门槛 |
| `thresholds` | `group_starlevel` | 失败/无星时隐藏的门槛组 |
| `stars` | `lbox_stars` | 五个星图 |
| `generals` | `lbox_general` | 派遣将领与空槽、军衔/爵位 |
| `continue` / `restart` / `exit` | `btn_continue` / `btn_restart` / `btn_exit` | 继续、重开、退出，三者必填 |

显式映射中，数据键可以省略或设为 null；三个命令不可省略。胜利隐藏重开，失败隐藏继续。按钮仍执行宿主原操作：继续无下一关时回主菜单，重开使用最初选国。只想换原图，可以直接覆盖对应的 `client/ui/<atlas>/<name>.png`，不需要配置新布局。

## 布局树与资源

布局使用当前 `client/manifest.json.layouts` 的数据格式，可以直接内嵌到配置，免于复制整份 manifest。每个节点为 `{"attributes":{...},"children":[...]}`，叶节点可以省略 children，所有 attributes 值都是字符串。

- 根节点必填 `w`/`h`（80～2048）；子节点必填 id/type。
- 支持 `text`、`image`、`group`、`groupbox`、`listbox`、`grid`、`button`、`tmp_button`、`tmp_intitle`。
- 最多 256 节点/12 层。
- 坐标沿用原版：根窗口顶部 27 像素为宿主标题栏，顶层子控件 y 从 27 开始。
- 常用字段：x/y/w/h，text/font/color/align，image 的 name，按钮 frm1/frm2，容器 children。
- 字体和图片沿用当前 manifest 和内置字库；新增图片名须登记到已支持图集并附 PNG。
- 节点属性和绑定区分大小写。

绑定规则：

- 嵌套控件可以写 `group_id/control_id`，短 ID 须在整棵树中唯一。
- 数据文本绑定到 text，列表绑定到 listbox/group/groupbox/grid，命令绑定到 button/tmp_button。
- 胜负两棵布局共用 bindings，所以两棵都要提供所需控件。
- 控件不得重复绑定；会清空的星级/将领容器内不能再放其他绑定，门槛组内不能放命令。
- 装载/打包校验会拒绝缺失、歧义、类型不符及未知图片。

替换界面只读取后端 `battleResult`，不改变胜负、星级、奖励算法或重复结算凭据；不能在布局中注入 JavaScript/HTML。当前获得字段仍是宿主已记录数量，本接口不新增随机掉落。

将领栏保持原版 78:98 竖卡比例，至少六格，按容器高度缩放并等距排满；超过容器宽度可横向滚动。姓名作为可访问标签和悬停标题，避免额外姓名文字改变原版卡片结构。结算数字使用内置衬线数字字形，门槛数字默认白色；显式节点的 color/textcolor 可以覆盖默认颜色。数字宽度收进父容器，长数值自动适配，避免原 XML 中 115 宽的门槛文本越出 51 宽的分档框。

## 制作与验证

1. 复制[示例目录](../../examples/victory-stages/README.md)。
2. 在 APK 中合并 `assets/rewrite/extension.json` 的相关字段，保存后签名安装。
3. 已结束的存档仍显示结算，进行中的存档恢复当前阶段，新开局从初始事件开始。
4. 测试桌面/手机横竖屏、胜负按钮、关闭后不重复弹出、存读档不重复发奖。
5. 修改布局后重新 pack；正式发行宿主须包含此接口。
