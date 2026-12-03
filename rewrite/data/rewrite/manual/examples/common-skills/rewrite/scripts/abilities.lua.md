# abilities.lua（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```lua
function blast(ctx)
    return { value = ctx.value * ctx.level, state = { hits = (ctx.state.hits or 0) + 1 } }
end

function poison_tick(ctx)
    return { value = ctx.value * ctx.stacks, state = { ticks = (ctx.state.ticks or 0) + 1 } }
end
```
