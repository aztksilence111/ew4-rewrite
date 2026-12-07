# 将领头像图库与 Mod 皮肤

包内位置：`assets/rewrite/commander-skins.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

这里有两个入口：玩家在设定中上传头像，作者在 Mod 中提供皮肤及解锁条件。两者使用 API 3 的头像与皮肤功能，R 1.0.2 已支持。

| 想做什么 | 打开哪里 |
| --- | --- |
| 上传、裁剪、管理头像 | 设定 → 头像图库 |
| 切换某位将领的 Mod 皮肤 | 指挥部 → 将领详情 → 皮肤 |
| 制作皮肤、设置解锁条件 | 作者配置 `rewrite/commander-skins.json` |

图库可以按姓名／编号搜索，按阵营、招募星区、拥有情况、上传或 Mod 皮肤筛选，并按阵营、姓名、星级或拥有优先排列。配置了 Mod 皮肤的将领会在详情页显示“皮肤”按钮，锁定项显示解锁条件。

## 浏览和确认皮肤

详情皮肤以竖图轮播预览，当前图突出，支持跟手拖动、左右三角箭头及方向键，松手后平滑吸附。浏览不保存，点击下方确认才应用；关闭放弃待确认选择。锁定皮肤可浏览但不可确认，“跟随剧情自动切换”仍作为独立选项。名称位于图底部，底图`.skin-nameplate-art`与文字`.skin-nameplate-text`独立，便于分别调整素材和文字样式。

## 玩家上传

支持 **PNG、JPG/JPEG、WebP**，单张最多 **10 MiB**，最长边最多 **4096 像素**。建议至少 **512×512**；长方形图片可上传后缩放、调整横纵取景。这些格式及尺寸要求在上传按钮上方常驻显示。

选择图片后，调整缩放和取景，同时查看方形立绘、圆形小头像的预览。确认后生成 384×384 和 128×128 PNG，指挥部、立绘和局内小头像同步更新。

每位将领保留一组上传，每个档案的上传图库最多 64 MiB。上传图片随存档备份、导出和导入携带，原版与各 Mod 分别保存。可重新选择已上传图片，或移除上传。

图库“恢复默认”作用于当前选中将领，撤销手动选择并恢复当前内容包的默认规则，包括Mod的自动皮肤；没有可用自动皮肤时使用当前内容包的基础头像。此操作保留上传图片，并同步立绘和局内小头像；已是默认时按钮置灰。图库会自动列出当前Mod配置的皮肤，更新包正常导入后刷新；上传按将领保存一组，不逐个覆盖Mod皮肤资源。

## 作者配置

在包根目录提供固定文件 **`rewrite/commander-skins.json`**。`rewrite/extension.json` 需为 API 3，不需增加指向皮肤的字段。最小可运行源码见[将领皮肤示例](../../examples/commander-skins/README.md)。

```json
{
  "schema": 1,
  "skins": [
    {
      "id": "demo.expedition",
      "commander": "ew4.commander.1",
      "name": "远征服",
      "image": "rewrite/skins/expedition.png",
      "marker": "rewrite/skins/expedition-marker.png",
      "unlock": ["demo.first-commander"],
      "unlockDescription": "获得任意一位将领后解锁",
      "automatic": true,
      "priority": 10
    }
  ]
}
```

| 字段 | 要求与行为 |
| --- | --- |
| `schema` / `skins` | schema固定1；数组最多4096项 |
| `id` | 全库唯一，最多128字符；不能用`custom`、`original`、`automatic` |
| `commander` | 将领定义ID，例如`ew4.commander.1`，必须存在 |
| `name` | 名称或字符串表键，最多256字符 |
| `image` | `rewrite/`下PNG；每图≤4 MiB，宽高均为1～4096；建议方形384×384或更大 |
| `marker` | 可省略，默认复用image；独立小头像同样为PNG，建议128×128；局内按原指针圆形裁切 |
| `unlock` | 可省略/空数组为直接解锁；否则所有目标ID都须已完成，不必领取奖励 |
| `unlockDescription` | 未解锁时显示的说明或字符串键，最多1024字符；省略显示通用说明 |
| `automatic` | 默认false；true时可随目标完成自动启用 |
| `priority` | 默认0；已解锁自动皮肤中数值最高者优先，同值按id的序号顺序选择 |
| `panel` | 可选。随当前生效皮肤覆盖将领详情页，字段见下节 |

## 让详情面板随皮肤切换

支持此字段的 R 版沿用 API 3 和 schema 1。旧皮肤配置可以继续使用。每套皮肤各自从当前将领的基础详情取值，因此切换时会重新应用该套皮肤的配置。手动确认和剧情自动切换均会即时更新已打开的详情。选回原始皮肤或玩家上传头像时，显示原有面板。

| 需求 | 写法 |
| --- | --- |
| 只换头像 | 省略 `panel` |
| 部分换星级 | 用 `panel.abilities` 指定能力及星数。未列出的能力沿用该将领当前值 |
| 全部换星级 | 同时设 `panel.replaceAbilities: true`。未列出的能力显示 0 星 |
| 部分换技能 | 用 `panel.skillOverrides` 指定从 0 开始的槽位。已有槽位可替换或用 `null` 移除。新增槽位按索引顺序追加 |
| 全部换技能 | 用 `panel.skills` 按顺序给出完整列表。空数组清空技能。与 `skillOverrides` 二选一 |
| 更换面板姓名 | 用 `panel.displayName` 指定文字或字符串表键，最多 256 字符 |

下例把炮兵显示为 8 星、训练显示为 0 星，替换第一个技能并隐藏第三个技能。

```json
{
  "panel": {
    "displayName": "远征统帅",
    "abilities": { "artillery": 8, "training": 0 },
    "skillOverrides": {
      "0": { "id": "ew4.skill.0" },
      "2": null
    }
  }
}
```

能力键沿用 `infantry`、`cavalry`、`artillery`、`naval`、`fort`、`commerce`、`movement`、`training` 和 Mod 已注册的自定义能力 ID。星数为非负整数，照常应用本 Mod 的星图样式。技能槽位为 0～63。技能项引用现有原版或 Mod 技能 ID，名称、图标和说明来自技能定义。每项可写 `level`，默认 1。局部替换沿用现有槽位坐标。详情页的军衔、爵位和装备读取实际资料。皮肤面板属于外观配置，实战星级、技能效果和成长继续由将领规则计算。

## 用任务解锁皮肤

任务、成就条件复用 [`metagame.objectives`](OBJECTIVES.md)，例如：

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

目标文件按既有接口注册到 `extension.json` 的 `metagame`。`internal:true`隐藏任务条目但仍记录完成，适合剧情或其他条件解锁；条件名称/字段沿用目标接口，不增加可执行脚本入口。多个条件可组合，已完成状态会持久保存。

## 手动选择与剧情自动选择

玩家确认“原始皮肤”、某套 Mod 皮肤或上传头像后，优先使用该手动选择。确认“跟随剧情自动切换”后，系统从已解锁的自动皮肤中按优先级选择。已完成目标会直接参与解锁判断；锁定项可浏览并显示说明。

## 更新与保存

皮肤清单和 PNG 属于外观资源，单独修改时保留战斗规则指纹。任务、技能等规则内容会更新逻辑指纹；同一 Mod 的进度保存在固定目录，已有战局按兼容规则读取。更新后保存回 APK 后签名安装，进度处理见[存档继承](SAVE_PROGRESS.md)。
