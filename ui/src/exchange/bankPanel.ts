/**
 * 银行独立面板与入口按钮之间的轻量状态通道（与 exchangePanel 同一套，
 * 实现已收敛到 `shared/panelStore`）。
 * 注意：银行窗口**不新增挂载点**（append 每挂载点单槽，二次会覆盖交易所面板）。
 */

import { createPanelStore } from "shared/panelStore";

export const bankPanel = createPanelStore();
