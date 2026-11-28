"""0.5.5 color patch: compose evidence PNGs (read-only, no UI code touched).

Outputs:
  evidence-1-chart-up.png      intraday +10%: blue line -> red line (+ area)
  evidence-2-chart-down.png    intraday -3%: blue line -> green line (+ area)
  evidence-3-sliders.png       order-bar sliders: before / after
  evidence-4-dayk-flat.png     day-K candles (red up / green down) + flat grey
  evidence-5-bank-sliders.png  city-bank three sliders
  evidence-6-axis-label.png    time axis no longer overlaps volume bars (2560)
  evidence-7-bank-term-label.png  term slider header "数量" -> "期限"
"""

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

BASE = Path(r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\ui\tools\panel-shot\v055-color")
LEGACY_BANK = Path(
    r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\ui\tools\panel-shot\_after\1920x1080-bank.png"
)
BG = (20, 24, 28)
MUTED = (139, 148, 158)


def font(size: int):
    for candidate in (
        r"C:\Windows\Fonts\msyh.ttc",
        r"C:\Windows\Fonts\msyhbd.ttc",
        r"C:\Windows\Fonts\simhei.ttf",
    ):
        if Path(candidate).exists():
            try:
                return ImageFont.truetype(candidate, size)
            except Exception:
                pass
    return ImageFont.load_default()


def crop(path: Path, box):
    return Image.open(path).convert("RGB").crop(box)


def stacked(items, dst: str, gap: int = 14, pad: int = 12, label_h: int = 30):
    """items = [(title, Image)]: stack vertically, one title bar above each."""
    width = max(image.width for _, image in items) + pad * 2
    height = pad * 2 + sum(image.height + label_h for _, image in items) + gap * (len(items) - 1)
    out = Image.new("RGB", (width, height), BG)
    draw = ImageDraw.Draw(out)
    y = pad
    for title, image in items:
        draw.text((pad, y + 5), title, fill=MUTED, font=font(19))
        y += label_h
        out.paste(image, (pad, y))
        draw.rectangle([pad - 1, y - 1, pad + image.width, y + image.height], outline=(38, 44, 51))
        y += image.height + gap
    out.save(BASE / dst)
    print("wrote", dst, out.size)


def side_by_side(items, dst: str, gap: int = 14, pad: int = 12, label_h: int = 30):
    width = sum(image.width for _, image in items) + gap * (len(items) - 1) + pad * 2
    height = max(image.height for _, image in items) + label_h + pad * 2
    out = Image.new("RGB", (width, height), BG)
    draw = ImageDraw.Draw(out)
    x = pad
    for title, image in items:
        draw.text((x, pad + 5), title, fill=MUTED, font=font(19))
        out.paste(image, (x, pad + label_h))
        draw.rectangle(
            [x - 1, pad + label_h - 1, x + image.width, pad + label_h + image.height],
            outline=(38, 44, 51),
        )
        x += image.width + gap
    out.save(BASE / dst)
    print("wrote", dst, out.size)


CHART_BOX = (640, 540, 1760, 1310)
SLIDER_BOX = (200, 850, 1010, 1045)
BANK_BOX = (10, 205, 1900, 495)
AXIS_BOX = (640, 1035, 1760, 1205)
TERM_BOX = (10, 200, 1900, 415)

if __name__ == "__main__":
    up_before = crop(BASE / "before/chart-up-2560x1600.png", CHART_BOX)
    up_after = crop(BASE / "after/chart-up-2560x1600.png", CHART_BOX)
    down_before = crop(BASE / "before/chart-down-2560x1600.png", CHART_BOX)
    down_after = crop(BASE / "after/chart-down-2560x1600.png", CHART_BOX)
    day = crop(BASE / "after/chart-day-2560x1600.png", CHART_BOX)
    flat = crop(BASE / "after/chart-flat-2560x1600.png", CHART_BOX)
    slider_before = crop(BASE / "before/main-1920x1080.png", SLIDER_BOX)
    slider_after = crop(BASE / "after/main-1920x1080.png", SLIDER_BOX)

    side_by_side(
        [
            ("改前 · 分时 +10.00% · 折线固定蓝色 #3d7eff（与涨跌无关）", up_before),
            ("改后 · 分时 +10.00% · 整条线+面积 = 涨色 #e5484d", up_after),
        ],
        "evidence-1-chart-up.png",
    )
    side_by_side(
        [
            ("改前 · 分时 -3.00% · 折线仍是蓝色 #3d7eff", down_before),
            ("改后 · 分时 -3.00% · 整条线+面积 = 跌色 #2fa84f", down_after),
        ],
        "evidence-2-chart-down.png",
    )
    stacked(
        [
            ("改前 · 滑轨 #14181c + 边框 #303740 / 填充 #2b333c / 滑块 #3d7eff（深底上几乎不可见）", slider_before),
            ("改后 · 滑轨 #3f4a57 + 1px 描边 #4a5663 / 填充 #3d7eff / 滑块 #ffffff + 1px 深边", slider_after),
        ],
        "evidence-3-sliders.png",
    )
    side_by_side(
        [
            ("日K 蜡烛：涨=红 #e5484d / 跌=绿 #2fa84f（本来就对，本轮未改）", day),
            ("分时 0.00%：中性灰 #8b949e（不冒充强调蓝）", flat),
        ],
        "evidence-4-dayk-flat.png",
    )

    bank = crop(BASE / "after/bank-1920x1080.png", BANK_BOX)
    stacked(
        [("改后 · 市银行窗口：市民贷款利率 / 期限 / 金额 三个滑块同一套新配色", bank)],
        "evidence-5-bank-sliders.png",
    )

    axis_before = crop(BASE / "before/chart-up-2560x1600.png", AXIS_BOX)
    axis_after = crop(BASE / "after/chart-up-2560x1600.png", AXIS_BOX)
    axis_current = crop(BASE / "after/chart-up-2560x1600-current-tree.png", AXIS_BOX)
    stacked(
        [
            ("改前 · 2560 档：时间轴 16:40/19:10/21:35 压在量柱下端（标签基线 390 vs 量柱底 384）", axis_before),
            ("改后 · 标签落到预留底带（基线 394），量柱整体上移到 374，不再重叠且宽高未改", axis_after),
            ("当前树复拍（并行线把 2560 中栏加宽后）：标签仍完整落在量柱下方，结论不变", axis_current),
        ],
        "evidence-6-axis-label.png",
        gap=20,
    )

    term_fixed = crop(BASE / "after/bank-1920x1080.png", TERM_BOX)
    legacy = crop(LEGACY_BANK, TERM_BOX)
    stacked(
        [
            ("改前（上一轮 0.5.5 存档图）· 期限条表头显示成「数量」", legacy),
            ("改后 · 表头显示「期限」（只补 label 文案，行高/宽度不变）", term_fixed),
        ],
        "evidence-7-bank-term-label.png",
        gap=20,
    )
