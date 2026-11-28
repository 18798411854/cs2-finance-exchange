using Colossal.UI.Binding;
using ExchangeBuilding.Domain;

namespace ExchangeBuilding
{
    /// <summary>
    /// 把 <see cref="BuildingSnapshot"/> 写成 cohtml 能读的 JSON。
    ///
    /// **字段名是冻结契约**：面板（由别处实现）按这些字段渲染；
    /// `snapshot.levelSourceText` 就是给面板直接显示的「由交易中心 Lv.N 提供：…」一句话。
    ///
    /// 数值一律原样输出（保留精度），需要几位小数由界面自己 `toFixed` ——
    /// **不要用带 options 的 `toLocaleString`**（cohtml 会退化成 toString）。
    /// </summary>
    internal sealed class BuildingSnapshotWriter : IWriter<BuildingSnapshot>
    {
        public void Write(IJsonWriter writer, BuildingSnapshot snapshot)
        {
            if (snapshot == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeBuilding.BuildingSnapshot");

            writer.PropertyName("revision");
            writer.Write(snapshot.revision);

            writer.PropertyName("statusMessage");
            writer.Write(Text(snapshot.statusMessage));

            writer.PropertyName("cityName");
            writer.Write(Text(snapshot.cityName));

            // ===== prefab =====
            writer.PropertyName("prefabReady");
            writer.Write(snapshot.prefabReady);

            writer.PropertyName("prefabName");
            writer.Write(Text(snapshot.prefabName));

            writer.PropertyName("templateName");
            writer.Write(Text(snapshot.templateName));

            writer.PropertyName("templateLotText");
            writer.Write(Text(snapshot.templateLotText));

            writer.PropertyName("templateHeight");
            writer.Write(snapshot.templateHeight);

            // 27/28：能不能在建造菜单里找到（玩家实测"找不到"就是这里为 false）
            writer.PropertyName("prefabPlaceable");
            writer.Write(snapshot.prefabPlaceable);

            writer.PropertyName("menuGroupName");
            writer.Write(Text(snapshot.menuGroupName));

            // ===== 每城一个 =====
            writer.PropertyName("buildingCount");
            writer.Write(snapshot.buildingCount);

            writer.PropertyName("hasBuilding");
            writer.Write(snapshot.hasBuilding);

            writer.PropertyName("menuLocked");
            writer.Write(snapshot.menuLocked);

            writer.PropertyName("extrasRemovedTotal");
            writer.Write(snapshot.extrasRemovedTotal);

            // ===== 等级与两条效果 =====
            writer.PropertyName("exchangeLevel");
            writer.Write(snapshot.exchangeLevel);

            writer.PropertyName("buildingLevel");
            writer.Write(snapshot.buildingLevel);

            writer.PropertyName("levelNameZh");
            writer.Write(Text(snapshot.levelNameZh));

            writer.PropertyName("levelNameEn");
            writer.Write(Text(snapshot.levelNameEn));

            writer.PropertyName("feeDiscountPercent");
            writer.Write(snapshot.feeDiscountPercent);

            writer.PropertyName("creditBonusPercent");
            writer.Write(snapshot.creditBonusPercent);

            writer.PropertyName("levelSourceText");
            writer.Write(Text(snapshot.levelSourceText));

            // ===== 主模组真实值 =====
            writer.PropertyName("bridgeReady");
            writer.Write(snapshot.bridgeReady);

            writer.PropertyName("tradingFeePercent");
            writer.Write(snapshot.tradingFeePercent);

            writer.PropertyName("feeBasePercent");
            writer.Write(snapshot.feeBasePercent);

            writer.PropertyName("bankCreditLimitFactor");
            writer.Write(snapshot.bankCreditLimitFactor);

            writer.PropertyName("creditBaseFactor");
            writer.Write(snapshot.creditBaseFactor);

            writer.PropertyName("effectNoteZh");
            writer.Write(Text(snapshot.effectNoteZh));

            writer.PropertyName("effectNoteEn");
            writer.Write(Text(snapshot.effectNoteEn));

            writer.TypeEnd();
        }

        private static string Text(string value)
        {
            return value == null ? string.Empty : value;
        }
    }
}
