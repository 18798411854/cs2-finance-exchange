/**
 * 入口按钮与面板宿主之间的轻量状态通道（**四个模组 UI 共用**）。
 *
 * 为什么要拆成两个挂载点：
 * 本机 cohtml 下 `position: fixed` 不会相对视口定位，组件实际是渲染在它的宿主容器里的。
 * 入口按钮挂在 `GameTopRight`（顶部信息条），该容器很窄且会裁切内容；
 * 面板若跟着挂在那里就会被裁掉，表现为“点了按钮但看不到界面”。
 * 因此按钮留在顶部入口，面板单独挂到全屏根节点 `Game`，两者通过这里联动。
 *
 * 合并背景（v0.4.x UI 收敛）：
 * 主模组 `exchangePanel` / `bankPanel`、监管 `extensionPanel`、灾害 `disasterPanel`
 * 之前是**四份逐字相同的实现**（都是 module 级 `let + Set<Listener>`），
 * 现在统一收敛到本工厂；**每个面板仍然是各自独立的实例与独立的开关状态**（行为不变）。
 */

export type PanelListener = (open: boolean) => void;

export interface PanelStore {
  isOpen(): boolean;
  open(): void;
  close(): void;
  toggle(): void;
  /** 订阅开关变化；返回退订函数（可直接作为 `useEffect` 的清理函数）。 */
  subscribe(listener: PanelListener): () => void;
}

/**
 * 创建一个面板开关 store。
 *
 * 语义与原实现完全一致：
 * - 状态**不随快照变化**，纯 UI 侧（关面板再开仍在，重启游戏复位）；
 * - 值未变化时不通知订阅者（避免无意义的重渲染）；
 * - 订阅用 `Set`，同一个 listener 重复订阅只会保留一份。
 */
export const createPanelStore = (): PanelStore => {
  let isOpen = false;
  const listeners = new Set<PanelListener>();

  const setOpen = (next: boolean): void => {
    if (isOpen === next) {
      return;
    }

    isOpen = next;
    listeners.forEach((listener) => listener(next));
  };

  return {
    isOpen: () => isOpen,
    open: () => setOpen(true),
    close: () => setOpen(false),
    toggle: () => setOpen(!isOpen),
    subscribe: (listener: PanelListener) => {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
  };
};
