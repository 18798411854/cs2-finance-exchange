# -*- coding: utf-8 -*-
"""从 LibreOffice 导出的 PDF 书签里读出「标题 → 页码」表（供目录点线页码用）。

用法: python toc-from-pdf-v060.py <pdf> <key>   # v0.6.0 发布线使用
输出: docs/qa/toc-pages-<key>.json

为什么这样做：python-docx 不会分页，LibreOffice 也不会回填目录域；
但 Writer 导出 PDF 时会把 Heading 1/2 写成书签（/Outlines），
书签的 /Dest 指向页面对象 ⇒ 从页面树里换算出 1-based 页码即可。
"""
import io
import json
import os
import re
import sys

DOCS = r"C:\Users\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\docs"


def load(pdf_path):
    raw = io.open(pdf_path, "rb").read()
    return raw.decode("latin-1")


def objects(text):
    """(对象号 → 对象体) —— 只处理未压缩的普通对象（LibreOffice 默认如此）。"""
    table = {}
    for m in re.finditer(r"(?m)^(\d+)\s+(\d+)\s+obj\b", text):
        num = int(m.group(1))
        end = text.find("endobj", m.end())
        if end < 0:
            continue
        table[num] = text[m.end():end]
    return table


def ref(dict_text, key):
    m = re.search(r"/" + key + r"\s+(\d+)\s+\d+\s+R", dict_text)
    return int(m.group(1)) if m else None


def collect_pages(objs):
    """按 /Pages 树的顺序返回页面对象号列表。"""
    catalog = None
    for num, body in objs.items():
        if re.search(r"/Type\s*/Catalog", body):
            catalog = body
            break
    if catalog is None:
        return []
    root = ref(catalog, "Pages")
    if root is None:
        return []

    pages = []

    def walk(num, depth=0):
        if depth > 30 or num not in objs:
            return
        body = objs[num]
        kids = re.search(r"/Kids\s*\[([^\]]*)\]", body)
        if kids:
            for km in re.finditer(r"(\d+)\s+\d+\s+R", kids.group(1)):
                walk(int(km.group(1)), depth + 1)
            return
        if re.search(r"/Type\s*/Page\b", body):
            pages.append(num)

    walk(root)
    return pages


def decode_hex_title(hexstr):
    try:
        data = bytes.fromhex(hexstr.strip())
    except ValueError:
        return ""
    if data[:2] == b"\xfe\xff":
        data = data[2:]
    try:
        return data.decode("utf-16-be").strip()
    except UnicodeDecodeError:
        return ""


def outline_items(objs, page_index):
    """遍历 /Outlines 链表（含子层），返回 [(标题, 页码)]。"""
    outlines = None
    for num, body in objs.items():
        if re.search(r"/Type\s*/Outlines", body):
            outlines = (num, body)
            break
    if outlines is None:
        # LibreOffice 的 /Outlines 根对象往往不带 /Type，只能从 Catalog 里取引用
        for num, body in objs.items():
            if re.search(r"/Type\s*/Catalog", body):
                root = ref(body, "Outlines")
                if root is not None and root in objs:
                    outlines = (root, objs[root])
                break
    if outlines is None:
        return []

    first = ref(outlines[1], "First")
    items = []

    def visit(num, depth=0):
        seen = set()
        while num is not None and num in objs and num not in seen and depth < 4:
            seen.add(num)
            body = objs[num]
            tm = re.search(r"/Title\s*<([0-9A-Fa-f\s]+)>", body)
            title = decode_hex_title(tm.group(1)) if tm else ""
            if not title:
                tm2 = re.search(r"/Title\s*\(([^)]*)\)", body)
                title = tm2.group(1) if tm2 else ""
            dest = None
            dm = re.search(r"/Dest\s*\[\s*(\d+)\s+\d+\s+R", body)
            if dm:
                dest = int(dm.group(1))
            else:
                am = re.search(r"/A\s*<<[^>]*?/D\s*\[\s*(\d+)\s+\d+\s+R", body)
                if am:
                    dest = int(am.group(1))
            if title and dest is not None and dest in page_index:
                items.append((re.sub(r"\s+", "", title), page_index[dest]))
            child = ref(body, "First")
            if child is not None:
                visit(child, depth + 1)
            num = ref(body, "Next")

    visit(first)
    return items


def main():
    pdf_path, key = sys.argv[1], sys.argv[2]
    text = load(pdf_path)
    objs = objects(text)
    pages = collect_pages(objs)
    page_index = {num: i + 1 for i, num in enumerate(pages)}
    items = outline_items(objs, page_index)
    print("objects=%d pages=%d outline=%d" % (len(objs), len(pages), len(items)))
    for title, page in items:
        print("  %2d  %s" % (page, title))

    out = {t: p for t, p in items}
    path = os.path.join(DOCS, "qa", "toc-pages-%s.json" % key)
    io.open(path, "w", encoding="utf-8").write(
        json.dumps(out, ensure_ascii=False, indent=1))
    print("WROTE", path)


if __name__ == "__main__":
    main()
