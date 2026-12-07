# 通用 UI 换肤与原版布局导入

包内位置：`assets/rewrite/ui-presentation.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

作者用图片和声明式 JSON 调整已有界面；C# 游戏规则、按钮命令、无障碍名称和存档逻辑仍由宿主维护。战场由 Pixi 绘制，菜单与 HUD 沿用 DOM，所以换肤不需要把规则移植到 JS。

适用范围：改已有控件的图、位置、尺寸和颜色。不能新增业务页面，也不能通过换肤改变按钮命令。最小源码见[ui-skin](../../examples/ui-skin/README.md)。

## 文件与覆盖顺序

- 可选文件为 `rewrite/ui-presentation.json`，根字段 `schema: 1`、`screens`、`native`。
- 原版 APK 可带 `assets/rewrite/ui-presentation.json`。
- 缺省保持宿主界面；导入原 APK 的布局与贴图先应用，JSON 在其后覆盖。
- 停用 Mod 后还原。
- 此文件不计入规则指纹，纯换肤不新建规则存档空间；同时改规则的 Mod 仍按原机制隔离。

图片引用可以填已有图集的精灵名（如 `btn_common_blue.png`），或 `rewrite/` 下 PNG 的完整相对路径。不能指定网络地址、CSS、JS、任意选择器或新命令。

体积限制：每张 PNG 最多 4MiB、边长 4096；配置引用的独立图片合计 16MiB；JSON 最多 256KiB。资源变更沿用已有的内容版本缓存机制。

## 屏幕与控件

写法是 `screens.<屏幕>.controls.<控件>`。目标必须是已有元素，不复制按钮、不重复绑定动作。

| 屏幕 | 可配置控件 |
| --- | --- |
| main | entries（整组菜单）、campaign、conquest、tutorial、headquarters、settings、title |
| scenario | list、pagination、load、title |
| country | confirm |
| campaign | confirm、intro |
| battle | pause、endTurn、undo、nextUnit、skipAi、aiCountry、resources、capacity、mapMode |
| pause | save、settings、restart、exit、turn |
| settings | 仅 panel 背景与颜色 |

每个控件允许 `x`/`right`、`y`/`bottom`、`w`、`h`、`image`、`pressedImage`、`color`、`background`、`fontSize`。坐标与尺寸必须是数字，同一轴不能同时指定两端；颜色为 `#RRGGBB` 或 `#RRGGBBAA`。指定几何字段后，该控件以绝对定位参加布局；未指定字段沿用原有样式，不会自动清空整套布局。

定位规则：

- screens 的 color/fontSize 作用于 CSS 文字；原字库画布和标签图片不会因此重新排字。要改原字库排字请用 native 补丁或专用接口，要换成美术文字则用 image。
- 菜单/弹窗数值是原布局逻辑像素，跟随宿主缩放；战场数值乘 HUD 缩放，并解除该目标原来的整体 transform。
- 坐标相对**已有定位父容器**：主菜单 entries 相对主菜单，campaign 按钮相对 entries，暂停按钮相对暂停面板。
- 原菜单有响应式扩展，贴边应使用 right/bottom，不能把 568 当成所有屏幕的物理宽度。
- 不要同时移动整组和组内控件来表达同一位移。

`panel` 只允许 `image`、`background`、`color`，并保留屏幕自适应尺寸。每屏最多加 32 个 `decorations`，字段同控件；装饰没有事件、不可获取焦点，也不拦截点击。按钮图片按控件尺寸拉伸，作者应准备匹配长宽比的图；复杂九宫格继续使用原版弹窗的 `tmp_button` 或 HQ 节点。

不提供的字段：隐藏/禁用/更换命令。关闭、返回、Mod 管理及存档导出入口不接受几何覆盖，设定页存档管理区保持宿主布局。选国与战役侧栏的行树仍由宿主管理：选中前后同尺寸、仅横向位移、底纹覆盖右缘。HQ 整页替换、剧情、战役目标、外交等专用界面继续使用各自接口，见[移植索引](README.md)。

## 现有原版弹窗：native 稀疏补丁

`native.<form ID>.<控件路径>` 用于给原布局打稀疏属性补丁：

```json
{"schema":1,"native":{"form_pause":{"btn_save":{"x":42,"image":"btn_common_blue.png"}}}}
```

- 路径用原节点 ID，以 `/` 分隔父子；必须完整、唯一且已存在。
- 原 XML 中重复 ID 的装饰不能用模糊路径修改。
- 支持 x/y/w/h、image、pressedImage、fontSize、color、background；不支持 right/bottom，最多 256 条。
- 图片映射到 image 的 name 或按钮的 frm1，pressedImage 映射 frm2；fontSize 映射原文字的 size。
- 补丁修改运行时 manifest 的副本，不重写 Mod 源文件。

`native` 作用于采用该原布局定义的界面。例如暂停主菜单当前是 DOM，它的几何和皮肤应使用 `screens.pause`。同一套旧原版布局只维护图片时，可以同时配 screens 与 native；不要假定给任意 form 打补丁就能换掉所有现代界面。

## 原 APK 的六套布局怎么导入

导入器识别原包所有 `layout*.xml`。每个 form 的选择顺序：

1. 实际修改过的 568h 版本；
2. 标准 `layout.xml`；
3. 640h 及其余设备变体。

如果高优先级变体没有改这个 form，会继续找下一个变体。以附带的原版设备布局为对照，只把作者修改的属性合并到 568 逻辑画布：位置与尺寸传递差值，其他属性传递修改值，未改的 form 保持原样。`manifest.layoutSources` 记录每个 form 的来源，方便核对。

主菜单和暂停按钮的常用位置、尺寸及图片会映射到现有控件。战场旧按钮导入图片后保留触控尺寸，需要调整位置时使用 `screens.battle`。复杂页面可结合本配置和[指挥部布局](HEADQUARTERS_LAYOUT.md)调整，并在目标宽高比检查控件位置、点击和返回。

例如一战 Mod 只改标准／640h 布局时，选择实际改过的布局；大鏖战六套都改时优先 568h。更新布局后重新导入，生成新的转换结果。

## 检查

先运行作者包校验，再在桌面、手机横屏与竖屏检查：按钮触达、选中行等宽等高及右缘覆盖、暂停设定、双端导出入口。宿主回归源码为 `Ew4.ModChecks/UiPresentationChecks.cs` 与 `tools/verify_ui_presentation.cjs`。

本接口属于共享 Web/Android 前端；修改后分别检查桌面、手机横竖屏的显示和操作。
