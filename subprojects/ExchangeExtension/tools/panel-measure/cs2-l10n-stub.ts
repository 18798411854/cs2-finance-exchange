/**
 * `cs2/l10n` 的测量替身。
 *
 * 真实实现从游戏语言文件取值；这里直接回退到调用方给的英文/中文兜底串，
 * 因为布局审查关心的是**文案长度**，而兜底串就是最长的那一份。
 */

export interface LocalizationStub {
  translate: (id: string, fallback?: string) => string;
  translateWithFallback: (id: string, fallback?: string) => string;
  locale: string;
}

const localization: LocalizationStub = {
  translate: (_id: string, fallback?: string) => (typeof fallback === "string" ? fallback : _id),
  translateWithFallback: (_id: string, fallback?: string) =>
    typeof fallback === "string" ? fallback : _id,
  locale: "zh-CN",
};

export function useLocalization(): LocalizationStub {
  return localization;
}

export function useLocalizationSafe(): LocalizationStub {
  return localization;
}
