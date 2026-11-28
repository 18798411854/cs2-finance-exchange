import { useEffect, useReducer } from "react";

/**
 * `cs2/api` 的测量替身（**只在离线测量工具里用**，不进模组包）。
 *
 * 目的：让真实的 `DisasterPanel` 组件（含它自己的测量 / OffsetScroll / 标签页逻辑）
 * 能在真正的 Chromium 布局引擎里渲染，从而量出**真实像素**——
 * 而不是靠"按行高估算"猜测有没有溢出（玩家报的"内容显示不全"必须用数字定位）。
 */

let s_Current: any = undefined;
let s_Initial: any = undefined;
const s_Listeners = new Set<() => void>();

/** 记录所有被触发的 trigger 调用（测量时用来确认点击确实派发到了 C# 绑定名）。 */
export const triggerLog: { group: string; name: string; args: any[] }[] = [];

export function bindValue<T>(group: string, name: string, fallback?: T): any {
  if (s_Current === undefined) {
    s_Current = fallback;
    s_Initial = fallback;
  }

  const initial = fallback;
  return {
    value: initial,
    subscribe() {
      return { value: initial, setChangeListener() {}, dispose() {} };
    },
    dispose() {},
  };
}

export function bindMap(): any {
  return { getValue: () => undefined, subscribe: () => ({ dispose() {} }), dispose() {} };
}

export function bindEvent(): any {
  return { subscribe: () => ({ dispose() {} }), dispose() {} };
}

export function trigger(group: string, name: string, ...args: any[]): void {
  triggerLog.push({ group, name, args });
}

export function call(): Promise<any> {
  return Promise.resolve(undefined as any);
}

/** 与真实 `useValue` 同签名；订阅点由一个全局 store 驱动。 */
export function useValue<T>(_binding: any): T {
  const [, force] = useReducer((x: number) => x + 1, 0);
  useEffect(() => {
    s_Listeners.add(force);
    return () => {
      s_Listeners.delete(force);
    };
  }, [force]);
  return s_Current as T;
}

/** 测量工具专用：替换快照并触发重渲染。 */
export function __setSnapshot(next: any): void {
  s_Current = next;
  s_Listeners.forEach((listener) => listener());
}

/** 测量工具专用：回到初始快照（这里是 undefined，恢复由 __setSnapshot 负责）。 */
export function __resetSnapshot(): void {
  s_Current = s_Initial;
}
