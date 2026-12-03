using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;

namespace UnlimitedPowerLines
{
    /// <summary>
    /// Rewrites the capacity of electricity connection prefabs right before every game load.
    /// </summary>
    /// <remarks>
    /// Why "before every load" is the right moment (verified against game 1.6.4f1 and 1.7.0f1):
    ///
    ///   GameManager.LoadSimulationData
    ///     1. onGamePreload                      - we patch the prefabs here
    ///     2. Deserialize phase
    ///        a. GameModeSystem                  - copies the managed prefab capacity back into
    ///                                             the ECS component, then applies the game mode
    ///        b. Serialization.ElectricityGraphSystem
    ///                                           - rewrites the capacity of every existing flow
    ///                                             edge from the ECS component
    ///
    /// So patching both copies of the value in step 1 covers lines already built in the save
    /// (2b refreshes them) and lines built later (they read the ECS component when created).
    /// </remarks>
    public partial class UnlimitedPowerLinesSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_ConnectionPrefabQuery;

        /// <summary>Capacity each prefab had before this mod touched it.</summary>
        private readonly Dictionary<ElectricityConnection, int> m_OriginalCapacity =
            new Dictionary<ElectricityConnection, int>();

        protected override void OnCreate()
        {
            base.OnCreate();

            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            // Only prefab entities carry ElectricityConnectionData. PrefabData is left out of
            // the query on purpose: it is an enableable component, and requiring it would
            // skip prefabs that are currently disabled.
            m_ConnectionPrefabQuery = GetEntityQuery(ComponentType.ReadWrite<ElectricityConnectionData>());

            // Event driven: all work happens in OnGamePreload, which the game raises through
            // an event subscription and therefore still reaches a disabled system.
            Enabled = false;
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            ApplyCapacities();
        }

        protected override void OnUpdate()
        {
        }

        private void ApplyCapacities()
        {
            int seen = 0;
            int changed = 0;

            NativeArray<Entity> prefabEntities = m_ConnectionPrefabQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < prefabEntities.Length; i++)
                {
                    Entity entity = prefabEntities[i];

                    if (!m_PrefabSystem.TryGetPrefab(entity, out PrefabBase prefab) ||
                        !prefab.TryGet(out ElectricityConnection connection))
                    {
                        continue;
                    }

                    seen++;

                    // Always feed the policy the untouched value, so it stays a pure function
                    // of the original capacity no matter how many times a game is loaded.
                    if (!m_OriginalCapacity.TryGetValue(connection, out int original))
                    {
                        original = connection.m_Capacity;
                        m_OriginalCapacity.Add(connection, original);
                    }

                    int target = Sanitize(CapacityPolicy.GetNewCapacity(connection.m_Voltage, original), prefab.name);

                    ElectricityConnectionData data = EntityManager.GetComponentData<ElectricityConnectionData>(entity);
                    if (connection.m_Capacity == target && data.m_Capacity == target)
                    {
                        continue;
                    }

                    // Managed copy: GameModeSystem restores the ECS value from this on each load.
                    connection.m_Capacity = target;
                    // ECS copy: what the electricity simulation actually reads.
                    data.m_Capacity = target;
                    EntityManager.SetComponentData(entity, data);

                    changed++;
                    Mod.Log.Info($"{prefab.name} ({connection.m_Voltage} voltage): capacity {original} -> {target}");
                }
            }
            finally
            {
                prefabEntities.Dispose();
            }

            Mod.Log.Info($"Checked {seen} electricity connection prefabs, changed {changed}.");
        }

        /// <summary>
        /// Keeps whatever the policy returns inside the range the flow solver can handle.
        /// A negative or oversized edge capacity would corrupt the electricity simulation.
        /// </summary>
        private static int Sanitize(int capacity, string prefabName)
        {
            if (capacity >= 0 && capacity <= ElectricityFlowSystem.kMaxEdgeCapacity)
            {
                return capacity;
            }

            int clamped = capacity < 0 ? 0 : ElectricityFlowSystem.kMaxEdgeCapacity;
            Mod.Log.Warn($"{prefabName}: policy returned {capacity}, outside 0..{ElectricityFlowSystem.kMaxEdgeCapacity}. Using {clamped}.");
            return clamped;
        }
    }
}
