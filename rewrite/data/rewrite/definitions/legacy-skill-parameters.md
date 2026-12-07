# 原版技能统一数值

直接打开 APK 内的 `assets/rewrite/definitions/legacy-skill-parameters.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`legacySkillParameters`；JSON 中引用为 `rewrite/definitions/legacy-skill-parameters.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/NATIVE_SKILL_COMPOSITION.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema": 1,
  "skills": {
    "ew4.skill.4": {
      "multiplier": 1.5
    },
    "ew4.skill.6": {
      "bonus": 2
    },
    "ew4.skill.7": {
      "bonus": 1
    },
    "ew4.skill.8": {
      "bonus": 1
    },
    "ew4.skill.10": {
      "bonus": 1
    },
    "ew4.skill.11": {
      "bonus": 1
    },
    "ew4.skill.12": {
      "bonus": 1
    },
    "ew4.skill.13": {
      "bonus": 1
    },
    "ew4.skill.16": {
      "multiplier": 0.9
    },
    "ew4.skill.18": {
      "bonus": 1
    },
    "ew4.skill.19": {
      "multiplier": 1.5
    },
    "ew4.skill.20": {
      "multiplier": 1.4
    },
    "ew4.skill.21": {
      "multiplier": 1.8
    },
    "ew4.skill.23": {
      "multiplier": 1.4
    },
    "ew4.skill.24": {
      "multiplier": 1.8
    },
    "ew4.skill.25": {
      "percent": 50
    },
    "ew4.skill.26": {
      "percent": 50
    },
    "ew4.skill.27": {
      "percent": 50
    },
    "ew4.skill.28": {
      "percent": 50
    },
    "ew4.skill.30": {
      "percent": 60
    },
    "ew4.skill.31": {
      "percent": 10
    },
    "ew4.skill.32": {
      "percent": 10
    },
    "ew4.skill.33": {
      "gain": 1,
      "maximum": 5
    },
    "ew4.skill.34": {
      "gain": 1,
      "maximum": 5
    },
    "ew4.skill.35": {
      "gain": 1,
      "maximum": 5
    },
    "ew4.skill.36": {
      "gain": 1,
      "maximum": 5
    },
    "ew4.skill.37": {
      "gain": 1,
      "maximum": 5
    },
    "ew4.skill.38": {
      "gain": 1,
      "maximum": 5
    },
    "ew4.skill.39": {
      "gain": 1,
      "maximum": 5
    }
  }
}
```
