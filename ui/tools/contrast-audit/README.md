# 对比度审计工具（WCAG 2.1 AA）

给四个 UI 工程做**可量化**的文字/非文本对比度审查。结论不是"看着差不多"，
而是从**真实渲染的计算样式**里算出来的。

```
ui/tools/contrast-audit/
  dump.html      在页面内遍历 DOM，记录「计算色 + 合成后的背景 + 字号字重 + 内联色」
  run-dumps.ps1  用无头 Edge 加载四个 harness 的**已构建产物**，把上面那份数据抓成 dumps\*.json
  audit.js       读 dumps + 四个 styles.css，算 WCAG 对比度，出 report-*.md
  apply-colors.js  **修正用**：只改颜色字面量（选择器/属性/尺寸一律不碰）
  button-specimen.html  按真实构建 CSS 复现"只给修饰类"的按钮缺陷，出修前/修后对照图
  dumps/         证据：每工程一份 JSON（可重建）
  report-before.md / report-after.md   两次审计的原始输出
  REPORT-contrast-0.5.5.md             本轮结论 / 色板变更 / 验收
  shots/         1920×1080 截图（改前 / 改后）与按钮对照图
```

`dump.html` 的额外参数（做"同一帧"对照截图时用）：

| 参数 | 作用 |
| --- | --- |
| `freeze=1` | 页面稳定后冻结计时器再写数据，使 `--screenshot` 与 `--dump-dom` 落在同一状态 |
| `freeze=2` | 只要目标元素出现就立刻冻结（`--screenshot` 抓帧比 `--dump-dom` 早） |
| `hold=<文本>` / `holdclass=<类名>` | 冻结条件 |
| `strip=<基类名>` | 从同时带基类+修饰类的元素上移除基类，复现"丢基类"缺陷的 DOM（与修前 React 产出一致） |

## 为什么不用"读 CSS 静态推断"

同一个 `.hint` 类可能落在 `#14181c`、`#1a1f24`、hover 行 `#20262c`、
选中行（`rgba(61,126,255,.10)` 叠在 `#1a1f24` 上 = `#1e293a`）上，
对比度相差 1.2 以上。静态读表只能靠猜谁叠谁，所以这里直接量：

* **背景**：从 `body` 一路走到元素，把所有祖先的 `background-color` 逐层
  `alpha` 合成（rgba 蒙层被还原成实际色，`trace` 字段保留了叠加链）；
* **文字色**：`getComputedStyle().color`（内联样式自然包含在内）；
* **阈值**：`font-size ≥ 24px` 或 `font-size ≥ 18.67px 且 font-weight ≥ 700`
  按大字号 **3:1**，其余按正文 **4.5:1**；
* **非文本**：滑轨/滑块/数据条/图表线/状态点按 **3:1**（元素自身背景作为前景时，
  参照系取**父级**合成底色，否则量出来永远是 1:1）；
* **未渲染到的声明**：兜底按该工程实测到的"中性深色大面积底色"取最不利值
  （彩色按钮实底不作为无关文字的底色参照，否则会误报）。

## 运行

```bat
:: 1) 抓计算样式（会重新构建各 harness 的 bundle；-SkipBuild 可跳过）
powershell -NoProfile -ExecutionPolicy Bypass -File ui\tools\contrast-audit\run-dumps.ps1

:: 2) 出报告（exit 0 = 文字配对全部达标）
node ui\tools\contrast-audit\audit.js --label after

:: 3) 只改颜色（幂等；--dry 先看要改什么）
node ui\tools\contrast-audit\apply-colors.js --dry
```

`audit.js` 需要 `node`；仓库自带 `.tools\node\node.exe`。

## 已知口径

* `dumps\*.json` 里 `bg` 已是合成后的十六进制；`parentBg` 是**父级**合成色
  （给"元素自己就是一块色块"的图形用）。
* 判定只看**渲染到的组合**；没渲染到的声明走兜底（报告里单列）。
* 无类名的大块容器（例如灾害 harness 的 `#stage`）不作为底色参照——那是测试脚手架。
