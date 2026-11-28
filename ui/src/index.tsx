import { ModRegistrar } from "cs2/modding";
import { ExchangeMenuEntry, ExchangePanelHost } from "exchange/ExchangeApp";

const register: ModRegistrar = (moduleRegistry) => {
  // 面板宿主：挂到全屏根节点 Game。
  // 本机 cohtml 下 position:fixed 不会相对视口定位，组件是渲染在宿主容器里的；
  // 若把面板和入口一起挂在顶部信息条（GameTopRight），窄容器会把面板裁掉，
  // 表现为“点了按钮但看不到下单界面”。因此面板单独挂到全屏根节点。
  // 该组件在面板关闭时返回 null，不会产生任何可见元素。
  try {
    moduleRegistry.append("Game", ExchangePanelHost);
    console.log("[FinanceExchange] appended panel host to Game");
  } catch (error) {
    console.log("[FinanceExchange] append panel host failed: " + error);
  }

  // 入口按钮一：右上角信息条。
  try {
    moduleRegistry.append("GameTopRight", ExchangeMenuEntry);
    console.log("[FinanceExchange] appended entry to GameTopRight");
  } catch (error) {
    console.log("[FinanceExchange] append GameTopRight failed: " + error);
  }

  // 入口按钮二：游戏官方的模组菜单面板（右下角 Paradox Mods 图标 -> UniversalModPanel）。
  // 该目标只在模组菜单弹窗打开时渲染。
  try {
    moduleRegistry.append("UniversalModMenu", ExchangeMenuEntry);
    console.log("[FinanceExchange] appended entry to UniversalModMenu");
  } catch (error) {
    console.log("[FinanceExchange] append UniversalModMenu failed: " + error);
  }

  console.log("[FinanceExchange] UI module registered");
};

export default register;
