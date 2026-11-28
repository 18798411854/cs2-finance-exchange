import * as React from "react";

/**
 * `cs2/ui` 的离线替身：`Panel`（带 header 槽）与 `Scrollable`。
 *
 * 真实实现里 `Panel` 是「主题 div + 标题栏槽 + children」，
 * `Scrollable` 是「overflow 由 vertical/horizontal 决定的 div」。
 * 项目的布局全在调用方传入的 className（styles.css）里，因此这里渲染成
 * 等价的 div 即可得到与游戏一致的布局盒。
 */
export const Panel = (props: any): React.ReactElement => {
  const { children, className, onClose, theme, header, ...rest } = props;
  void onClose;
  void theme;
  return React.createElement(
    "div",
    { ...rest, className },
    header ? React.createElement("div", { className: "cs2-panel-header" }, header) : null,
    children,
  );
};

export const Scrollable = (props: any): React.ReactElement => {
  const { children, className, vertical, horizontal, ...rest } = props;
  // 只设 overflow-y：横向交给项目自己的 CSS（.scroll）。真实 cs2/ui 的 Scrollable
  // 也只接管它声明的那一个轴，因此这样量出来的结果与游戏一致。
  return React.createElement(
    "div",
    {
      ...rest,
      className,
      style: { overflowY: vertical === false ? "hidden" : "auto" },
    },
    children,
  );
};

export default Panel;
