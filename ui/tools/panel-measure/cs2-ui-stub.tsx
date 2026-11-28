import * as React from "react";

/**
 * `cs2/ui` 的 `Panel` 替身。
 *
 * 真实 `Panel` 就是一个带主题的 div 容器（`PanelProps extends HTMLAttributes<HTMLDivElement>`），
 * 布局完全由调用方传入的 className（本项目的 styles.css）决定。
 * 因此这里渲染成 `<div className=...>{children}</div>` 即可得到与游戏一致的布局盒。
 */
export const Panel = (props: any): React.ReactElement => {
  const { children, className, onClose, theme, ...rest } = props;
  void onClose;
  void theme;
  return React.createElement("div", { ...rest, className }, children);
};

export default Panel;
