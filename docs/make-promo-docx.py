# -*- coding: utf-8 -*-
"""生成《天际线金融交易所 v0.4.0 推广介绍》Word 文档"""
import os
from docx import Document
from docx.shared import Pt, RGBColor, Cm
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.oxml.ns import qn
from docx.oxml import OxmlElement

OUT = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs\天际线金融交易所-推广介绍-v0.4.0.docx"

CJK = "微软雅黑"
ACCENT = RGBColor(0xC0, 0x39, 0x2B)
DARK = RGBColor(0x1F, 0x2A, 0x37)
GRAY = RGBColor(0x60, 0x6A, 0x76)


def set_cjk(run, name=CJK):
    run.font.name = name
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.find(qn('w:rFonts'))
    if rfonts is None:
        rfonts = OxmlElement('w:rFonts')
        rpr.append(rfonts)
    rfonts.set(qn('w:ascii'), name)
    rfonts.set(qn('w:hAnsi'), name)
    rfonts.set(qn('w:eastAsia'), name)


def shade(cell, hexcolor):
    tcPr = cell._tc.get_or_add_tcPr()
    shd = OxmlElement('w:shd')
    shd.set(qn('w:val'), 'clear')
    shd.set(qn('w:color'), 'auto')
    shd.set(qn('w:fill'), hexcolor)
    tcPr.append(shd)


def para(doc, text, size=10.5, bold=False, color=None, space_after=4, align=None):
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(space_after)
    p.paragraph_format.line_spacing = 1.35
    if align is not None:
        p.alignment = align
    r = p.add_run(text)
    r.font.size = Pt(size)
    r.bold = bold
    if color is not None:
        r.font.color.rgb = color
    set_cjk(r)
    return p


def h(doc, text, level=1):
    sizes = {0: 24, 1: 15, 2: 12.5, 3: 11}
    colors = {0: ACCENT, 1: DARK, 2: ACCENT, 3: DARK}
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(14 if level <= 1 else 10)
    p.paragraph_format.space_after = Pt(6)
    r = p.add_run(text)
    r.font.size = Pt(sizes.get(level, 11))
    r.bold = True
    r.font.color.rgb = colors.get(level, DARK)
    set_cjk(r)
    return p


def table(doc, headers, rows, widths=None, header_fill="2C3E50"):
    t = doc.add_table(rows=1, cols=len(headers))
    t.style = 'Table Grid'
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.autofit = False
    # 固定布局，禁止自动撑宽
    tblPr = t._tbl.tblPr
    layout = OxmlElement('w:tblLayout')
    layout.set(qn('w:type'), 'fixed')
    tblPr.append(layout)
    # 总宽 = 各列之和
    if widths:
        total = sum(widths)
        tblW = OxmlElement('w:tblW')
        tblW.set(qn('w:w'), str(int(total * 567)))  # cm -> twips
        tblW.set(qn('w:type'), 'dxa')
        tblPr.append(tblW)
        # 显式列宽
        for i, w in enumerate(widths):
            t.columns[i].width = Cm(w)
    hdr = t.rows[0].cells
    for i, name in enumerate(headers):
        hdr[i].text = ''
        p = hdr[i].paragraphs[0]
        p.paragraph_format.space_after = Pt(1)
        r = p.add_run(name)
        r.font.size = Pt(9.5)
        r.bold = True
        r.font.color.rgb = RGBColor(0xFF, 0xFF, 0xFF)
        set_cjk(r)
        shade(hdr[i], header_fill)
    for ri, row in enumerate(rows):
        cells = t.add_row().cells
        for i, val in enumerate(row):
            cells[i].text = ''
            p = cells[i].paragraphs[0]
            p.paragraph_format.space_after = Pt(1)
            r = p.add_run(str(val))
            r.font.size = Pt(9.5)
            set_cjk(r)
            if ri % 2 == 1:
                shade(cells[i], 'F4F6F8')
    if widths:
        for i, w in enumerate(widths):
            for row in t.rows:
                row.cells[i].width = Cm(w)
    doc.add_paragraph().paragraph_format.space_after = Pt(2)
    return t


doc = Document()
sec = doc.sections[0]
sec.top_margin = Cm(2.0)
sec.bottom_margin = Cm(2.0)
sec.left_margin = Cm(2.2)
sec.right_margin = Cm(2.2)

# 默认字体
style = doc.styles['Normal']
style.font.name = CJK
style.font.size = Pt(10.5)
style.element.rPr.rFonts.set(qn('w:eastAsia'), CJK)

# ===== 封面 =====
for _ in range(4):
    doc.add_paragraph()
para(doc, "天际线金融交易所", size=24, bold=True, color=ACCENT, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=6)
para(doc, "Skyline Financial Exchange", size=12, bold=True, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=22)
para(doc, "把《城市：天际线 1》的股票系统", size=11, bold=True, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=4)
para(doc, "搬进 2 代 —— 而且做得更深", size=11, bold=True, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=18)
para(doc, "四个模组 · 一套完整体验", size=10.5, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=30)
para(doc, "股票与期货 · 市银行 · 市民贷款", size=10, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=2)
para(doc, "市债券 · 并购 · 金融监管 · 自然灾害", size=10, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=50)
para(doc, "作者：大a掌舵人", size=10.5, align=WD_ALIGN_PARAGRAPH.CENTER, space_after=4)
para(doc, "版本 0.4.0  ·  协议 MIT  ·  平台 Paradox Mods", size=9.5, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER)

doc.add_page_break()

# ===== 写给 CS1 老玩家 =====
h(doc, "写给 CS1 老玩家", 1)
para(doc, "你一定记得 1 代那个简陋的股票面板：十几支股票，一条涨跌线，买低卖高，然后没了。")
para(doc, "2 代没有股票系统。这个模组把它做了回来，并且往下挖了三层：")
table(doc,
      ["层级", "内容"],
      [["第一层 · 你熟悉的", "股票、K 线、盘口、手续费、交易所分级"],
       ["第二层 · 1 代没有的", "期货、做空、杠杆、涨跌停、停牌、熔断、印花税"],
       ["第三层 · 2 代才有的", "市民真的在贷款、真的在违约、真的被拍卖资产"]],
      widths=[5.0, 11.0])

# ===== 四大支柱 =====
h(doc, "四大支柱", 1)

h(doc, "① 行情系统 —— 386 支标的，由你的城市驱动", 2)
para(doc, "不是随机噪声。每支标的的基本面来自你城市的真实数据：")
table(doc,
      ["因子", "来源", "因子", "来源"],
      [["人口", "城市总人口", "旅游", "游客数"],
       ["教育", "受教育人口", "航空", "机场客流"],
       ["财政", "国库余额", "", ""]],
      widths=[3.5, 5.0, 3.5, 4.0])
para(doc, "城市繁荣，行情走强；财政赤字，市场承压。386 支标的（股票 + 期货）、五档盘口、蜡烛图、实时跳动。")
para(doc, "配色遵循中国市场习惯：涨 = 红，跌 = 绿。", bold=True, color=ACCENT)

h(doc, "② 市银行 —— 你既可以存钱，也可以放贷", 2)
para(doc, "你是银行，不只是玩家账户。", bold=True)
table(doc,
      ["能力", "说明"],
      [["吸收与放贷", "吸收存款、发放贷款、计算授信额度"],
       ["市民贷款", "每 30 游戏日一期，先息后本"],
       ["利率与期限", "由你调，滑块实时生效"],
       ["应收利息", "逐日累积（0.4.0 新增）—— 能看到利息一天天长大"],
       ["累计已收利息", "一共赚了多少息（0.4.0 新增）"]],
      widths=[4.0, 12.0])

h(doc, "③ 贷款审批 —— 自动还是你说了算（0.4.0 新增）", 2)
table(doc,
      ["模式", "行为"],
      [["自动模式", "贷款立即放行，你只看结果"],
       ["玩家模式", "每笔申请先入待审队列 → 你批准 / 驳回 / 一键全批"]],
      widths=[4.0, 12.0])
para(doc, "待审队列（上限 20）、审批历史（上限 100）；每笔记录申请人、金额、利率、期限、决策方式。")

h(doc, "④ 违约与拍卖 —— 借了不还的后果", 2)
table(doc,
      ["情形", "后果"],
      [["逾期", "该期应还 × 10% 违约金"],
       ["逾期 30 天以上", "强制拍卖资产"],
       ["提前还款", "未偿本金 × 10% 违约金"],
       ["拍卖区", "实时显示标的数 / 市值 / 债权 / 预计回收 / 折价率 / 覆盖率"]],
      widths=[4.0, 12.0])

doc.add_page_break()

# ===== 还有更多 =====
h(doc, "还有更多", 1)

h(doc, "并购（M&A）", 2)
para(doc, "在金融监管面板第 6 页签：待审并购提案可批准 / 驳回 / 一键全部；显示换股溢价、审批状态、历史记录。")
para(doc, "0.4.0 把批量批准从 N 次界面重建优化成 1 次，点「全部批准」不再卡顿。")

h(doc, "金融监管（独立面板，6 个页签）", 2)
table(doc,
      ["页签", "能做什么"],
      [["涨跌停", "全市场 ±% 限制（填 0 = 真·不限制）"],
       ["停牌", "单支标的停牌 / 复牌"],
       ["熔断", "全市场停止交易"],
       ["税费", "印花税（真·资金回笼）、杠杆上限"],
       ["法规", "三套预设（宽松/中性/严格）、政策公告、通胀控制、本地公司 IPO"],
       ["并购", "待审提案、换股溢价、历史记录"]],
      widths=[3.5, 12.5])

h(doc, "市债券", 2)
para(doc, "发行债券融资、付息、到期兑付；市民会买你的债；带全仓卖出按钮，页面文字不再重叠。")

h(doc, "自然灾害 + 市场冲击", 2)
para(doc, "龙卷风、冰雹、雷暴、火灾、洪水、海啸，外加明确标注为「模拟」的地质灾害（地震 / 陨石 / 天坑）。")
para(doc, "每次灾害真的会冲击市场：386 支标的按板块传导，实测金融危机 −18.68%、公司丑闻 −22.22%。")

h(doc, "市民金融档案", 2)
para(doc, "点任意市民可查看持仓、资产、收支、负债、交易记录；其财富会通过 citizen flow 桥接进交易所，影响市场情绪。")

doc.add_page_break()

# ===== 0.4.0 更新 =====
h(doc, "0.4.0 更新了什么", 1)
table(doc,
      ["内容", "说明"],
      [["应收利息逐日累积", "不会再一直显示 $0，每天能看到利息在长"],
       ["累计已收利息", "新增 interestPaid 字段"],
       ["贷款审批方式", "自动 ⇄ 玩家，带待审队列与历史"],
       ["银行单列布局", "贷款明细上移到「违约拍卖」之前，不再被裁掉"],
       ["批量并购不卡了", "N 笔从 N 次全量重建 → 1 次"],
       ["审批切换秒响应", "改为乐观更新"],
       ["界面更顺", "5 个组件 memo + 4 个 useCallback + 4 处 useMemo"],
       ["删掉银行小窗口", "反复不稳定，直接去掉，恒为全屏"]],
      widths=[4.5, 11.5])

# ===== 怎么用 =====
h(doc, "怎么用", 1)
h(doc, "安装", 2)
para(doc, "Paradox Mods 订阅，或放进 .cache\\Mods\\local 目录。")
h(doc, "三个入口", 2)
table(doc,
      ["位置", "入口", "打开什么"],
      [["屏幕右上角", "「FX 天际线金融交易所」", "主交易面板（1700×1010）"],
       ["屏幕右下角", "Paradox Mods 图标", "模组菜单里的同名入口"],
       ["主交易面板", "「市银行」按钮", "银行窗口（全屏）"]],
      widths=[3.8, 6.0, 6.2])
para(doc, "打开即玩：默认选中第一支已解锁的标的，不会一开面板就落在锁定股票上下不了单。")

doc.add_page_break()

# ===== 诚实说明 =====
h(doc, "诚实说明（重要）", 1)
para(doc, "这是模拟，不是真实金融模型。以下几点请知悉：", bold=True, color=ACCENT)
table(doc,
      ["#", "说明"],
      [["1", "周期标签（分时/5分/日K）是显示窗口，不是真的重采样 —— 游戏只提供一种粒度行情，界面已标注"],
       ["2", "破产代理：国库 ≤ 0 时，系统把可还能力视为 0，用于模拟「城市破产导致贷款无以为继」"],
       ["3", "尚未实现循环放贷（每还清一笔自动续发下一笔）—— 需同步调整既有测试语义，暂为「一份存档一笔」"],
       ["4", "交易中心建筑（ExchangeBuilding）自 0.4.0 起不再随主模组分发"],
       ["5", "需要至少一座金融办公楼，交易所才会开始运营"]],
      widths=[1.0, 15.0])

# ===== 技术底子 =====
h(doc, "技术底子", 1)
table(doc,
      ["项", "结果"],
      [["模组数量", "4 个（FinanceExchange / CitizenFinance / ExchangeExtension / NaturalDisaster）"],
       ["领域单元测试", "2941 + 1430 条断言"],
       ["快照契约", "264 个键，types.ts 未声明键 = 0"],
       ["Cohtml 兼容", "19 条禁用规则全部 0 命中"],
       ["构建", "C# 0 警告 0 错误"]],
      widths=[4.0, 12.0])
para(doc, "不是脚本拼凑的玩具 —— 有测试基线、有快照契约、有兼容性护栏。", bold=True)

# ===== 结尾 =====
doc.add_paragraph()
p = doc.add_paragraph()
p.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = p.add_run("你想在《城市：天际线 2》里当玩家，还是想当庄家？")
r.font.size = Pt(15)
r.bold = True
r.font.color.rgb = ACCENT
set_cjk(r)

p = doc.add_paragraph()
p.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = p.add_run("天际线金融交易所 —— 两个都能当。")
r.font.size = Pt(12)
r.bold = True
set_cjk(r)

doc.add_paragraph()
para(doc, "玩家交流：QQ 群（见模组页面描述）· 反馈请附 FinanceExchange.Mod.log 相关行",
     size=9, color=GRAY, align=WD_ALIGN_PARAGRAPH.CENTER)

doc.save(OUT)
print("SAVED:", OUT)
print("paragraphs:", len(doc.paragraphs), "tables:", len(doc.tables))
