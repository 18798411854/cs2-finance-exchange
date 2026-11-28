# -*- coding: utf-8 -*-
"""由 make-docx-v055.py 派生 v0.6.0 的生成器（两种文档：changes / promo）。

只做「参数化」改造，排版代码逐字沿用 v0.5.5，避免另写一套引入回归。
用法: python gen-v060.py   # 生成 make-docx-v060.py
"""
import io

SRC = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs\make-docx-v055.py"
DST = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs\make-docx-v060.py"

src = io.open(SRC, encoding="utf-8").read()

REPL = []

# 1) 顶部：MD/OUT → 配置表
REPL.append((
    '''MD = os.path.join(DOCS, "推广介绍-v0.5.5.md")
OUT = os.path.join(DOCS, "天际线金融交易所-推广介绍-v0.5.5.docx")''',
    '''KEY = sys.argv[1] if len(sys.argv) > 1 else "promo"

CFG = {
    "promo": {
        "md": "推广介绍-v0.6.0.md",
        "docx": "天际线金融交易所-推广介绍-v0.6.0.docx",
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
OUT = os.path.join(DOCS, CFG["docx"])'''))

# 2) 封面副标题
REPL.append(('p.add_run("v0.5.5 完整介绍")', 'p.add_run(CFG["cover_sub"])'))

# 3) 页脚
REPL.append((
    'r = fp.add_run("天际线金融交易所 · v0.5.5 完整介绍")',
    'r = fp.add_run(CFG["footer_text"])'))

# 4) 封面底部三行
REPL.append((
    'for txt in ("Cities: Skylines II 模组", "四个模组 · 一套持续演算的金融市场", "版本 v0.5.5"):',
    'for txt in CFG["cover_lines"]:'))

# 5) 结尾收束
REPL.append((
    'r = p.add_run("— 天际线金融交易所 v0.5.5 · 四个模组 · 一套持续演算的金融市场 —")',
    'r = p.add_run(CFG["closing"])'))

# 6) 目录页码表按 KEY 分文件
REPL.append((
    'json_path = os.path.join(DOCS, "qa", "toc-pages.json")',
    'json_path = os.path.join(DOCS, "qa", "toc-pages-%s.json" % KEY)'))

# 7) 文档属性
REPL.append((
    'cp.title = "天际线金融交易所 v0.5.5 · 完整介绍"',
    'cp.title = CFG["doc_title"]'))
REPL.append((
    'cp.subject = "Cities: Skylines II 金融模组推广介绍"',
    'cp.subject = CFG["subject"]'))
REPL.append((
    'cp.comments = "由 推广介绍-v0.5.5.md 转换"',
    'cp.comments = "由 %s 转换" % CFG["md"]'))

# 8) 入口：KEY 作为唯一参数
REPL.append((
    '''if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else "list"
    build(mode)''',
    '''if __name__ == "__main__":
    build("list")'''))

# 9) 推广介绍 docx 文件名去掉「天际线金融交易所-」前缀（与历史版本命名一致）
REPL.append((
    '"docx": "天际线金融交易所-推广介绍-v0.6.0.docx",',
    '"docx": "推广介绍-v0.6.0.docx",'))

# 10) `\*` 转义星号（`*ST` 之类）先换私用区占位符，避免被行内加粗规则拆开渲染成斜体
REPL.append((
    '''def add_rich(paragraph, text, size=BODY_PT, color=None, bold=False, mono_size=None):
    for seg in INLINE_RE.split(text):
        if not seg:
            continue
        if seg.startswith("**") and seg.endswith("**") and len(seg) > 4:''',
    '''def add_rich(paragraph, text, size=BODY_PT, color=None, bold=False, mono_size=None):
    # `\\*` = 转义星号（`*ST` 之类），先换成私用区占位符，行内分割拆不开它，
    # 分割后逐段还原，避免 `**\\*ST**` 被渲染成斜体
    text = text.replace("\\\\*", "\\ue000")
    for seg in INLINE_RE.split(text):
        if not seg:
            continue
        seg = seg.replace("\\ue000", "*")
        if seg.startswith("**") and seg.endswith("**") and len(seg) > 4:'''))

# 11) 目录页码查表：键做去空白归一化（toc-from-pdf 输出的键已去空白）
REPL.append((
    '''        for lvl, text in headings:
            label = plain(text)
            p = doc.add_paragraph()''',
    '''        for lvl, text in headings:
            label = plain(text)
            lookup = re.sub(r"\\s+", "", label)
            p = doc.add_paragraph()'''))
REPL.append((
    '''            if label in toc_pages:''',
    '''            if lookup in toc_pages:'''))
REPL.append((
    '''                r2 = p.add_run("\\t" + str(toc_pages[label]))''',
    '''                r2 = p.add_run("\\t" + str(toc_pages[lookup]))'''))

out = src
for old, new in REPL:
    if old not in out:
        raise SystemExit("MISSING SNIPPET:\n" + old[:200])
    out = out.replace(old, new, 1)

out = out.replace(
    '"""Markdown（推广介绍-v0.5.5.md）→ 排版良好的 Word 文档。',
    '"""Markdown（0.6.0 两份文档）→ 排版良好的 Word 文档（由 make-docx-v055.py 参数化派生）。')

io.open(DST, "w", encoding="utf-8").write(out)
print("WROTE", DST, len(out), "chars")
for i, (old, new) in enumerate(REPL, 1):
    print("  %02d ok: %s" % (i, old.split(chr(10))[0][:70]))
