/**
 * 入口按钮与面板宿主之间的轻量状态通道（实现已收敛到 `shared/panelStore`）。
 *
 * 为什么要拆成两个挂载点：
 * 本机 cohtml 下 position:fixed 不会相对视口定位，组件实际是渲染在它的宿主容器里的。
 * 入口按钮挂在 GameTopRight（顶部信息条），该容器很窄且会裁切内容；
 * 面板若跟着挂在那里就会被裁掉，表现为“点了按钮但看不到下单界面”。
 * 因此按钮留在右上角，面板单独挂到全屏根节点 Game，两者通过这里联动。
 */

import { createPanelStore } from "shared/panelStore";

export const exchangePanel = createPanelStore();
