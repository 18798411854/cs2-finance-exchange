# -*- coding: utf-8 -*-
"""Markdown（0.6.0 两份文档）→ 排版良好的 Word 文档（由 make-docx-v055.py 参数化派生）。

用法: python make-docx-v055.py [list|field]
    list  = 手写目录列表（默认；若存在 qa/toc-pages.json 则带页码与点线）
    field = Word 自动目录域（LibreOffice 不会自动更新，仅备选）

注：文件名保持纯 ASCII，避免中文文件名在部分工具链下出问题。
"""
import json
import os
import re
import sys

from docx import Document
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.text import (WD_ALIGN_PARAGRAPH, WD_LINE_SPACING, WD_TAB_ALIGNMENT,
                            WD_TAB_LEADER)
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Pt, RGBColor
from PIL import ImageFont

DOCS = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs"
KEY = sys.argv[1] if len(sys.argv) > 1 else "promo"

CFG = {
    "promo": {
        "md": "推广介绍-v0.6.0.md",
        "docx": "推广介绍-v0.6.0.docx",
        "cover_sub": "v0.6.0 完整介绍",
        "cover_lines": ("Cities: Skylines II 模组",
                        "四个模组 · 一套持续演算的金融市场",
                        "版本 v0.6.0"),
        "footer_text": "天际线金融交易所 · v0.6.0 完整介绍",
        "doc_title": "天际线金融交易所 v0.6.0 · 完整介绍",
        "subject": "Cities: Skylines II 金融模组推广介绍",
        "closing": "— 天际线金融交易所 v0.6.0 · 四个模组 · 一套持续演算的金融市场 —",
    },
    "changes": {
        "md": "0.6.0-新增内容说明.md",
        "docx": "0.6.0-新增内容说明.docx",
        "cover_sub": "v0.6.0 新增内容说明",
        "cover_lines": ("Cities: Skylines II 模组",
                        "给老玩家：这一版多了什么",
                        "版本 v0.6.0"),
        "footer_text": "天际线金融交易所 · v0.6.0 新增内容说明",
        "doc_title": "天际线金融交易所 v0.6.0 · 新增内容说明",
        "subject": "Cities: Skylines II 金融模组版本增量说明",
        "closing": "— 天际线金融交易所 v0.6.0 · 新增内容说明 —",
    },
}[KEY]

MD = os.path.join(DOCS, CFG["md"])
OUT = os.path.join(DOCS, CFG["docx"])

BODY_CJK = "微软雅黑"
MONO = "Consolas"
ACCENT = RGBColor(0xC0, 0x39, 0x2B)
DARK = RGBColor(0x1F, 0x2A, 0x37)
GRAY = RGBColor(0x60, 0x6A, 0x76)
LIGHT = RGBColor(0x4A, 0x55, 0x62)

HDR_FILL = "2C3E50"
ZEBRA_FILL = "F4F6F8"
CODE_FILL = "F2F3F5"
CODE_BORDER = "D8DCE2"

# A4 21cm - 2*2.54cm
CONTENT_W_CM = 21.0 - 2.54 * 2  # 15.92
CONTENT_W_TW = int(CONTENT_W_CM * 567)

BODY_PT = 10.5

# ---------------------------------------------------------------- md parsing


def parse_md(text):
    blocks = []
    lines = text.split("\n")
    i = 0
    n = len(lines)
    while i < n:
        line = lines[i]
        s = line.strip()

        if s.startswith("```"):
            i += 1
            buf = []
            while i < n and not lines[i].strip().startswith("```"):
                buf.append(lines[i].rstrip())
                i += 1
            i += 1
            blocks.append(("code", buf))
            continue

        m = re.match(r"^(#{1,6})\s+(.*)$", s)
        if m:
            blocks.append(("h", len(m.group(1)), m.group(2).strip()))
            i += 1
            continue

        if s.startswith("|") and i + 1 < n and re.match(r"^\|[\s:|-]+\|$", lines[i + 1].strip()):
            header = split_row(s)
            i += 2
            rows = []
            while i < n and lines[i].strip().startswith("|"):
                rows.append(split_row(lines[i].strip()))
                i += 1
            blocks.append(("table", header, rows))
            continue

        if re.match(r"^-{3,}$", s):
            blocks.append(("hr",))
            i += 1
            continue

        if s.startswith(">"):
            buf = []
            while i < n and lines[i].strip().startswith(">"):
                buf.append(re.sub(r"^>\s?", "", lines[i].strip()))
                i += 1
            blocks.append(("quote", buf))
            continue

        m = re.match(r"^(\s*)[-*+]\s+(.*)$", line)
        if m:
            level = 1 + (len(m.group(1).expandtabs(2)) // 2)
            blocks.append(("li", level, m.group(2).strip()))
            i += 1
            continue

        if not s:
            i += 1
            continue

        blocks.append(("p", s))
        i += 1
    return blocks


def split_row(row):
    row = row.strip()
    if row.startswith("|"):
        row = row[1:]
    if row.endswith("|"):
        row = row[:-1]
    return [c.strip() for c in row.split("|")]


def visual_len(s):
    s = re.sub(r"\*\*|`", "", s)
    return sum(2 if ord(c) > 0x2E80 else 1 for c in s)


# ------------------------------------------------------- 真实字体度量列宽
_FONT_CACHE = {}


def _font(bold=False):
    key = bold
    if key not in _FONT_CACHE:
        path = r"C:\Windows\Fonts\msyhbd.ttc" if bold else r"C:\Windows\Fonts\msyh.ttc"
        _FONT_CACHE[key] = ImageFont.truetype(path, 95)  # 9.5pt 的 10 倍，读精度更好
    return _FONT_CACHE[key]


def _span_width(text, bold=False):
    """以 9.5pt 微软雅黑度量的文本宽度（单位 pt）。"""
    return _font(bold).getlength(text) / 10.0


def cell_width_pt(text, all_bold=False):
    total = 0.0
    for part in re.split(r"(\*\*[^*]+\*\*)", text):
        if not part:
            continue
        if part.startswith("**") and part.endswith("**") and len(part) > 4:
            total += _span_width(part[2:-2], True)
        else:
            total += _span_width(part.replace("`", ""), all_bold)
    return total


CELL_MARGIN_PT = 10.0   # 左右单元格内边距 100+100 twips
CELL_SLACK_PT = 8.0     # 防抖余量（Word 与 LibreOffice 字体度量略有差异）
COL_FLOOR_CM = 1.1


def column_widths(header, rows):
    """按内容度量给出列宽（cm），总宽 = 版心宽度。

    规则：列宽先满足内容需要；过长的列封顶（否则一句话就吃掉整行），
    剩余宽度再按需要比例分配，保证短列不被压到换行。
    """
    ncol = len(header)
    need = []
    for c in range(ncol):
        n = cell_width_pt(header[c], all_bold=True)
        for r in rows:
            if c < len(r):
                n = max(n, cell_width_pt(r[c]))
        need.append((n + CELL_MARGIN_PT + CELL_SLACK_PT) / 28.3465)

    cap = CONTENT_W_CM * 0.5
    w = [min(n, cap) for n in need]
    flex = [i for i in range(ncol) if need[i] > cap]
    total = sum(w)

    if total > CONTENT_W_CM:
        fixed_sum = sum(w[i] for i in range(ncol) if i not in flex)
        rest = CONTENT_W_CM - fixed_sum
        flex_sum = sum(w[i] for i in flex)
        if flex and rest > 0 and flex_sum > 0:
            for i in flex:
                w[i] = w[i] * rest / flex_sum
        else:
            s = CONTENT_W_CM / total
            w = [x * s for x in w]
    else:
        extra = CONTENT_W_CM - total
        if flex:
            # 多出来的宽度只喂给长列（短列够用就行，拉宽反而难看）
            base = sum(need[i] for i in flex) or 1.0
            for i in flex:
                w[i] += extra * need[i] / base
        else:
            s = sum(need) or 1.0
            w = [w[i] + extra * need[i] / s for i in range(ncol)]

    # 列宽不可小于下限
    w = [max(x, COL_FLOOR_CM) for x in w]
    s = CONTENT_W_CM / sum(w)
    w = [round(x * s, 2) for x in w]
    w[-1] = round(CONTENT_W_CM - sum(w[:-1]), 2)
    return w


# ---------------------------------------------------------------- xml helpers


def set_run_fonts(run, ascii_name, east_name):
    run.font.name = ascii_name
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.insert(0, rfonts)
    for attr in ("w:asciiTheme", "w:hAnsiTheme", "w:eastAsiaTheme", "w:cstheme"):
        if rfonts.get(qn(attr)) is not None:
            del rfonts.attrib[qn(attr)]
    rfonts.set(qn("w:ascii"), ascii_name)
    rfonts.set(qn("w:hAnsi"), ascii_name)
    rfonts.set(qn("w:eastAsia"), east_name)
    rfonts.set(qn("w:cs"), ascii_name)


def strip_theme(style):
    rpr = style.element.find(qn("w:rPr"))
    if rpr is None:
        return
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is not None:
        for attr in ("w:asciiTheme", "w:hAnsiTheme", "w:eastAsiaTheme", "w:cstheme"):
            if rfonts.get(qn(attr)) is not None:
                del rfonts.attrib[qn(attr)]
    color = rpr.find(qn("w:color"))
    if color is not None:
        for attr in ("w:themeColor", "w:themeShade", "w:themeTint"):
            if color.get(qn(attr)) is not None:
                del color.attrib[qn(attr)]


def style_fonts(style, ascii_name, east_name, size=None, bold=None, color=None):
    style.font.name = ascii_name
    strip_theme(style)
    if size is not None:
        style.font.size = Pt(size)
    if bold is not None:
        style.font.bold = bold
    if color is not None:
        style.font.color.rgb = color
    rpr = style.element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.insert(0, rfonts)
    rfonts.set(qn("w:ascii"), ascii_name)
    rfonts.set(qn("w:hAnsi"), ascii_name)
    rfonts.set(qn("w:eastAsia"), east_name)
    rfonts.set(qn("w:cs"), ascii_name)


def shade_run(run, fill):
    rpr = run._element.get_or_add_rPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    rpr.append(shd)


def shade_para(paragraph, fill):
    ppr = paragraph._p.get_or_add_pPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    ppr.append(shd)


def border_para(paragraph, color=CODE_BORDER, size=4, space=6, sides=("top", "left", "bottom", "right")):
    ppr = paragraph._p.get_or_add_pPr()
    pbdr = ppr.find(qn("w:pBdr"))
    if pbdr is None:
        pbdr = OxmlElement("w:pBdr")
        ppr.append(pbdr)
    for side in sides:
        el = OxmlElement("w:" + side)
        el.set(qn("w:val"), "single")
        el.set(qn("w:sz"), str(size))
        el.set(qn("w:space"), str(space))
        el.set(qn("w:color"), color)
        pbdr.append(el)


def shade_cell(cell, fill):
    tcpr = cell._tc.get_or_add_tcPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    tcpr.append(shd)


def set_cell_margins(table, top=60, bottom=60, left=100, right=100):
    tblpr = table._tbl.tblPr
    mar = OxmlElement("w:tblCellMar")
    for side, val in (("top", top), ("left", left), ("bottom", bottom), ("right", right)):
        el = OxmlElement("w:" + side)
        el.set(qn("w:w"), str(val))
        el.set(qn("w:type"), "dxa")
        mar.append(el)
    tblpr.append(mar)


def set_table_borders(table, color="D3D8DE", size=4):
    tblpr = table._tbl.tblPr
    borders = OxmlElement("w:tblBorders")
    for side in ("top", "left", "bottom", "right", "insideH", "insideV"):
        el = OxmlElement("w:" + side)
        el.set(qn("w:val"), "single")
        el.set(qn("w:sz"), str(size))
        el.set(qn("w:space"), "0")
        el.set(qn("w:color"), color)
        borders.append(el)
    tblpr.append(borders)


def set_table_layout(table, mode="autofit"):
    tblpr = table._tbl.tblPr
    layout = OxmlElement("w:tblLayout")
    layout.set(qn("w:type"), mode)
    tblpr.append(layout)


def row_no_split(row, header=False):
    trpr = row._tr.get_or_add_trPr()
    el = OxmlElement("w:cantSplit")
    trpr.append(el)
    if header:
        el = OxmlElement("w:tblHeader")
        trpr.append(el)


def add_field(paragraph, instr, placeholder="1", size=8.5, color=GRAY):
    runs = []
    r = paragraph.add_run()
    fc = OxmlElement("w:fldChar")
    fc.set(qn("w:fldCharType"), "begin")
    r._r.append(fc)
    runs.append(r)

    r = paragraph.add_run()
    it = OxmlElement("w:instrText")
    it.set(qn("xml:space"), "preserve")
    it.text = " %s " % instr
    r._r.append(it)
    runs.append(r)

    r = paragraph.add_run()
    fc = OxmlElement("w:fldChar")
    fc.set(qn("w:fldCharType"), "separate")
    r._r.append(fc)
    runs.append(r)

    runs.append(paragraph.add_run(placeholder))

    r = paragraph.add_run()
    fc = OxmlElement("w:fldChar")
    fc.set(qn("w:fldCharType"), "end")
    r._r.append(fc)
    runs.append(r)

    for r in runs:
        r.font.size = Pt(size)
        r.font.color.rgb = color
        set_run_fonts(r, BODY_CJK, BODY_CJK)


# ---------------------------------------------------------------- inline text

INLINE_RE = re.compile(r"(\*\*.+?\*\*|`[^`]+`)")


def add_rich(paragraph, text, size=BODY_PT, color=None, bold=False, mono_size=None):
    # `\*` = 转义星号（`*ST` 之类），先换成私用区占位符，行内分割拆不开它，
    # 分割后逐段还原，避免 `**\*ST**` 被渲染成斜体
    text = text.replace("\\*", "\ue000")
    for seg in INLINE_RE.split(text):
        if not seg:
            continue
        seg = seg.replace("\ue000", "*")
        if seg.startswith("**") and seg.endswith("**") and len(seg) > 4:
            r = paragraph.add_run(seg[2:-2])
            r.font.size = Pt(size)
            r.bold = True
            r.font.color.rgb = color if color is not None else DARK
            set_run_fonts(r, BODY_CJK, BODY_CJK)
        elif seg.startswith("`") and seg.endswith("`") and len(seg) > 2:
            r = paragraph.add_run(seg[1:-1])
            r.font.size = Pt(mono_size or size - 1)
            r.font.color.rgb = RGBColor(0x1F, 0x2A, 0x37)
            set_run_fonts(r, MONO, BODY_CJK)
            shade_run(r, "EFF1F4")
        else:
            r = paragraph.add_run(seg)
            r.font.size = Pt(size)
            r.bold = bold
            r.font.color.rgb = color if color is not None else DARK
            set_run_fonts(r, BODY_CJK, BODY_CJK)


def plain(text):
    return re.sub(r"\*\*|`", "", text)


# ---------------------------------------------------------------- doc building

_ORDER = {
    "pPr": ["pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr",
            "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd",
            "tabs", "suppressAutoHyphens", "kinsoku", "wordWrap",
            "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN",
            "bidi", "adjustRightInd", "snapToGrid", "spacing", "ind",
            "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc",
            "textDirection", "textAlignment", "textboxTightWrap",
            "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange"],
    "rPr": ["rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps",
            "strike", "dstrike", "outline", "shadow", "emboss", "imprint",
            "noProof", "snapToGrid", "vanish", "webHidden", "color", "spacing",
            "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect",
            "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang",
            "eastAsianLayout", "specVanish", "oMath"],
    "tblPr": ["tblStyle", "tblpPr", "tblOverlap", "bidiVisual",
              "tblStyleRowBandSize", "tblStyleColBandSize", "tblW", "jc",
              "tblCellSpacing", "tblInd", "tblBorders", "shd", "tblLayout",
              "tblCellMar", "tblLook", "tblCaption", "tblDescription"],
    "trPr": ["cnfStyle", "divId", "gridBefore", "gridAfter", "wBefore",
             "wAfter", "cantSplit", "trHeight", "tblHeader", "tblCellSpacing",
             "jc", "hidden", "ins", "del", "trPrChange"],
    "tcPr": ["cnfStyle", "tcW", "gridSpan", "hMerge", "vMerge", "tcBorders",
             "shd", "noWrap", "tcMar", "textDirection", "tcFitText", "vAlign",
             "hideMark", "headers", "cellIns", "cellDel", "cellMerge",
             "tcPrChange"],
}


def normalize_order(doc):
    """按 OOXML schema 顺序重排 pPr/rPr/tblPr/trPr/tcPr 子元素。

    手工 append 的 pBdr/shd/tblBorders/tblLayout/tblCellMar 会排在
    spacing/jc/vAlign 之后，属于非法顺序：Word 可能报错，LibreOffice
    会静默丢弃这些属性（表格列宽因此被重新计算）。统一排序后两边都正常。
    """
    idx = {k: {qn("w:" + n): i for i, n in enumerate(v)} for k, v in _ORDER.items()}

    def walk(root):
        for tag, table in idx.items():
            for el in root.iter(qn("w:" + tag)):
                kids = list(el)
                if not kids:
                    continue
                kids.sort(key=lambda e: table.get(e.tag, len(table)))
                for k in list(el):
                    el.remove(k)
                for k in kids:
                    el.append(k)

    walk(doc.element.body)
    for sec in doc.sections:
        for part in (sec.header, sec.footer, sec.first_page_header,
                     sec.first_page_footer):
            try:
                walk(part._element)
            except Exception:
                pass


def strip_courier(path):
    """删掉包里所有 Courier 字体声明（模板残留，正文从不使用），
    让 LibreOffice 的字体回退报告保持干净。"""
    import shutil
    import zipfile
    from lxml import etree

    W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    NS = {"w": W}

    def q(tag):
        return "{%s}%s" % (W, tag)

    with zipfile.ZipFile(path) as z:
        items = [(i, z.read(i.filename)) for i in z.infolist()]

    changed = []
    out = []
    for info, data in items:
        name = info.filename
        if name in ("word/fontTable.xml", "word/styles.xml", "word/stylesWithEffects.xml"):
            try:
                root = etree.fromstring(data)
            except Exception:
                out.append((info, data))
                continue
            removed = 0
            for f in root.findall(".//w:font", NS):
                if (f.get(q("name")) or "").lower() == "courier":
                    f.getparent().remove(f)
                    removed += 1
            for st in root.findall(".//w:style", NS):
                rf = st.findall("./w:rPr/w:rFonts", NS)
                if rf and (rf[0].get(q("ascii")) or "").lower() == "courier":
                    st.getparent().remove(st)
                    removed += 1
            if removed:
                data = etree.tostring(root, xml_declaration=True,
                                      encoding="UTF-8", standalone=True)
                changed.append((name, removed))
        out.append((info, data))

    if changed:
        tmp = path + ".tmp"
        with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED) as z:
            for info, data in out:
                zi = zipfile.ZipInfo(info.filename, date_time=info.date_time)
                zi.compress_type = zipfile.ZIP_DEFLATED
                zi.external_attr = info.external_attr
                z.writestr(zi, data)
        shutil.move(tmp, path)
    return changed


def build(toc_mode="list"):
    with open(MD, "r", encoding="utf-8") as f:
        blocks = parse_md(f.read())

    doc = Document()

    # ---- page setup
    sec = doc.sections[0]
    sec.page_width = Cm(21.0)
    sec.page_height = Cm(29.7)
    sec.top_margin = Cm(2.54)
    sec.bottom_margin = Cm(2.54)
    sec.left_margin = Cm(2.54)
    sec.right_margin = Cm(2.54)
    sec.header_distance = Cm(1.5)
    sec.footer_distance = Cm(1.5)

    # ---- styles
    normal = doc.styles["Normal"]
    style_fonts(normal, BODY_CJK, BODY_CJK, size=BODY_PT, color=DARK)
    pf = normal.paragraph_format
    pf.line_spacing_rule = WD_LINE_SPACING.MULTIPLE
    pf.line_spacing = 1.4
    pf.space_before = Pt(0)
    pf.space_after = Pt(6)

    h1 = doc.styles["Heading 1"]
    style_fonts(h1, BODY_CJK, BODY_CJK, size=15.5, bold=True, color=DARK)
    h1.paragraph_format.space_before = Pt(20)
    h1.paragraph_format.space_after = Pt(9)
    h1.paragraph_format.line_spacing = 1.2
    h1.paragraph_format.keep_with_next = True
    border_para_style = h1.element.get_or_add_pPr()
    pbdr = OxmlElement("w:pBdr")
    bottom = OxmlElement("w:bottom")
    bottom.set(qn("w:val"), "single")
    bottom.set(qn("w:sz"), "8")
    bottom.set(qn("w:space"), "5")
    bottom.set(qn("w:color"), "C0392B")
    pbdr.append(bottom)
    border_para_style.append(pbdr)

    h2 = doc.styles["Heading 2"]
    style_fonts(h2, BODY_CJK, BODY_CJK, size=12.5, bold=True, color=ACCENT)
    h2.paragraph_format.space_before = Pt(13)
    h2.paragraph_format.space_after = Pt(5)
    h2.paragraph_format.line_spacing = 1.2
    h2.paragraph_format.keep_with_next = True

    # 封面主标题用内置 Title 样式（大纲层级：标题），去掉模板自带的边框
    title_style = doc.styles["Title"]
    style_fonts(title_style, BODY_CJK, BODY_CJK, size=34, bold=True, color=ACCENT)
    title_style.paragraph_format.space_before = Pt(0)
    title_style.paragraph_format.space_after = Pt(4)
    title_style.paragraph_format.line_spacing = 1.1
    t_ppr = title_style.element.get_or_add_pPr()
    old_bdr = t_ppr.find(qn("w:pBdr"))
    if old_bdr is not None:
        t_ppr.remove(old_bdr)

    for name, indent in (("List Bullet", 0.0), ("List Bullet 2", 0.0)):
        try:
            st = doc.styles[name]
        except KeyError:
            continue
        style_fonts(st, BODY_CJK, BODY_CJK, size=BODY_PT, color=DARK)
        st.paragraph_format.line_spacing = 1.35
        st.paragraph_format.space_after = Pt(3)
        st.paragraph_format.space_before = Pt(0)

    # docDefaults eastAsia
    styles_el = doc.styles.element
    rpr_default = styles_el.find(qn("w:docDefaults")).find(qn("w:rPrDefault")).find(qn("w:rPr"))
    rfonts = rpr_default.find(qn("w:rFonts"))
    if rfonts is not None:
        for attr in ("w:asciiTheme", "w:hAnsiTheme", "w:eastAsiaTheme", "w:cstheme"):
            if rfonts.get(qn(attr)) is not None:
                del rfonts.attrib[qn(attr)]
        rfonts.set(qn("w:ascii"), BODY_CJK)
        rfonts.set(qn("w:hAnsi"), BODY_CJK)
        rfonts.set(qn("w:eastAsia"), BODY_CJK)

    # ---- footer (页码), cover page has no footer
    sec.different_first_page_header_footer = True
    footer = sec.footer
    fp = footer.paragraphs[0]
    fp.text = ""
    fp.paragraph_format.space_before = Pt(4)
    fp.paragraph_format.space_after = Pt(0)
    fp.paragraph_format.line_spacing = 1.0
    border_para(fp, color="D8DCE2", size=4, space=4, sides=("top",))
    fp.paragraph_format.tab_stops.add_tab_stop(Cm(CONTENT_W_CM), WD_TAB_ALIGNMENT.RIGHT)

    r = fp.add_run(CFG["footer_text"])
    r.font.size = Pt(8.5)
    r.font.color.rgb = GRAY
    set_run_fonts(r, BODY_CJK, BODY_CJK)
    r = fp.add_run("\t")
    r.font.size = Pt(8.5)
    r = fp.add_run("第 ")
    r.font.size = Pt(8.5)
    r.font.color.rgb = GRAY
    set_run_fonts(r, BODY_CJK, BODY_CJK)
    add_field(fp, "PAGE", "2")
    r = fp.add_run(" 页 / 共 ")
    r.font.size = Pt(8.5)
    r.font.color.rgb = GRAY
    set_run_fonts(r, BODY_CJK, BODY_CJK)
    add_field(fp, "NUMPAGES", "12")
    r = fp.add_run(" 页")
    r.font.size = Pt(8.5)
    r.font.color.rgb = GRAY
    set_run_fonts(r, BODY_CJK, BODY_CJK)

    # ---- collect headings + cover info
    h1_text = ""
    headings = []  # (md_level, text)
    for b in blocks:
        if b[0] == "h":
            if b[1] == 1:
                h1_text = b[2]
            else:
                headings.append((b[1], b[2]))

    quotes = [b for b in blocks if b[0] == "quote"]

    # ================= 封面 =================
    def blank(pts=10.5, count=1):
        for _ in range(count):
            p = doc.add_paragraph()
            p.paragraph_format.space_after = Pt(0)
            p.paragraph_format.line_spacing = 1.0
            r = p.add_run("")
            r.font.size = Pt(pts)

    blank(14, 4)

    p = doc.add_paragraph(style="Title")
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_after = Pt(4)
    p.paragraph_format.line_spacing = 1.1
    r = p.add_run("天际线金融交易所")
    r.font.size = Pt(34)
    r.bold = True
    r.font.color.rgb = ACCENT
    set_run_fonts(r, BODY_CJK, BODY_CJK)

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_after = Pt(2)
    r = p.add_run("SKYLINE FINANCIAL EXCHANGE")
    r.font.size = Pt(10)
    r.bold = True
    r.font.color.rgb = GRAY
    set_run_fonts(r, BODY_CJK, BODY_CJK)

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_before = Pt(10)
    p.paragraph_format.space_after = Pt(0)
    p.paragraph_format.line_spacing = 1.2
    r = p.add_run(CFG["cover_sub"])
    r.font.size = Pt(18)
    r.bold = True
    r.font.color.rgb = DARK
    set_run_fonts(r, BODY_CJK, BODY_CJK)

    blank(10.5, 1)

    # 分隔线
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(14)
    p.paragraph_format.line_spacing = 1.0
    pPr = p._p.get_or_add_pPr()
    pbdr = OxmlElement("w:pBdr")
    bottom = OxmlElement("w:bottom")
    bottom.set(qn("w:val"), "single")
    bottom.set(qn("w:sz"), "6")
    bottom.set(qn("w:space"), "1")
    bottom.set(qn("w:color"), "C0392B")
    pbdr.append(bottom)
    pPr.append(pbdr)

    qlines = quotes[0][1] if quotes else []
    for idx, q in enumerate(qlines):
        p = doc.add_paragraph()
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.space_after = Pt(8 if idx == 0 else 0)
        p.paragraph_format.line_spacing = 1.5
        add_rich(p, plain(q) if idx else q, size=11.5 if idx == 0 else 10.5,
                 color=LIGHT if idx == 0 else GRAY)

    blank(10.5, 3)

    for txt in CFG["cover_lines"]:
        p = doc.add_paragraph()
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.space_after = Pt(2)
        p.paragraph_format.line_spacing = 1.35
        r = p.add_run(txt)
        r.font.size = Pt(9.5)
        r.font.color.rgb = GRAY
        set_run_fonts(r, BODY_CJK, BODY_CJK)

    # ================= 目录 =================
    p = doc.add_paragraph()
    p.paragraph_format.page_break_before = True
    p.paragraph_format.space_before = Pt(0)
    p.paragraph_format.space_after = Pt(10)
    p.paragraph_format.line_spacing = 1.2
    r = p.add_run("目　录")
    r.font.size = Pt(20)
    r.bold = True
    r.font.color.rgb = DARK
    set_run_fonts(r, BODY_CJK, BODY_CJK)
    pPr = p._p.get_or_add_pPr()
    pbdr = OxmlElement("w:pBdr")
    bottom = OxmlElement("w:bottom")
    bottom.set(qn("w:val"), "single")
    bottom.set(qn("w:sz"), "6")
    bottom.set(qn("w:space"), "6")
    bottom.set(qn("w:color"), "C0392B")
    pbdr.append(bottom)
    pPr.append(pbdr)

    if toc_mode == "field":
        p = doc.add_paragraph()
        p.paragraph_format.space_before = Pt(6)
        runs = []
        r = p.add_run()
        fc = OxmlElement("w:fldChar")
        fc.set(qn("w:fldCharType"), "begin")
        r._r.append(fc)
        r = p.add_run()
        it = OxmlElement("w:instrText")
        it.set(qn("xml:space"), "preserve")
        it.text = ' TOC \\o "1-2" \\h \\z \\u '
        r._r.append(it)
        r = p.add_run()
        fc = OxmlElement("w:fldChar")
        fc.set(qn("w:fldCharType"), "separate")
        r._r.append(fc)
        ph = p.add_run("打开文档后右键「更新域」即可生成目录（含页码，可点击跳转）。")
        ph.font.size = Pt(10.5)
        ph.font.color.rgb = GRAY
        set_run_fonts(ph, BODY_CJK, BODY_CJK)
        r = p.add_run()
        fc = OxmlElement("w:fldChar")
        fc.set(qn("w:fldCharType"), "end")
        r._r.append(fc)

        settings = doc.settings.element
        upd = OxmlElement("w:updateFields")
        upd.set(qn("w:val"), "true")
        settings.append(upd)
    else:
        toc_pages = {}
        json_path = os.path.join(DOCS, "qa", "toc-pages-%s.json" % KEY)
        if os.path.exists(json_path):
            with open(json_path, "r", encoding="utf-8") as f:
                toc_pages = json.load(f)
        for lvl, text in headings:
            label = plain(text)
            lookup = re.sub(r"\s+", "", label)
            p = doc.add_paragraph()
            p.paragraph_format.line_spacing = 1.25
            if lvl == 2:
                p.paragraph_format.space_before = Pt(7)
                p.paragraph_format.space_after = Pt(2)
                p.paragraph_format.left_indent = Cm(0)
                r = p.add_run(label)
                r.font.size = Pt(12)
                r.bold = True
                r.font.color.rgb = DARK
            else:
                p.paragraph_format.space_before = Pt(0)
                p.paragraph_format.space_after = Pt(1)
                p.paragraph_format.left_indent = Cm(0.9)
                r = p.add_run(label)
                r.font.size = Pt(10.5)
                r.font.color.rgb = LIGHT
            set_run_fonts(r, BODY_CJK, BODY_CJK)

            if lookup in toc_pages:
                p.paragraph_format.tab_stops.add_tab_stop(
                    Cm(CONTENT_W_CM), WD_TAB_ALIGNMENT.RIGHT, WD_TAB_LEADER.DOTS)
                r2 = p.add_run("\t" + str(toc_pages[lookup]))
                r2.font.size = Pt(11 if lvl == 2 else 10.5)
                r2.bold = (lvl == 2)
                r2.font.color.rgb = DARK if lvl == 2 else GRAY
                set_run_fonts(r2, BODY_CJK, BODY_CJK)

        if not toc_pages:
            pass  # 无页码数据时不加说明文字（避免目录溢出到第二页）

    # ================= 正文 =================
    n_table = 0
    first_body = [True]
    last_p = [None]   # 上一个段落，用来给「表格前的引导句」「小标签」加 keep_with_next

    def mark_break(p):
        if first_body[0]:
            p.paragraph_format.page_break_before = True
            first_body[0] = False

    for b in blocks:
        kind = b[0]

        if kind == "h":
            lvl, text = b[1], b[2]
            if lvl == 1:
                continue  # 标题已在封面
            style = "Heading 1" if lvl == 2 else "Heading 2"
            p = doc.add_paragraph(style=style)
            r = p.add_run(text)
            r.bold = True
            set_run_fonts(r, BODY_CJK, BODY_CJK)
            mark_break(p)
            last_p[0] = p
            continue

        if kind == "hr":
            continue

        if kind == "quote":
            # 引言已放在封面，正文不重复
            continue

        if kind == "p":
            text = b[1]
            p = doc.add_paragraph()
            p.paragraph_format.space_after = Pt(7)
            # 整段加粗的「小标签」段落
            m = re.fullmatch(r"\*\*(.+)\*\*", text)
            if m:
                p.paragraph_format.space_before = Pt(8)
                p.paragraph_format.space_after = Pt(4)
                p.paragraph_format.keep_with_next = True
                r = p.add_run(m.group(1))
                r.font.size = Pt(11)
                r.bold = True
                r.font.color.rgb = DARK
                set_run_fonts(r, BODY_CJK, BODY_CJK)
            else:
                add_rich(p, text)
            mark_break(p)
            last_p[0] = p
            continue

        if kind == "li":
            lvl, text = b[1], b[2]
            style = "List Bullet" if lvl <= 1 else "List Bullet 2"
            p = doc.add_paragraph(style=style)
            add_rich(p, text)
            mark_break(p)
            last_p[0] = p
            continue

        if kind == "code":
            p = doc.add_paragraph()
            p.paragraph_format.left_indent = Cm(0)
            p.paragraph_format.right_indent = Cm(0)
            p.paragraph_format.space_before = Pt(8)
            p.paragraph_format.space_after = Pt(10)
            p.paragraph_format.line_spacing = 1.28
            p.paragraph_format.keep_together = True
            shade_para(p, CODE_FILL)
            border_para(p, color=CODE_BORDER, size=4, space=4)
            for idx, line in enumerate(b[1]):
                if idx:
                    p.add_run().add_break()
                if line == "":
                    p.add_run(" ")
                else:
                    r = p.add_run(line)
                    r.font.size = Pt(9)
                    r.font.color.rgb = RGBColor(0x27, 0x32, 0x3E)
                    set_run_fonts(r, MONO, BODY_CJK)
            mark_break(p)
            last_p[0] = p
            continue

        if kind == "table":
            header, rows = b[1], b[2]
            ncol = len(header)
            widths = column_widths(header, rows)
            # 表格前的引导句/标题与表格同页
            if last_p[0] is not None:
                last_p[0].paragraph_format.keep_with_next = True
                last_p[0] = None

            t = doc.add_table(rows=1, cols=ncol)
            t.style = "Table Grid"
            t.alignment = WD_TABLE_ALIGNMENT.CENTER
            t.autofit = False   # 生成 w:tblLayout w:type="fixed"
            set_table_borders(t, color="D3D8DE", size=4)
            set_cell_margins(t, top=70, bottom=70, left=100, right=100)

            tblpr = t._tbl.tblPr
            old = tblpr.find(qn("w:tblW"))
            if old is not None:
                tblpr.remove(old)
            tblw = OxmlElement("w:tblW")
            tblw.set(qn("w:w"), str(CONTENT_W_TW))
            tblw.set(qn("w:type"), "dxa")
            tblpr.append(tblw)

            for i, w in enumerate(widths):
                t.columns[i].width = Cm(w)

            hdr = t.rows[0]
            row_no_split(hdr, header=True)
            for i, name in enumerate(header):
                cell = hdr.cells[i]
                cell.width = Cm(widths[i])
                cell.text = ""
                p = cell.paragraphs[0]
                p.alignment = WD_ALIGN_PARAGRAPH.CENTER
                p.paragraph_format.space_before = Pt(0)
                p.paragraph_format.space_after = Pt(0)
                p.paragraph_format.line_spacing = 1.2
                add_rich(p, name, size=9.5, bold=True,
                         color=RGBColor(0xFF, 0xFF, 0xFF))
                shade_cell(cell, HDR_FILL)
                cell.vertical_alignment = 1  # center

            for ri, row in enumerate(rows):
                tr = t.add_row()
                row_no_split(tr)
                for i in range(ncol):
                    cell = tr.cells[i]
                    cell.width = Cm(widths[i])
                    cell.text = ""
                    p = cell.paragraphs[0]
                    p.paragraph_format.space_before = Pt(0)
                    p.paragraph_format.space_after = Pt(0)
                    p.paragraph_format.line_spacing = 1.2
                    val = row[i] if i < len(row) else ""
                    add_rich(p, val, size=9.5, color=DARK, mono_size=9)
                    if ri % 2 == 1:
                        shade_cell(cell, ZEBRA_FILL)
                    cell.vertical_alignment = 1

            # 小表格整表不跨页
            if len(rows) + 1 <= 9:
                for row_obj in t.rows[:-1]:
                    for cell in row_obj.cells:
                        for p in cell.paragraphs:
                            p.paragraph_format.keep_with_next = True

            n_table += 1
            # 表后留白
            gap = doc.add_paragraph()
            gap.paragraph_format.space_before = Pt(0)
            gap.paragraph_format.space_after = Pt(0)
            gap.paragraph_format.line_spacing = 1.0
            gr = gap.add_run("")
            gr.font.size = Pt(5)
            continue

    # 结尾收束（排版设计元素，不属于 Markdown 内容）
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_before = Pt(30)
    p.paragraph_format.space_after = Pt(0)
    r = p.add_run(CFG["closing"])
    r.font.size = Pt(9.5)
    r.font.color.rgb = GRAY
    set_run_fonts(r, BODY_CJK, BODY_CJK)

    # 清除模板里未使用、引用 Courier 的残留样式（正文/表格/代码均不使用它们），
    # 避免 LibreOffice 转换时报 missingFonts: Courier 的误导性告警。
    for st in list(doc.styles):
        el = st.element
        rpr = el.find(qn("w:rPr"))
        if rpr is None:
            continue
        rf = rpr.find(qn("w:rFonts"))
        if rf is None:
            continue
        if (rf.get(qn("w:ascii")) or "").lower() == "courier":
            el.getparent().remove(el)

    # 修正手工写入 XML 的元素顺序（否则 Word/LibreOffice 会丢弃属性）
    normalize_order(doc)

    # 文档属性
    cp = doc.core_properties
    cp.title = CFG["doc_title"]
    cp.subject = CFG["subject"]
    cp.author = "大a掌舵人"
    cp.comments = "由 %s 转换" % CFG["md"]

    doc.save(OUT)
    print("SAVED:", OUT)
    print("tables:", len(doc.tables), "paragraphs:", len(doc.paragraphs))
    print("courier stripped:", strip_courier(OUT))
    return doc


if __name__ == "__main__":
    build("list")
