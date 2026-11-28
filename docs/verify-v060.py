# -*- coding: utf-8 -*-
"""核对 md → docx（v0.6.0 两份文档）：标题、表格、代码块、列表、逐条文本是否丢失。

用法: python verify-v060.py changes|promo
"""
import io
import json
import os
import re
import sys

from docx import Document
from docx.oxml.ns import qn

sys.stdout.reconfigure(encoding="utf-8")

DOCS = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs"

CFG = {
    "promo": ("推广介绍-v0.6.0.md", "推广介绍-v0.6.0.docx"),
    "changes": ("0.6.0-新增内容说明.md", "0.6.0-新增内容说明.docx"),
}[sys.argv[1] if len(sys.argv) > 1 else "promo"]

MD = os.path.join(DOCS, CFG[0])
OUT = os.path.join(DOCS, CFG[1])


def parse_md(text):
    blocks, lines, i, n = [], text.split("\n"), 0, len(text.split("\n"))
    while i < n:
        s = lines[i].strip()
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
            def row(x):
                x = x.strip().strip("|")
                return [c.strip() for c in x.split("|")]
            header = row(s)
            i += 2
            rows = []
            while i < n and lines[i].strip().startswith("|"):
                rows.append(row(lines[i].strip()))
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
        m = re.match(r"^(\s*)[-*+]\s+(.*)$", lines[i])
        if m:
            blocks.append(("li", 1 + len(m.group(1).expandtabs(2)) // 2, m.group(2).strip()))
            i += 1
            continue
        if not s:
            i += 1
            continue
        blocks.append(("p", s))
        i += 1
    return blocks


def norm(s):
    s = s.replace("**", "").replace("`", "")
    s = s.replace("\\|", "|")
    s = s.replace("\\*", "*")
    s = s.replace("\u3000", "")
    return re.sub(r"\s+", "", s)


md_text = io.open(MD, encoding="utf-8").read()
blocks = parse_md(md_text)
doc = Document(OUT)

docx_chunks = [p.text for p in doc.paragraphs]
for t in doc.tables:
    for r in t.rows:
        for c in r.cells:
            docx_chunks.append(c.text)
docx_all = norm("".join(docx_chunks))

md_h = {}
for b in blocks:
    if b[0] == "h":
        md_h[b[1]] = md_h.get(b[1], 0) + 1

style_counts = {}
for p in doc.paragraphs:
    nm = p.style.name
    if nm in ("Title", "Heading 1", "Heading 2", "Heading 3"):
        style_counts[nm] = style_counts.get(nm, 0) + 1

md_tables = [b for b in blocks if b[0] == "table"]
shape_ok, mismatch = True, []
for idx, b in enumerate(md_tables, 1):
    header, rows = b[1], b[2]
    if idx - 1 >= len(doc.tables):
        shape_ok = False
        break
    t = doc.tables[idx - 1]
    if (len(t.rows), len(t.columns)) != (len(rows) + 1, len(header)):
        shape_ok = False
    for ci, h in enumerate(header):
        if ci < len(t.rows[0].cells) and norm(t.rows[0].cells[ci].text) != norm(h):
            mismatch.append((idx, "header", ci, h, t.rows[0].cells[ci].text))
    for ri, r in enumerate(rows):
        for ci, v in enumerate(r):
            if ci >= len(t.rows[ri + 1].cells):
                continue
            got = t.rows[ri + 1].cells[ci].text
            if norm(got) != norm(v):
                mismatch.append((idx, ri + 1, ci, v, got))

code_paras = 0
for p in doc.paragraphs:
    ppr = p._p.find(qn("w:pPr"))
    if ppr is not None:
        shd = ppr.find(qn("w:shd"))
        if shd is not None and (shd.get(qn("w:fill")) or "").upper() == "F2F3F5":
            code_paras += 1

list_items = sum(1 for p in doc.paragraphs if p.style.name.startswith("List Bullet"))

missing, checked = [], 0
for b in blocks:
    if b[0] in ("h", "p"):
        cand = [b[-1]]
    elif b[0] == "li":
        cand = [b[2]]
    elif b[0] == "code":
        cand = [ln for ln in b[1] if ln.strip()]
    elif b[0] == "table":
        cand = b[1] + [c for r in b[2] for c in r]
    elif b[0] == "quote":
        cand = b[1]
    else:
        cand = []
    for c in cand:
        key = norm(c)
        if not key:
            continue
        checked += 1
        if key in docx_all:
            continue
        missing.append(c)

summary = {
    "md": CFG[0],
    "docx": CFG[1],
    "md_headings": {"H1": md_h.get(1, 0), "H2": md_h.get(2, 0), "H3": md_h.get(3, 0),
                    "total": sum(md_h.values())},
    "docx_headings": style_counts,
    "md_tables": len(md_tables),
    "docx_tables": len(doc.tables),
    "table_shape_match": shape_ok,
    "table_cell_mismatches": mismatch[:6],
    "table_cell_mismatch_count": len(mismatch),
    "md_code_blocks": len([b for b in blocks if b[0] == "code"]),
    "docx_code_blocks": code_paras,
    "md_list_items": len([b for b in blocks if b[0] == "li"]),
    "docx_list_items": list_items,
    "text_chunks_checked": checked,
    "missing_count": len(missing),
    "missing_chunks": missing[:6],
    "size_bytes": os.path.getsize(OUT),
}
print(json.dumps(summary, ensure_ascii=False, indent=1))
