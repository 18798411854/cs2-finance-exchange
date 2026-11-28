import { ModRegistrar } from "cs2/modding";
import { ExtensionMenuEntry, ExtensionPanelHost } from "extension/ExtensionPanel";

/**
 * UI 模块注册。
 *
 * 挂载点经验（主模组实测）：
 *   "Game"              全屏根节点 —— **面板必须挂这里**（或自己 portal 到 body）
 *   "GameTopRight"      右上角信息条，很窄、会裁切内容，只适合放**入口按钮**
 *   "UniversalModMenu"  官方模组菜单面板，同样只放按钮
 *
 * 面板与按钮分开挂载，二者通过 panelStore 联动。
 * 不要把面板和按钮挂在同一个窄容器里，否则会出现"点了按钮但看不到界面"。
 */
const register: ModRegistrar = (moduleRegistry) => {
  try {
    moduleRegistry.append("Game", ExtensionPanelHost);
    console.log("[ExchangeExtension] appended panel host to Game");
  } catch (error) {
    console.log("[ExchangeExtension] append panel host failed: " + error);
  }

  try {
    moduleRegistry.append("GameTopRight", ExtensionMenuEntry);
    console.log("[ExchangeExtension] appended entry to GameTopRight");
  } catch (error) {
    console.log("[ExchangeExtension] append GameTopRight failed: " + error);
  }

  try {
    moduleRegistry.append("UniversalModMenu", ExtensionMenuEntry);
    console.log("[ExchangeExtension] appended entry to UniversalModMenu");
  } catch (error) {
    console.log("[ExchangeExtension] append UniversalModMenu failed: " + error);
  }

  console.log("[ExchangeExtension] UI module registered");
};

export default register;
