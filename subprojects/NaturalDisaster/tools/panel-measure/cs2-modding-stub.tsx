/**
 * `cs2/modding` 的测量替身（离线测量工具专用）。
 *
 * 面板组件本身不 import 它（只有 `ui\src\index.tsx` 的注册函数会），
 * 这里保留一个空实现，避免有人把 index.tsx 也拉进测量包时解析失败。
 */
export type ModRegistrar = (moduleRegistry: any) => void;

export const findModule = () => [] as any[];
export const getModule = () => undefined as any;
