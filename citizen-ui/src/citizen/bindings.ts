import { bindValue, trigger } from "cs2/api";
import { CitizenFinanceSnapshot, EMPTY_CITIZEN } from "citizen/types";

/**
 * 绑定约定（重要）：
 * C# 侧的 selectCitizen 注册为 Colossal.UI.Binding.RawTriggerBinding
 *（回调签名 Action<IJsonReader>），对应的 JS API 是 trigger(group, name, ...args)。
 * 用 bindTriggerWithArgs 会与 RawTriggerBinding 错配，调用时被静默丢弃甚至抛错，
 * 因此这里统一使用 trigger。
 */

export const selectedCitizenBinding = bindValue<CitizenFinanceSnapshot>(
  "CitizenFinance",
  "selectedCitizen",
  EMPTY_CITIZEN,
);

export const selectCitizen = (index: number, version: number) =>
  trigger("CitizenFinance", "selectCitizen", index, version);
