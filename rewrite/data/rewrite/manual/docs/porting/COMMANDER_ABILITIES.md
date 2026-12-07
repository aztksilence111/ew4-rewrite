# 自定义将领能力栏（API 3）

包内位置：`assets/rewrite/commander-abilities.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这个接口给将领面板增加新能力栏，或调整原栏位的名称、图标和顺序，并把兵种攻击星级改读新能力。

同一单位需要读取多项能力，或设置多个主/副兵种时，用可选的 [unitTypes 接口](UNIT_TYPES.md)，它在所配置的 profile 上替代单项 `units` 攻击星级绑定。

在 `rewrite/extension.json` 中指定：

```json
{"commanderAbilities": "rewrite/commander-abilities.json"}
```

能力栏独立于技能栏，最多新增 32 栏；本体不启用扩展。原八栏和新增栏都可以排序、改名称和图标。面板只显示图标和星级，名称用于悬停提示；保持两列及原行高，窗口随能力行数增减高度，支持桌面及手机。只调整原栏位时可以不声明新能力。

```json
{
  "schema": 1,
  "order": ["infantry", "my.air", "cavalry", "artillery", "naval", "fort", "commerce", "movement", "training"],
  "presentation": {"infantry":{"nameKey":"步兵指挥","icon":"upgrade_tag_infantry.png"}},
  "abilities": [
    {"id":"my.air","nameKey":"航空能力","icon":"upgrade_tag_ship.png","defaultValue":0}
  ],
  "commanders": {"ew4.commander.1":{"my.air":8}},
  "units": {"ew4.unit.fra.light_infantry.0":"my.air"},
  "inheritance": [{"skill":"my.teach.air","ability":"my.air","gain":2}]
}
```

## 字段说明

- `id`：带命名空间的稳定 ID，仅 ASCII 字母、数字、点、下划线及连字符，最长 128。不得覆盖原能力。显示名称不能代替 ID。
- `order`：可选显示顺序，允许原能力和新能力混排。未列出的能力按原八栏和新能力声明顺序接在后面；不隐藏或删除能力。重复或未知 ID 在导入时拒绝。原 ID 为 `infantry/cavalry/artillery/naval/fort/commerce/movement/training`。
- `presentation`：按稳定 ID 覆盖原能力或新能力的 `nameKey`、`icon`；省略的字段保留原值。只影响名称和图片，不改变数值、培养规则或战斗意义。排序与改名不会使存档串值。
- `nameKey`：使用当前内容字符串表；无对应键时直接显示这段文本。名称可以较长，界面单行适配。
- `icon`：原 UI PNG 文件名，或 `rewrite/icons/air.png` 等随 Mod 提供的 PNG。扩展图片必须存在且不超过 4 MiB。
- `defaultValue`：所有将领的新能力初值，默认 0；`commanders` 按将领定义 ID 覆盖部分新能力。值保留非负 32 位整数，不截断。默认五星以内用原图，超过五星显示星图与准确数量。
- `units`：按兵种完整 profile ID 指定读取哪一项新能力。该兵种任命将领后，用新能力替代原类别的攻击星级，沿用原攻击/反击星级公式；原类别、地形、兵模、海陆规则及其他能力不随之改变。不配置的兵种沿用原能力。
- `inheritance`：可选教学规则。`skill` 必须已存在（可用自定义被动技能），`ability` 必须在本文件声明；`gain` 为非负整数，`maximum` 可选且默认无上限。消耗携带教学技能的将领时，整编预览和实际结果都增加对应能力，不自动转移捐献者的全部能力值。原技能被替换后沿用原教学排除规则。

## 保存与兼容

- 账户、战局、将领模板和 Mod 导入导出都保留新数值。
- 原版二进制将领记录不能携带新字段；导入时从当前 Mod 定义补上新能力默认值，原七项二进制能力仍取原记录。
- 配置改变会改变内容指纹及 Mod 逻辑版本，已有 Mod 存档不能跨指纹强行解释；无配置的原版账户及战局格式保持兼容。

本接口只提供独立能力数据、展示、教学和兵种攻击星级绑定。射程、免粮等技能效果仍使用相应通用技能接口，能力值不会自动触发未声明的效果。

## 可选：五位进阶星图

在同一配置根增加：

```json
{"stars": {
  "mode": "fiveSlots",
  "defaultColor": "neutral",
  "palette": {"neutral":"rewrite/icons/stars/white.png","red":"rewrite/icons/stars/red.png"},
  "glowColors": {"neutral":"#e5d2a3","red":"#ff932d"},
  "countries": {"my-country":"red"},
  "commanders": {"ew4.commander.1":"red"}
}}
```

显示规则：

- 1 至 5 星仍为原金星。
- 6 至 10 星固定五位，从左向右把 `值-5` 颗替换为配置图片，只有替换星带亮色线条描边。
- 可选 `glowColors` 按调色板键指定 `#RRGGBB` 光色，省略某键时沿用白光；只接受调色板已存在的键与六位十六进制色。
- 荧光描边使用亮白 0.5 逻辑像素细芯与配置色 1.15 逻辑像素外沿，沿原透明轮廓膨胀生成，零模糊，容器不裁外圈。
- 颜色键完全由作者定义；逐人配置优先于国家配置，再回退 `defaultColor`，切换 Mod 或未声明 `stars` 时无配色残留。
- 超过 10 仍显示精确数量，避免五颗同色星掩盖更大值。
- 最多 16 色、256 国家、4096 逐人映射；图片按现有 PNG 路径/4MiB 预算校验，缺少颜色或未知将领拒绝导入。
- 国家与阵营含义由 Mod 维护，本体不猜测姓名、政治身份或国家代码。

可运行的[最小示例](../../examples/commander-abilities/README.md)。
