import { useEffect, useState } from "react";

/**
 * Cohtml 不支持媒体查询，改用窗口尺寸属性驱动布局。
 * resize 事件不可靠，因此同时使用事件和低频轮询；档位不变时不会触发重渲染。
 */
export type FxSize = "compact" | "standard" | "wide";
export type FxDensity = "dense" | "normal";
export type FxWidth = "narrow" | "regular";

export interface FxEnv {
  size: FxSize;
  density: FxDensity;
  width: FxWidth;
}

export const FX_COMPACT_MAX_WIDTH = 1880;
export const FX_WIDE_MIN_WIDTH = 1900;
export const FX_COMPACT_MAX_HEIGHT = 800;
export const FX_DENSE_MAX_HEIGHT = 760;
export const FX_NARROW_MAX_WIDTH = 960;

const viewportWidth = (): number => {
  try {
    const value = window.innerWidth;
    return typeof value === "number" && isFinite(value) && value > 0 ? value : FX_WIDE_MIN_WIDTH;
  } catch (error) {
    return FX_WIDE_MIN_WIDTH;
  }
};

const viewportHeight = (): number => {
  try {
    const value = window.innerHeight;
    return typeof value === "number" && isFinite(value) && value > 0 ? value : 1080;
  } catch (error) {
    return 1080;
  }
};

export const fxSizeOf = (width: number, height: number): FxSize => {
  if (!isFinite(width) || width <= 0) {
    return "wide";
  }
  if (width < FX_COMPACT_MAX_WIDTH) {
    return "compact";
  }
  if (height > 0 && height < FX_COMPACT_MAX_HEIGHT) {
    return "compact";
  }
  if (width < FX_WIDE_MIN_WIDTH) {
    return "standard";
  }
  return "wide";
};

export const fxDensityOf = (height: number): FxDensity =>
  height > 0 && height < FX_DENSE_MAX_HEIGHT ? "dense" : "normal";

export const fxWidthOf = (width: number): FxWidth =>
  isFinite(width) && width > 0 && width < FX_NARROW_MAX_WIDTH ? "narrow" : "regular";

export const readFxEnv = (): FxEnv => {
  const width = viewportWidth();
  const height = viewportHeight();
  return { size: fxSizeOf(width, height), density: fxDensityOf(height), width: fxWidthOf(width) };
};

export const fxViewport = (): { width: number; height: number } => ({
  width: viewportWidth(),
  height: viewportHeight(),
});

const sameFxEnv = (left: FxEnv, right: FxEnv): boolean =>
  left.size === right.size && left.density === right.density && left.width === right.width;

export const useFxEnv = (): FxEnv => {
  const [env, setEnv] = useState<FxEnv>(readFxEnv);

  useEffect(() => {
    const update = () => {
      const next = readFxEnv();
      setEnv((current) => (sameFxEnv(current, next) ? current : next));
    };
    update();
    try {
      window.addEventListener("resize", update);
    } catch (error) {
      // 轮询仍会兜底。
    }
    const timer = setInterval(update, 500);
    return () => {
      clearInterval(timer);
      try {
        window.removeEventListener("resize", update);
      } catch (error) {
        // 事件不可用的引擎只走轮询。
      }
    };
  }, []);

  return env;
};

export const fxRootAttrs = (env: FxEnv = readFxEnv()): Record<string, string> => {
  if (env.size !== "compact") {
    return {};
  }
  const attrs: Record<string, string> = {
    "data-fx-size": env.size,
    "data-fx-density": env.density,
  };
  if (env.width === "narrow") {
    attrs["data-fx-width"] = env.width;
  }
  return attrs;
};
