# items.lua（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```lua
function ward(ctx)
    local uses = (ctx.state.uses or 0) + 1
    return {value = ctx.value * ctx.level, state = {uses = uses}}
end

function medicine(ctx)
    local uses = (ctx.state.uses or 0) + 1
    return {value = ctx.value * ctx.level + uses, state = {uses = uses}}
end
```
