# -*- coding: utf-8 -*-
"""生成宣传海报（1080×1920 PNG）"""
import os
from PIL import Image, ImageDraw, ImageFont

OUT = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs\宣传海报-v0.4.0.png"
W, H = 1080, 1920

# 颜色
BG_TOP = (12, 16, 24)
BG_BOT = (22, 30, 42)
ACCENT = (214, 62, 48)
ACCENT2 = (232, 164, 66)
TEXT = (240, 244, 250)
MUTED = (140, 152, 168)
GREEN = (46, 176, 118)
CARD = (28, 38, 52)

font_dir = r"C:\Windows\Fonts"
def F(name, size):
    try:
        return ImageFont.truetype(os.path.join(font_dir, name), size)
    except Exception:
        return ImageFont.load_default()

f_title   = F("msyhbd.ttc", 92)
f_sub     = F("msyh.ttc", 34)
f_bignum  = F("msyhbd.ttc", 190)
f_section = F("msyhbd.ttc", 46)
f_item    = F("msyhbd.ttc", 38)
f_body    = F("msyh.ttc", 30)
f_small   = F("msyh.ttc", 26)
f_tiny    = F("msyh.ttc", 22)

img = Image.new("RGB", (W, H), BG_TOP)
d = ImageDraw.Draw(img)

# 垂直渐变背景
for y in range(H):
    t = y / H
    r = int(BG_TOP[0] + (BG_BOT[0] - BG_TOP[0]) * t)
    g = int(BG_TOP[1] + (BG_BOT[1] - BG_TOP[1]) * t)
    b = int(BG_TOP[2] + (BG_BOT[2] - BG_TOP[2]) * t)
    d.line([(0, y), (W, y)], fill=(r, g, b))

# 顶部装饰光带
for i in range(6):
    a = 1 - i / 6
    d.line([(0, 8 + i * 3), (W, 8 + i * 3)], fill=(int(ACCENT[0] * a), int(ACCENT[1] * a), int(ACCENT[2] * a)))

def center(text, font, y, fill=TEXT):
    bbox = d.textbbox((0, 0), text, font=font)
    w = bbox[2] - bbox[0]
    d.text(((W - w) / 2, y), text, font=font, fill=fill)
    return y + (bbox[3] - bbox[1])

def left(text, font, x, y, fill=TEXT):
    d.text((x, y), text, font=font, fill=fill)

# ===== 顶部 =====
center("SKYLINE FINANCIAL EXCHANGE", f_small, 96, MUTED)
center("天际线金融交易所", f_title, 150, TEXT)
center("把《城市：天际线 1》的股票系统，搬进 2 代", f_sub, 300, ACCENT2)
center("—— 而且做得更深", f_sub, 352, ACCENT2)

# ===== 大数字 =====
nv = "386"
bbox = d.textbbox((0, 0), nv, font=f_bignum)
nw = bbox[2] - bbox[0]
d.text(((W - nw) / 2, 448), nv, font=f_bignum, fill=ACCENT)
center("支标的 · 由你的城市真实数据驱动", f_body, 690, MUTED)

# ===== 分割线 =====
d.line([(90, 760), (W - 90, 760)], fill=(60, 74, 92), width=2)

# ===== 四大支柱 =====
y = 780
center("四 大 支 柱", f_section, y, ACCENT2)
y += 74

items = [
    ("①", "行情系统", "股票 + 期货 · K 线 · 五档盘口 · 涨红跌绿"),
    ("②", "市银行",   "存款放贷 · 市民贷款 · 利息逐日累积"),
    ("③", "贷款审批", "自动 ⇄ 玩家 · 待审队列 · 审批历史"),
    ("④", "违约拍卖", "逾期违约金 · 强制拍卖 · 实时报价"),
]
for num, name, desc in items:
    card_h = 86
    d.rounded_rectangle([(80, y), (W - 80, y + card_h)], radius=14, fill=CARD)
    left(num, f_item, 110, y + 16, ACCENT)
    left(name, f_item, 175, y + 14, TEXT)
    left(desc, f_small, 175, y + 54, MUTED)
    y += card_h + 14

# ===== 还有更多 =====
y += 10
d.line([(90, y), (W - 90, y)], fill=(60, 74, 92), width=2)
y += 28
center("还有更多", f_section, y, ACCENT2)
y += 68

extra = [
    ("并购 M&A", "监管面板第 6 页签 · 一键全部批准"),
    ("金融监管", "涨跌停 · 停牌 · 熔断 · 印花税 · 法规"),
    ("市债券", "发行融资 · 付息兑付 · 市民认购"),
    ("自然灾害", "龙卷风 / 洪水 / 海啸 → 冲击市场"),
    ("市民档案", "点击任意市民 → 持仓 · 资产 · 负债"),
]
for name, desc in extra:
    d.ellipse([(96, y + 12), (110, y + 26)], fill=GREEN)
    left(name, f_body, 130, y, TEXT)
    left(desc, f_small, 400, y + 3, MUTED)
    y += 48

# ===== 0.4.0 =====
y += 16
d.rounded_rectangle([(80, y), (W - 80, y + 116)], radius=16, outline=ACCENT, width=3)
left("v0.4.0 更新", f_item, 110, y + 12, ACCENT)
left("应收利息逐日累积 · 累计已收利息 · 贷款审批方式", f_small, 110, y + 60, TEXT)
left("银行单列布局 · 批量并购不卡 · 审批切换秒响应", f_small, 110, y + 88, MUTED)

# ===== 底部 =====
y = H - 118
d.line([(90, y - 22), (W - 90, y - 22)], fill=(60, 74, 92), width=2)
center("你想当玩家，还是想当庄家？", f_sub, y, ACCENT2)
center("Paradox Mods 搜索「天际线金融交易所」· 作者 大a掌舵人 · MIT", f_tiny, y + 54, MUTED)

img.save(OUT, "PNG")
print("SAVED:", OUT)
print("SIZE:", img.size, os.path.getsize(OUT), "bytes")
