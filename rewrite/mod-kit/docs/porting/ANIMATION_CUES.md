# 原版动画与通知接入

包内位置：`assets/www/content/effects.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

R 1.0.2 已接入原版战术特效、施工粒子、科技升级和将领获得动画。作者也可以把游戏通知绑定到已有时间轴、粒子或动画片段。Android 与 Windows 共用 `effects.js`、兵模和关键帧。

## 原版效果怎样触发

攻防战术分别读取后端 `offensiveProc`、`defensiveProc`。两项同时触发时分别演出，伤害使用防御战术的结算与白字。攻击特效在发起者位置播放，防御特效在目标命中时播放。胜利反馈 `getrefresh` 对应有击杀通知的玩家存活部队。

原 `5b6a8` 的备用攻击选择为：`gun` 攻击舰船或要塞时请求 `index=1`，无备用动作时沿用主动作。其他目标使用 `index=0`。所有国家变体共用这一条件。施工、建筑升级、炮台建造使用原施工粒子；科技升级与将领获得根据高清设置选用原 SD／HD 粒子，保持逻辑尺寸。东西方工厂及三级马厩的烟雾在可见范围内按原元素布局绘制，独立于地形缓存。

## Mod 通知

在 Mod 的 `client/effects.json` 中保留原有字段并增加 `noticeCues`。可以把任何已有、真实产生的通知绑定到原版时间轴、粒子定义或动画片段。没有此字段的旧 Mod 沿用原流程。

```json
{
  "noticeCues": {
    "skill.used": [
      { "profile": "my.unit", "effect": "effect_exploraton.xml" },
      { "profile": "my.unit", "animation": { "library": "anim_upgrade", "name": "refresh" }, "y": -12 }
    ],
    "building.upgraded": { "timeline": "getmedal", "cell": "subject" }
  }
}
```

将示例中的 `noticeCues` 合并进原文件，保留其他字段。每项绑定选择 `timeline`、`effect`、`animation` 之一。

| 字段 | 用法 |
| --- | --- |
| `profile` / `category` | 按兵种 profile／类别过滤通知 |
| `unit` | 默认使用通知 `subject` 对应部队，`target` 改用目标部队 |
| `cell` | `subject` 或 `value`，将对应通知字段作为地块号 |
| `x` / `y` / `scale` | 逻辑坐标偏移与正数缩放 |
| `layer` | `ground`、`air`、`foreground` |

通知动画在新动作提交时播放；读档、重复状态和跳过 AI 按既有演出流程处理。

原始片段也可通过 `effects.animation(library, name, x, y, options)` 播放；复合资源通过 `effects.play({timeline: name}, x, y, options)` 或 `{effect: name}` 播放。库按需加载，场景清理会使未完成的旧播放失效。现存未绑定兵模也可在 `client/unit-visuals.json` 的 `definitions` 中声明动作，再绑定到相应兵种；包括装甲车库 150–158 的备用素材。

## 选择素材与补齐依赖

原包共 143 条特效时间轴，其中 139 条的依赖完整。`airstrike`、`airborne`、`antiaircraftfire`、`antiaircraftexp` 分别引用原包也没有提供的 `effect_airstrike.xml`、`effect_parachuter.xml`、`effect_airgun.xml`、`effect_airfire.xml`。它们的原始配置保留；绑定到真实通知前，Mod 必须提供相应定义与图像。加载校验会拒绝缺依赖的绑定。

完整时间轴中的 16 条安排舰炮／骑兵音效，对应视觉动作由兵模播放；其余 123 条包含可绘制特效。

41 份原粒子定义中有 39 份依赖完整。`effect_rocketartillery1.xml`／`effect_rocketartillery2.xml` 引用 `rocket.png`，原包图集提供的是 `rocket1.png`。使用这两份定义前，提供其实际引用的贴图并校验。

原包保留的 `bombing`、`seabombing`、`fortfireleft`／`fortfireright`、`bunkerfire left`／`bunkerfire right`、`xx left`／`xx right` 均可通过通知接口选用。原版现有动作表与可执行代码未检出这些名称的触发引用；保留原定义作为可用素材，不为它们增加战斗规则。火箭炮、鱼雷、机枪、探索等备用粒子也通过同一接口使用。

## 检查

核对脚本为 `tools/audit_original_animations.py`。先检查资源依赖，再查看实际战斗响应、备用攻击、Canvas／Pixi 可见帧以及退出场景后的清理。
