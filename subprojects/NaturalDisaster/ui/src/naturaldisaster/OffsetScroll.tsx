import { ReactNode, useEffect, useRef, useState } from "react";

import styles from "naturaldisaster/styles.css";

/**
 * 自绘滚动区（**照抄主模组 `ui\src\exchange\ExchangeApp.tsx` 的 `OffsetScroll`**，
 * 只改了样式类名与配色；交互逻辑逐字一致，避免两套实现各自踩坑）。
 *
 * 为什么必须是这一套（cohtml 的三个坑，主模组实测）：
 *  1. `-webkit-scrollbar` / `scrollbar-width` / `scrollbar-color` 在本框架一律无效
 *     ⇒ 轨道与滑块**完全自绘**（`.scrollBar` / `.scrollTrack` / `.scrollThumb` / `.scrollArrow`）；
 *  2. `overflow: hidden` 只做视觉裁剪、**不参与布局**（flex 的 max-content 仍会撑宽祖先）
 *     ⇒ 可视窗口高度用「显式 height = min(内容高度, 上限)」锁死，
 *        内容位移用 `transform: translateY(-offset)`（transform 不影响布局尺寸），
 *        **不依赖 scrollTop**，因此内容不可能撑高/撑宽面板；
 *  3. 滚动条是可视窗口的**兄弟节点**（不是覆盖层）⇒ 拖动滑块时指针根本不在行上，
 *     所以滚动与「点击灾害行的触发按钮」天然互不干扰（这是"拖动期间不触发行点击"的结构性保证）。
 *
 * 交互路径（按可靠性排序）：
 *  主路径 = 拖动滑块 / 点击轨道（轨道 onMouseDown 立即按指针比例定位 →
 *           window mousemove 持续跟随 → 轨道 onMouseMove 作为 cohtml 不派发
 *           window 事件时的兜底）；
 *  次路径 = ▲ / ▼ 按钮（点击翻一页）；
 *  附加   = onWheel（只有引擎真的派发 wheel 才生效，不作为唯一交互，也不调用 preventDefault）。
 */

/** 滑块最小高度占比：内容极多时也保证滑块能抓住。 */
const SCROLL_MIN_THUMB_RATIO = 0.08;

/** 箭头翻页步长：按可视高度取一页。 */
const PAGE_SCROLL_STEP = 0.8;

const clampNumber = (value: number, minimum: number, maximum: number) => {
  if (!Number.isFinite(value)) {
    return minimum;
  }
  return Math.max(minimum, Math.min(maximum, value));
};

/** 滚动几何（全部由「内容高度 / 高度上限 / 当前偏移」推导，纯函数，便于离线断言）。 */
export interface ScrollGeometry {
  /** 内容总高（px）。 */
  content: number;
  /** 可视窗口高（px）= min(内容, 上限)；内容为 0（尚未测量）时也是 0。 */
  view: number;
  /** 最大偏移 = max(0, 内容 − 可视窗口)。 */
  maxOffset: number;
  /** 是否需要滚动（内容明显超出）。 */
  scrollable: boolean;
  /** **已夹回边界**的偏移（0 ~ maxOffset）：内容变短后不可能留出空白。 */
  offset: number;
  /** 滑块高度占轨道的比例（含最小高度保护）。 */
  thumbRatio: number;
  /** 滑块顶部占轨道的比例；与 thumbRatio 配套，滑块贴底时 top+height 恰好 100%。 */
  thumbTopRatio: number;
}

export const buildScrollGeometry = (
  content: number,
  maxHeight: number,
  offset: number,
): ScrollGeometry => {
  const safeContent = Number.isFinite(content) && content > 0 ? content : 0;
  const limit = Number.isFinite(maxHeight) && maxHeight > 0 ? maxHeight : 0;
  const view = limit > 0 ? Math.min(safeContent, limit) : safeContent;
  const maxOffset = Math.max(0, safeContent - view);
  const safeOffset = clampNumber(offset, 0, maxOffset);
  const thumbRatio =
    safeContent > 0 ? clampNumber(view / safeContent, SCROLL_MIN_THUMB_RATIO, 1) : 1;
  const thumbTopRatio = maxOffset > 0 ? (safeOffset / maxOffset) * (1 - thumbRatio) : 0;

  return {
    content: safeContent,
    view,
    maxOffset,
    scrollable: maxOffset > 4,
    offset: safeOffset,
    thumbRatio,
    thumbTopRatio,
  };
};

interface OffsetScrollProps {
  children?: ReactNode;
  /** 可视高度上限（px）。低于它时不滚动、高度 = 内容高度。 */
  maxHeight: number;
  /** 外部 ref：把「可视窗口」元素挂出去，供几何诊断 / 断言读取真实高度。 */
  viewportRef?: { current: any };
  /** 外部 ref：把「被偏移的内容列」挂出去，供断言读取 transform 偏移。 */
  contentRef?: { current: any };
}

export const OffsetScroll = ({
  children,
  maxHeight,
  viewportRef,
  contentRef,
}: OffsetScrollProps) => {
  const hostRef = useRef<any>(null);
  const innerRef = useRef<any>(null);
  const trackRef = useRef<any>(null);
  const [contentHeight, setContentHeight] = useState(0);
  const [offset, setOffset] = useState(0);
  const [dragging, setDragging] = useState(false);

  const geometry = buildScrollGeometry(contentHeight, maxHeight, offset);

  const attachViewport = (element: any) => {
    hostRef.current = element;
    if (viewportRef) {
      viewportRef.current = element;
    }
  };

  const attachContent = (element: any) => {
    innerRef.current = element;
    if (contentRef) {
      contentRef.current = element;
    }
  };

  // 内容高度轮询：cohtml 不保证派发 resize/scroll 事件，每 300ms 读一次兜底。
  // 切页签由父组件的 key={tab} 强制重挂 ⇒ 立刻重新量一次新内容高度。
  useEffect(() => {
    let cancelled = false;
    let tries = 0;
    let timer: any = null;

    const read = () => {
      const host: any = hostRef.current;
      // 兜底：万一引擎把 overflow:hidden 当成可编程滚动容器挪走了内容，这里按回 0，
      // 可视段完全由 transform 偏移决定。
      if (host && host.scrollTop) {
        host.scrollTop = 0;
      }
      const content: any = innerRef.current;
      if (!content) {
        return;
      }
      const next = content.offsetHeight || content.scrollHeight || 0;
      setContentHeight((current) => (current === next ? current : next));
    };

    const attach = () => {
      if (cancelled) {
        return;
      }
      if (!innerRef.current) {
        tries += 1;
        if (tries < 40) {
          timer = setTimeout(attach, 50);
        }
        return;
      }
      read();
      timer = setInterval(read, 300);
    };

    attach();
    return () => {
      cancelled = true;
      if (timer) {
        clearTimeout(timer);
        clearInterval(timer);
      }
    };
    // maxHeight 变化时要重挂：否则从高页签切到矮页签时不会重算。
  }, [maxHeight]);

  // 内容变短 / 上限变化后，把 state 里的偏移也夹回边界（渲染期已用 geometry.offset 兜底）
  useEffect(() => {
    setOffset((current) => (current === geometry.offset ? current : geometry.offset));
  }, [geometry.offset]);

  const stopDrag = () => setDragging(false);

  /** 指针位置 → 偏移：滑块中心对齐指针，轨道两端恰好对应 0 / 最大偏移（不会拖出界）。 */
  const pickByPointer = (clientY: number) => {
    const track: any = trackRef.current;
    if (!track || typeof track.getBoundingClientRect !== "function") {
      return;
    }
    const rect = track.getBoundingClientRect();
    if (!rect || !rect.height) {
      return;
    }
    const ratio = clampNumber((clientY - rect.top) / rect.height, 0, 1);
    const travel = 1 - geometry.thumbRatio;
    const next =
      travel > 0 ? ((ratio - geometry.thumbRatio / 2) / travel) * geometry.maxOffset : 0;
    setOffset(clampNumber(next, 0, geometry.maxOffset));
  };

  useEffect(() => {
    if (!dragging) {
      return;
    }
    const onMove = (event: any) => {
      if (event && Number.isFinite(event.clientY)) {
        pickByPointer(event.clientY);
      }
    };
    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", stopDrag);
    return () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", stopDrag);
    };
  }, [dragging, geometry.thumbRatio, geometry.maxOffset]);

  const scrollByPixels = (delta: number) => {
    setOffset(clampNumber(geometry.offset + delta, 0, geometry.maxOffset));
  };

  /** 箭头翻页步长：按可视高度取一页，最小 38px（一行）。 */
  const page = Math.max(38, Math.round((geometry.view || 360) * PAGE_SCROLL_STEP));

  return (
    <div className={styles.offsetHost} data-nd="offsetHost">
      <div className={styles.offsetRow} data-nd="offsetRow">
        <div
          className={styles.offsetViewport}
          data-nd="viewport"
          ref={attachViewport}
          style={
            geometry.content > 0
              ? { maxHeight: `${maxHeight}px`, height: `${geometry.view}px` }
              : { maxHeight: `${maxHeight}px` }
          }
          onWheel={(event) => {
            // 附加路径：引擎不派发 wheel 时这里静默无事，拖动滑块仍是唯一必需的主路径。
            const delta = event ? event.deltaY : 0;
            if (Number.isFinite(delta) && delta !== 0) {
              scrollByPixels(delta);
            }
          }}
        >
          <div
            className={styles.offsetContent}
            data-nd="content"
            ref={attachContent}
            style={{ transform: `translateY(${-geometry.offset}px)` }}
          >
            {children}
          </div>
        </div>

        {geometry.scrollable && (
          <div className={styles.scrollBar} data-nd="scrollbar">
            <button
              className={styles.scrollArrow}
              onClick={() => scrollByPixels(-page)}
              title="向上滚动"
            >
              ▲
            </button>
            <div
              className={styles.scrollTrack}
              data-nd="track"
              ref={trackRef}
              onMouseDown={(event) => {
                setDragging(true);
                pickByPointer(event.clientY);
              }}
              onMouseMove={(event) => {
                if (dragging) {
                  pickByPointer(event.clientY);
                }
              }}
              onMouseUp={stopDrag}
              onMouseLeave={stopDrag}
            >
              <span
                className={styles.scrollThumb}
                data-nd="thumb"
                style={{
                  height: `${geometry.thumbRatio * 100}%`,
                  top: `${geometry.thumbTopRatio * 100}%`,
                }}
              />
            </div>
            <button
              className={styles.scrollArrow}
              onClick={() => scrollByPixels(page)}
              title="向下滚动"
            >
              ▼
            </button>
          </div>
        )}
      </div>
    </div>
  );
};
