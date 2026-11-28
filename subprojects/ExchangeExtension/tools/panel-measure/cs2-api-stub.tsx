import { useEffect, useReducer } from "react";

/**
 * `cs2/api` 的离线测量替身（**只在 tools\panel-measure 里用，不进模组包**）。
 *
 * 目的：让真实的 `ExchangeApp` / `BankWindow` 组件（含它们自己的测量、
 * OffsetScroll、标签页与弹窗逻辑）能在真正的 Chromium 布局引擎里渲染，
 * 从而量出**真实像素**，而不是按行高估算。
 *
 * 与游戏里的差异只有一条：值来自本文件的注册表（由 entry.tsx 注入），
 * 而不是 cohtml 的 binding 推送。组件代码一行没改。
 */

interface StubBinding {
  __key: string;
  __fallback: any;
}

const s_Values = new Map<string, any>();
const s_Listeners = new Set<() => void>();

/** 记录所有 trigger 调用（测量时确认点击确实派发到了 C# 绑定名）。 */
export const triggerLog: { group: string; name: string; args: any[] }[] = [];

export function bindValue<T>(group: string, name: string, fallbackValue?: T): any {
  const binding: StubBinding = { __key: group + "." + name, __fallback: fallbackValue };
  if (!s_Values.has(binding.__key)) {
    s_Values.set(binding.__key, fallbackValue);
  }
  return binding;
}

export function bindLocalValue<T>(initialValue: T): any {
  return { __local: true, value: initialValue, subscribe: () => ({ dispose() {} }), dispose() {} };
}

export function bindMap(): any {
  return { getValue: () => undefined, subscribe: () => ({ dispose() {} }), dispose() {} };
}

export function bindEvent(): any {
  return { subscribe: () => ({ dispose() {} }), dispose() {} };
}

export function bindTrigger(): any {
  return () => undefined;
}

export function bindTriggerWithArgs(): any {
  return () => undefined;
}

export function trigger(group: string, name: string, ...args: any[]): void {
  triggerLog.push({ group, name, args });
}

export function call(): Promise<any> {
  return Promise.resolve(undefined as any);
}

/** 与真实 `useValue` 同签名；订阅点由一个全局 store 驱动。 */
export function useValue<T>(binding: any): T {
  const [, force] = useReducer((x: number) => x + 1, 0);
  useEffect(() => {
    s_Listeners.add(force);
    return () => {
      s_Listeners.delete(force);
    };
  }, [force]);

  if (binding && typeof binding.__key === "string") {
    return (s_Values.has(binding.__key) ? s_Values.get(binding.__key) : binding.__fallback) as T;
  }
  return (binding ? binding.value : undefined) as T;
}

export function useReducedValue<V>(binding: any): V {
  return useValue<V>(binding);
}

export function useValueRef<V>(binding: any): { current: V } {
  return { current: useValue<V>(binding) };
}

export function useValueOnChange<V>(binding: any): V {
  return useValue<V>(binding);
}

export function useMapValue(): any {
  return undefined;
}

export function useMapValues(): any[] {
  return [];
}

export function useMapValueOnChange(): any {
  return undefined;
}

/** 测量工具专用：写入一个绑定值并触发重渲染。 */
export function __setValue(group: string, name: string, value: any): void {
  s_Values.set(group + "." + name, value);
  s_Listeners.forEach((listener) => listener());
}

/** 测量工具专用：批量写入。 */
export function __setValues(entries: { group: string; name: string; value: any }[]): void {
  for (const entry of entries) {
    s_Values.set(entry.group + "." + entry.name, entry.value);
  }
  s_Listeners.forEach((listener) => listener());
}

/** 测量工具专用：读取当前值（断言用）。 */
export function __getValue(group: string, name: string): any {
  return s_Values.get(group + "." + name);
}
