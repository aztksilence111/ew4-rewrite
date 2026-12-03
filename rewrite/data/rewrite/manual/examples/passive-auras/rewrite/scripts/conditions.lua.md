# conditions.lua（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```lua
function conditional_damage(ctx)
  if ctx.distance == 2 and ctx.source.terrain == "land" and ctx.target.building == "city" then
    return 1.25
  end
  return 1
end
```
