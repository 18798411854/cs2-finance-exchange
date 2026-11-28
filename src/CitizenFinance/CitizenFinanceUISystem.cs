using Colossal.UI.Binding;
using Game.Simulation;
using Game.UI;
using System;
using System.Collections.Generic;
using Unity.Entities;

namespace FinanceExchange.CitizenFinance
{
    public sealed class CitizenFinanceUISystem : UISystemBase
    {
        private const string kGroup = "CitizenFinance";

        private NameSystem m_NameSystem;
        private TimeSystem m_TimeSystem;
        private ValueBinding<CitizenFinanceSnapshot> m_DetailsBinding;
        private Entity m_SelectedCitizen = Entity.Null;
        private int m_FrameCounter;
        private int m_Revision;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_NameSystem = World.GetOrCreateSystemManaged<NameSystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_DetailsBinding = new ValueBinding<CitizenFinanceSnapshot>(
                kGroup,
                "selectedCitizen",
                new CitizenFinanceSnapshot(),
                new CitizenFinanceSnapshotWriter(),
                EqualityComparer<CitizenFinanceSnapshot>.Default);

            AddBinding(m_DetailsBinding);
            AddBinding(new RawTriggerBinding(kGroup, "selectCitizen", OnSelectCitizen));
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();

            if (m_SelectedCitizen == Entity.Null)
            {
                return;
            }

            m_FrameCounter += 1;
            if (m_FrameCounter % 15 != 0)
            {
                return;
            }

            RefreshSelectedCitizen();
        }

        private void OnSelectCitizen(IJsonReader reader)
        {
            if (reader.GetArgumentsCount() < 2)
            {
                return;
            }

            int entityIndex;
            int entityVersion;
            reader.Read(out entityIndex);
            reader.Read(out entityVersion);

            if (entityIndex < 0 || entityVersion < 0)
            {
                m_SelectedCitizen = Entity.Null;
                m_Revision += 1;
                m_DetailsBinding.Update(new CitizenFinanceSnapshot { Revision = m_Revision });
                return;
            }

            m_SelectedCitizen = new Entity
            {
                Index = entityIndex,
                Version = entityVersion,
            };
            m_FrameCounter = 0;
            RefreshSelectedCitizen();
        }

        private void RefreshSelectedCitizen()
        {
            try
            {
                DateTime now = m_TimeSystem.GetCurrentDateTime();
                CitizenFinanceSnapshot snapshot = CitizenFinanceDataProvider.Build(
                    EntityManager,
                    m_NameSystem,
                    now,
                    m_SelectedCitizen,
                    ++m_Revision);
                m_DetailsBinding.Update(snapshot);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("Could not refresh citizen finance data: " + exception.Message);
            }
        }
    }
}
