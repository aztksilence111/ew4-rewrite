# metagame.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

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
