"""1920x1080 关键几何「改前 == 改后」逐项比对。

输入：panel-measure 的 _tier_1920x1080.json（改前 / 改后各一份）。
输出：控制台表格 + geo-1920-report.md。
"""

import json
from pathlib import Path

BASE = Path(r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\ui\tools\panel-shot\v055-color")

KEYS = [
    "PANEL",
    "topBar",
    "body",
    "colLeft",
    "colCenter",
    "colRight",
    "metricsGrid",
    "metricCell",
    "orderBar",
    "orderMain",
    "orderQty",
    "orderAction",
    "tabBar",
    "tabBarButton",
    "dragHead",
    "assetItem",
    "tableRow",
    "bookRow",
]


def load(name):
    data = json.loads((BASE / name).read_text(encoding="utf-8"))
    rows = {}
    for row in data["diag"]:
        rows.setdefault((row["scenario"], row["name"]), []).append(row)
    return data, rows


def diff_rows(b_rows, a_rows):
    diffs = []
    for key in sorted(set(b_rows) | set(a_rows)):
        left = b_rows.get(key)
        right = a_rows.get(key)
        if left is None or right is None:
            diffs.append((key, "missing", left, right))
            continue
        for lrow, rrow in zip(left, right):
            for field in ("x", "y", "w", "h", "scrollW", "clientW", "scrollH", "clientH"):
                if lrow.get(field) != rrow.get(field):
                    diffs.append((key, field, lrow.get(field), rrow.get(field)))
    return diffs


def main():
    before, b_rows = load("geo-before-1920x1080.json")
    after, a_rows = load("geo-after-1920x1080.json")
    current, c_rows = load("geo-current-1920x1080.json")

    print("viewport", before["tier"], "->", after["tier"])
    print("scenarios", len(before["scenarios"]), "->", len(after["scenarios"]))
    print("violations", before["info"]["ellipsis"], "ellipsis / assertions", before["assertions"], "->", after["assertions"])

    # 1) 全量比对：所有 scenario × 所有 diag 行、所有数值字段
    diffs = diff_rows(b_rows, a_rows)
    diffs_current = diff_rows(b_rows, c_rows)

    print()
    print("=== 全量几何比对（scenario × 容器 × x/y/w/h/scrollW/clientW/scrollH/clientH）===")
    print("compared rows:", len(b_rows), "->", len(a_rows))
    print("field diffs  :", len(diffs))
    print("current tree rows:", len(c_rows), "field diffs vs before:", len(diffs_current))
    for item in diffs[:40]:
        print("   DIFF", item)

    # 2) 关键容器表（full 场景）
    lines = []
    lines.append("| 容器 | 改前 w×h | 改后 w×h | 差 |")
    lines.append("| --- | --- | --- | --- |")
    for name in KEYS:
        left = b_rows.get(("full", name))
        right = a_rows.get(("full", name))
        if not left or not right:
            continue
        lw, lh = left[0]["w"], left[0]["h"]
        rw, rh = right[0]["w"], right[0]["h"]
        delta = "0（==）" if (lw, lh) == (rw, rh) else ("%+d/%+d" % (rw - lw, rh - lh))
        lines.append("| %s | %d×%d | %d×%d | %s |" % (name, lw, lh, rw, rh, delta))
    table = "\n".join(lines)
    print()
    print(table)

    report = []
    report.append("# 1920×1080 关键几何：改前 == 改后")
    report.append("")
    report.append("数据来源：`ui/tools/panel-measure`（真实 Chromium 渲染 + getBoundingClientRect）。")
    report.append("视口 1890×985（与被验收的 0.5.5 基线同档）。")
    report.append("")
    report.append("## 全量比对")
    report.append("")
    report.append("- 场景数：%d（full 9 页签 + sparse 9 页签 + bank 2）" % len(before["scenarios"]))
    report.append("- 比对容器行数：%d，逐行字段 x / y / w / h / scrollW / clientW / scrollH / clientH" % len(b_rows))
    report.append("- **不一致字段数（改前 vs 改后）：%d**" % len(diffs))
    report.append("- **不一致字段数（改前 vs 当前树复测）：%d**" % len(diffs_current))
    report.append("")
    report.append("## 关键容器")
    report.append("")
    report.append(table)
    report.append("")
    (BASE / "geo-1920-report.md").write_text("\n".join(report), encoding="utf-8")
    print()
    print("wrote geo-1920-report.md")
    return 1 if diffs else 0


if __name__ == "__main__":
    raise SystemExit(main())
