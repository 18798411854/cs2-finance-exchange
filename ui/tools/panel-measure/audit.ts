/**
 * 通用「文字重合 / 挤压 / 排版不合理」检测器（四个模组 UI 共用一份）。
 *
 * 只做测量与分类，不修任何东西。由各工程的 tools\panel-measure\entry.tsx 调用。
 *
 * 判定规则（与任务书的四条一一对应）：
 *   clipText         ① 宽/高溢出且 overflow 是 hidden/clip ⇒ 内容真的被裁掉
 *   spillText        ① 宽溢出但 overflow: visible ⇒ 内容画到盒子外面（会压住邻居）
 *   overlap          ② 两个**普通流**兄弟元素的矩形相交 ⇒ 重叠
 *   verticalText     ③ 含空格的值在窄盒子里逐 token 竖排（≥3 行且每行 ≤4 字）
 *   overflowViewport ④ 元素 bottom 越过面板，且中间没有可滚动祖先 ⇒ 溢出被裁
 *
 * 信息项（不计入违规，必须如实单列）：
 *   ellipsis         带 text-overflow: ellipsis 的截断（资产名等，设计上就是省略号）
 *   zeroWidth        宽 0 / 高 0 的可见文本盒（塌成 0 宽的容器）
 *
 * 有意排除（否则会淹没真问题）：
 *   · SVG 内部节点（polygon / polyline / text 的 paint box 天然溢出，且不是 flex 排版）；
 *   · `#result` 自身（测量输出容器）；
 *   · 面板的**祖先**（overlay / body 本来就比面板大）；
 *   · `.offsetViewport`（自绘滚动条的裁剪窗口：overflow:hidden 是设计，
 *     由调用方的 assertCustomScroll 单独校验"内容高 ⇒ 必须有滚动条"）；
 *   · 绝对/固定定位与带 transform 的装饰件不参与兄弟相交判断（滚动条滑块、进度填充等）。
 */

export type ViolationKind =
  | "clipText"
  | "spillText"
  | "overlap"
  | "verticalText"
  | "overflowViewport"
  | "ellipsis"
  | "zeroWidth";

export interface Violation {
  kind: ViolationKind;
  tier: string;
  scenario: string;
  /** 形如 div.panel_o4s > div.body_xyz > span.qtyCell_ab1（用真实 CSS Module 哈希） */
  path: string;
  text: string;
  detail: string;
  /** 聚合键：同 kind + 同 class 视为同一条问题。 */
  key: string;
}

export interface AuditOptions {
  tier: string;
  scenario: string;
  panel?: HTMLElement | null;
  viewportWidth?: number;
  viewportHeight?: number;
  /**
   * 跳过"页面被撑宽"这一条。
   * 用于**嵌套 stage** 式测量（NaturalDisaster 的 harness 把面板挂在一个固定尺寸的
   * div 里模拟视口）：此时真实窗口比 stage 大，documentElement.scrollWidth 与 stage
   * 不可比，否则会报假阳性。
   */
  skipPageWidth?: boolean;
}

/** 自绘滚动条的裁剪窗口：overflow:hidden 是设计而非缺陷。 */
const CUSTOM_SCROLL_VIEWPORT = "offsetViewport";

const SHORT_TEXT = 44;

const clip = (value: string, max = SHORT_TEXT): string => {
  const text = (value || "").replace(/\s+/g, " ").trim();
  return text.length > max ? text.slice(0, max) + "\u2026" : text;
};

const classList = (element: Element): string[] =>
  (element.getAttribute("class") || "").trim().split(/\s+/).filter(Boolean);

const classOf = (element: Element): string => classList(element)[0] || "";

export const pathOf = (element: Element | null, levels = 4): string => {
  const parts: string[] = [];
  let current: Element | null = element;
  let guard = 0;
  while (current && guard < levels) {
    if (current.tagName === "BODY" || current.tagName === "HTML") {
      break;
    }
    parts.unshift(current.tagName.toLowerCase() + (classOf(current) ? "." + classOf(current) : ""));
    current = current.parentElement;
    guard += 1;
  }
  return parts.join(" > ");
};

const ownText = (element: Element): string =>
  (element.textContent || "").replace(/\s+/g, " ").trim();

const isSvg = (element: Element): boolean =>
  element.namespaceURI === "http://www.w3.org/2000/svg";

const isVisible = (style: CSSStyleDeclaration, rect: DOMRect): boolean => {
  if (style.display === "none" || style.visibility === "hidden") {
    return false;
  }
  return rect.width > 0.5 && rect.height > 0.5;
};

/**
 * 元素在纵向是否**可达**（内容超出可视高度时能滚到）。
 *
 * 两种可达方式：
 *   1. 普通可滚动祖先（overflow-y: auto / scroll）；
 *   2. 自绘滚动条契约 `.offsetViewport`：它在 CSS 上是 overflow:hidden（视觉裁剪），
 *      内容靠 transform 位移 + 自绘滚动条浏览 —— 由各 harness 的
 *      assertCustomScroll 单独断言"内容高 ⇒ 必须有滚动条"，
 *      因此这里不能把它当成"内容被裁掉"。
 */
const scrollableInY = (element: Element | null, stopAt: Element | null): boolean => {
  let current: Element | null = element ? element.parentElement : null;
  let guard = 0;
  while (current && guard < 40) {
    const style = window.getComputedStyle(current);
    if (style.overflowY === "auto" || style.overflowY === "scroll") {
      return true;
    }
    if (classList(current).some((name) => name.indexOf(CUSTOM_SCROLL_VIEWPORT) === 0)) {
      return true;
    }
    if (current === stopAt) {
      return false;
    }
    current = current.parentElement;
    guard += 1;
  }
  return false;
};

/** 找出把盒子撑宽的最宽子节点（"到底是哪一层超标"的唯一可靠线索）。 */
const widestChild = (element: Element): string => {
  let worst = "";
  let worstWidth = 0;
  for (const child of Array.from(element.children)) {
    let width = 0;
    try {
      width = (child as HTMLElement).scrollWidth || child.getBoundingClientRect().width;
    } catch {
      width = child.getBoundingClientRect().width;
    }
    if (width > worstWidth) {
      worstWidth = width;
      worst =
        (classOf(child) || child.tagName.toLowerCase()) +
        "=" +
        Math.round(child.getBoundingClientRect().width) +
        "/" +
        Math.round(width);
    }
  }
  return worst ? " | widestChild=" + worst : "";
};

const allElements = (root: Element): Element[] => {
  const out: Element[] = [];
  const walk = (element: Element) => {
    out.push(element);
    for (let i = 0; i < element.children.length; i++) {
      walk(element.children[i]);
    }
  };
  walk(root);
  return out;
};

export const audit = (root: HTMLElement, options: AuditOptions): Violation[] => {
  const tier = options.tier;
  const scenario = options.scenario;
  const panel = options.panel || root;
  const viewportWidth = options.viewportWidth || window.innerWidth;
  const viewportHeight = options.viewportHeight || window.innerHeight;
  const panelRect = panel.getBoundingClientRect();
  const found: Violation[] = [];

  const push = (kind: ViolationKind, element: Element, detail: string, text?: string) => {
    const cls = classOf(element) || element.tagName.toLowerCase();
    // 父链宽度：判断"到底是哪一层把可用宽度吃掉了"的唯一可靠线索。
    let chain = "";
    let parent: Element | null = element.parentElement;
    let depth = 0;
    while (parent && depth < 3) {
      const parentRect = parent.getBoundingClientRect();
      chain +=
        " < " + (classOf(parent) || parent.tagName.toLowerCase()) + "=" + Math.round(parentRect.width);
      parent = parent.parentElement;
      depth += 1;
    }
    found.push({
      kind,
      tier,
      scenario,
      path: pathOf(element),
      text: clip(text === undefined ? ownText(element) : text),
      detail: detail + chain,
      key: kind + "|" + cls,
    });
  };

  // ---------- 0. 页面级护栏：内容把 body 撑宽 ⇒ 面板被推出屏幕 ----------
  if (!options.skipPageWidth) {
    const pageWidth = Math.max(
      document.documentElement.scrollWidth,
      document.body ? document.body.scrollWidth : 0,
    );
    if (pageWidth > viewportWidth + 1) {
      push(
        "overflowViewport",
        document.body,
        "body scrollWidth=" + pageWidth + " > viewport=" + viewportWidth,
        "页面被撑宽",
      );
    }
  }

  // ---------- 1. 面板自身是否超出视口 ----------
  if (panelRect.right > viewportWidth + 1 || panelRect.bottom > viewportHeight + 1) {
    push(
      "overflowViewport",
      panel,
      "panel=" +
        Math.round(panelRect.width) +
        "x" +
        Math.round(panelRect.height) +
        " right/bottom=" +
        Math.round(panelRect.right) +
        "/" +
        Math.round(panelRect.bottom) +
        " viewport=" +
        viewportWidth +
        "x" +
        viewportHeight,
      "面板超出视口",
    );
  }

  for (const element of allElements(root)) {
    if (isSvg(element)) {
      continue;
    }
    if (element.id === "result" || (element.closest && element.closest("#result"))) {
      continue;
    }
    // 面板的祖先（overlay / body）本来就比面板大，不算「内容溢出面板」
    if (element !== panel && element.contains(panel)) {
      continue;
    }

    const style = window.getComputedStyle(element);
    const rect = element.getBoundingClientRect();
    if (!isVisible(style, rect)) {
      continue;
    }
    const text = ownText(element);
    const isCustomScrollViewport = classList(element).some(
      (name) => name.indexOf(CUSTOM_SCROLL_VIEWPORT) === 0,
    );

    // ---------- ① 宽度溢出 ----------
    if (element.scrollWidth > element.clientWidth + 1 && element.clientWidth > 0) {
      const overflowX = style.overflowX;
      if (overflowX === "hidden" || overflowX === "clip") {
        if (style.textOverflow === "ellipsis") {
          push(
            "ellipsis",
            element,
            "scrollW=" + element.scrollWidth + " clientW=" + element.clientWidth,
            text,
          );
        } else {
          push(
            "clipText",
            element,
            "scrollW=" +
              element.scrollWidth +
              " clientW=" +
              element.clientWidth +
              " overflowX=" +
              overflowX +
              widestChild(element),
            text,
          );
        }
      } else if (overflowX === "visible") {
        // overflow:visible 不裁，但内容画到盒外会压住邻居 ⇒ 同样是排版问题。
        // 无文字的盒子（自绘滚动条轨道、进度条这类只有绝对定位装饰件的容器）不算：
        // 它们的 scrollWidth 来自 position:absolute 的滑块，不会压住任何文字。
        if (text.length > 0) {
          push(
            "spillText",
            element,
            "scrollW=" +
              element.scrollWidth +
              " clientW=" +
              element.clientWidth +
              " overflowX=visible" +
              widestChild(element),
            text,
          );
        }
      }
    }

    // ---------- ① 高度溢出（只在真裁切时算违规） ----------
    if (
      !isCustomScrollViewport &&
      element.scrollHeight > element.clientHeight + 1 &&
      element.clientHeight > 0 &&
      (style.overflowY === "hidden" || style.overflowY === "clip") &&
      text.length > 0
    ) {
      push(
        "clipText",
        element,
        "scrollH=" +
          element.scrollHeight +
          " clientH=" +
          element.clientHeight +
          " overflowY=" +
          style.overflowY,
        text,
      );
    }

    // ---------- ③ 逐 token 竖排 ----------
    if (element.children.length === 0 && text.length > 0 && style.whiteSpace !== "nowrap") {
      const lineHeight = parseFloat(style.lineHeight);
      const fontSize = parseFloat(style.fontSize) || 16;
      const lh = Number.isFinite(lineHeight) && lineHeight > 0 ? lineHeight : fontSize * 1.2;
      const lines = Math.round(rect.height / lh);
      const tokens = text.split(/\s+/).filter((piece) => piece.length > 0);
      if (lines >= 3 && tokens.length >= 3) {
        const charsPerLine = text.length / lines;
        // 逐字/逐词竖排 = 每行只有 1–4 个字；5–6 字/行属于正常换行，不算缺陷。
        if (charsPerLine <= 4) {
          push(
            "verticalText",
            element,
            "lines=" +
              lines +
              " tokens=" +
              tokens.length +
              " charsPerLine=" +
              charsPerLine.toFixed(2) +
              " w=" +
              Math.round(rect.width),
            text,
          );
        }
      }
    }

    // ---------- 塌成 0 宽 ----------
    if (text.length > 0 && rect.width < 4 && rect.height > 4) {
      push("zeroWidth", element, "w=" + rect.width.toFixed(1) + " h=" + rect.height.toFixed(1), text);
    }

    // ---------- ④ 超出面板且无滚动祖先 ----------
    if (rect.bottom > panelRect.bottom + 1 && !scrollableInY(element, panel)) {
      if (rect.top < panelRect.bottom) {
        push(
          "overflowViewport",
          element,
          "bottom=" + Math.round(rect.bottom) + " panelBottom=" + Math.round(panelRect.bottom),
          text,
        );
      }
    }

    // ---------- ② 普通流兄弟相交 ⇒ 重叠 ----------
    const children = Array.from(element.children) as HTMLElement[];
    if (children.length > 1 && children.length <= 24) {
      const boxes: { element: HTMLElement; rect: DOMRect }[] = [];
      for (const child of children) {
        if (isSvg(child)) {
          continue;
        }
        const childStyle = window.getComputedStyle(child);
        const childRect = child.getBoundingClientRect();
        if (!isVisible(childStyle, childRect)) {
          continue;
        }
        const position = childStyle.position;
        if (position !== "static" && position !== "relative") {
          continue;
        }
        if (childStyle.transform && childStyle.transform !== "none") {
          continue;
        }
        if (childRect.width < 3 || childRect.height < 3) {
          continue;
        }
        boxes.push({ element: child, rect: childRect });
      }
      for (let i = 0; i < boxes.length; i++) {
        for (let j = i + 1; j < boxes.length; j++) {
          const a = boxes[i];
          const b = boxes[j];
          const overlapX = Math.min(a.rect.right, b.rect.right) - Math.max(a.rect.left, b.rect.left);
          const overlapY = Math.min(a.rect.bottom, b.rect.bottom) - Math.max(a.rect.top, b.rect.top);
          if (overlapX > 1 && overlapY > 1 && overlapX * overlapY > 4) {
            push(
              "overlap",
              a.element,
              "with " +
                pathOf(b.element, 2) +
                " overlap=" +
                Math.round(overlapX) +
                "x" +
                Math.round(overlapY) +
                " (" +
                Math.round(overlapX * overlapY) +
                "px2)",
              ownText(a.element) || ownText(b.element),
            );
          }
        }
      }
    }
  }

  return found;
};
