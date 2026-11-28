/**
 * 面板错误边界（**四个模组 UI 共用一份**）。
 *
 * 为什么必须有它：cohtml 里客户端渲染异常会让**整个组件子树**静默消失，
 * 没有边界时 React 会卸载整棵 UI 树，游戏内表现为“界面全部消失、无法继续游戏”。
 * 有了边界，最坏情况只是这个面板（或这个页签）不显示，游戏本体不受影响。
 *
 * 为什么必须把堆栈写进日志：边界本身只能显示消息，而 cohtml 的报错不带可用位置信息
 * （实测只给 "While executing JS :15:23" 这种无效坐标），所以必须主动记录
 * `error.stack` 与 `info.componentStack`，否则游戏内排查只能靠猜。
 *
 * 收敛背景（v0.4.x UI 合并 T1）：主模组 / 市民金融 / 监管 / 灾害**各有一份**
 * 几乎相同的实现（状态机 + 日志 + 失败渲染），现在统一到这里：
 * - 状态机与日志 = 本文件；
 * - 失败时的**视觉**由调用方通过 `fallback` 传入（各面板的样式类不同，保持原样）。
 */

import React from "react";

export interface ErrorBoundaryProps {
  /** 日志标签（例如 "FinanceExchange"），保证 UI.log 仍能按模组过滤。 */
  tag: string;
  /** 出问题的区域名（页签名 / 面板名），用于日志与调用方的提示文案。 */
  label?: string;
  /** 失败时的自定义渲染；重试会清空错误并重新挂载子组件。 */
  fallback?: (message: string, retry: () => void) => React.ReactNode;
  children?: React.ReactNode;
}

interface ErrorBoundaryState {
  message: string;
}

export class ErrorBoundary extends React.Component<ErrorBoundaryProps, ErrorBoundaryState> {
  constructor(props: ErrorBoundaryProps) {
    super(props);
    this.state = { message: "" };
  }

  static getDerivedStateFromError(error: unknown): ErrorBoundaryState {
    const failure = error as Error;
    return { message: failure && failure.message ? String(failure.message) : String(error) };
  }

  reset = () => this.setState({ message: "" });

  componentDidCatch(error: unknown, info: { componentStack?: string }) {
    try {
      const failure = error as Error;
      const tag = this.props.tag;
      console.log(
        "[" + tag + "] " + (this.props.label || "panel") + " render error: " +
          (failure && failure.message ? failure.message : String(error)),
      );
      console.log("[" + tag + "] error stack: " + ((failure && failure.stack) || "n/a"));
      console.log("[" + tag + "] component stack: " + ((info && info.componentStack) || "n/a"));
    } catch (ignored) {
      // 日志失败绝不能影响界面
    }
  }

  render() {
    if (this.state.message) {
      return this.props.fallback ? this.props.fallback(this.state.message, this.reset) : null;
    }

    return this.props.children;
  }
}
