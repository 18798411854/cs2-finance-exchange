import { bindValue } from "./cs2-api-stub";

/**
 * `cs2/bindings` 的离线替身：市民面板只用到 `camera.focusEntity` 与
 * `selectedInfo.selectedEntity$`（选中实体）。
 */

export const camera = {
  focusEntity: (_target: any) => undefined,
  focusPosition: (_position: any) => undefined,
};

export const selectedInfo = {
  selectedEntity$: bindValue<any>("selectedInfo", "selectedEntity", { index: 7231, version: 2 }),
};

export default { camera, selectedInfo };
