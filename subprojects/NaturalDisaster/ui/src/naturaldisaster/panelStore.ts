/**
 * 入口按钮与面板宿主之间的轻量状态通道（实现已收敛到 `shared/panelStore`）。
 *
 * 为什么拆成两个挂载点：
 * 本机 cohtml 里 `position: fixed` 不会相对视口定位，组件实际渲染在它的宿主容器里。
 * 入口按钮挂在 GameTopRight（顶部信息条），该容器很窄且会裁切内容；
 * 面板若跟着挂在那里就会被裁掉，表现为"点了按钮但看不到界面"。
 * 因此按钮留在顶部，面板单独挂到全屏根节点，两者通过这里联动。
 */

import { createPanelStore } from "shared/panelStore";

export const disasterPanel = createPanelStore();

/** 面板内的当前标签页（跨挂载点共享，入口按钮点击后回到上次的页）。 */
export type TabId = "kinds" | "random" | "settings" | "records";

let s_Tab: TabId = "kinds";
const s_TabListeners = new Set<(tab: TabId) => void>();

export const disasterTabs = {
  current: () => s_Tab,
  set: (tab: TabId) => {
    if (s_Tab === tab) {
      return;
    }
    s_Tab = tab;
    s_TabListeners.forEach((listener) => listener(tab));
  },
  subscribe: (listener: (tab: TabId) => void) => {
    s_TabListeners.add(listener);
    return () => {
      s_TabListeners.delete(listener);
    };
  },
};
