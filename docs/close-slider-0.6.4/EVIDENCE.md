# 0.6.4 平仓改为「拖动条选数量 + 两步确认」— 渲染取证

渲染工具：`ui\tools\panel-shot\shot.cmd`（真实组件 + 真实 css-loader 哈希，headless Chromium）
机器：1920x1080，`scene=main`（右栏「持仓」页签）。

## 截图

| 文件 | 场景 | 覆盖层文案 |
|---|---|---|
| `01-drag-mid-6250.png` | 拖到轨道中点 | 平 6,250 股（≈ 25.00 万，占持仓 50.00%）·「确认平仓 6,250 股」 |
| `02-drag-zero-disabled.png` | 拖到最左端 | 平 0 股（≈ 0.00 万，占持仓 0.00%）·「确认平仓 0 股」（禁用） |
| `03-frozen-full-1114567.png` | 有平仓竞价单冻结 120,000 股 | 持仓 1,234,567 股 · 可平 1,114,567 股 →「确认平仓 1,114,567 股」 |
| `04-huge-122136396.png` | 1.23 亿股持仓，拖到 99% | 平 122,136,396 股（≈ 106.87 亿，占持仓 98.93%） |
| `05-closeall-confirm.png` | 资金页「全部平仓」 | 「将平掉全部持仓（共 8 笔）…」+「确认全部平仓」 |

## 布局零改动（机读）

`#shot-state` 里在**打开覆盖层前后各量一次**同一组矩形（`scene=main&closerow=0&closepct=0.5`）：

```json
before: {"table":{"w":783,"h":563,"top":130},"head":{"w":783,"h":51,"top":130},
         "rowHeights":[51,64,64,64],"lastRowTop":{"w":783,"h":64,"top":629},
         "orderBar":{"w":1890,"h":304.4,"top":680.6},"focusCard":null}
after : {"table":{"w":783,"h":563,"top":130},"head":{"w":783,"h":51,"top":130},
         "rowHeights":[51,64,64,64],"lastRowTop":{"w":783,"h":64,"top":629},
         "orderBar":{"w":1890,"h":304.4,"top":680.6},"focusCard":null}
```

逐字段相同 ⇒ 覆盖层（`position:absolute` 满铺在 `.panel` 内）不占布局空间，
持仓表 6 列 / 行高 / 下单区尺寸一个像素都没动。

## 滑块样式类复用（机读）

覆盖层里的拖动条用的就是下单区那几个类（同一次哈希：

```
track = dragTrack_xuL   background rgb(63,74,87)  border-top rgb(74,86,99)
fill  = dragFill_z3r    background rgb(61,126,255)
thumb = dragThumb_epz   background rgb(255,255,255)  18x43
```

`DragSlider` 的 `minimum` / `scale` 两个 prop 默认值（`1` / `"log"`）保持原行为，
只有平仓传 `minimum={0}` + `scale="linear"`：步长仍为 `step={1}`（卖出/平仓允许零股，
与 `lotApplies` 口径一致），上限 = 持仓 − 冻结。
