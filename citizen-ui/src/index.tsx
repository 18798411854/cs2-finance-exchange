import { ModRegistrar } from "cs2/modding";
import { CitizenFinancePanel } from "citizen/CitizenFinancePanel";

const register: ModRegistrar = (moduleRegistry) => {
  moduleRegistry.append("GameBottomRight", CitizenFinancePanel);
  console.log("[CitizenFinance] UI module registered");
};

export default register;
