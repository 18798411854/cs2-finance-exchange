using Colossal.Logging;
using Game;
using Game.Modding;

namespace CitizenFinance
{
    public sealed class Mod : IMod
    {
        public static readonly ILog log = LogManager
            .GetLogger("CitizenFinance.Mod")
            .SetShowsErrorsInUI(false);

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info("Loading Citizen Finance add-on");
            updateSystem.UpdateAt<CitizenFinanceRuntimeSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAt<CitizenFinanceUISystem>(SystemUpdatePhase.UIUpdate);
        }

        public void OnDispose()
        {
            log.Info("Disposing Citizen Finance add-on");
        }
    }
}
