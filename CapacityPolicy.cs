using System;
using Game.Prefabs;

namespace UnlimitedPowerLines
{
    /// <summary>
    /// The one decision this mod makes: what capacity each electricity connection gets.
    /// </summary>
    public static class CapacityPolicy
    {
        /// <summary>
        /// Internal capacity units per megawatt. The vanilla high-voltage line is stored as
        /// 4000000 and shown in game as 400 MW.
        /// </summary>
        public const int UnitsPerMegawatt = 10000;

        /// <summary>
        /// 100,000 MW: 250 times the vanilla limit, so effectively unlimited, and a round
        /// number in the tooltip. It sits just under the flow solver's maximum edge capacity
        /// (1073741823, about 107,374 MW), which is the value water and sewage pipes use.
        /// </summary>
        public const int UnlimitedCapacity = 100000 * UnitsPerMegawatt;

        /// <summary>
        /// Returns the capacity an electricity connection prefab should have.
        /// </summary>
        /// <param name="voltage">Low (cables, roads) or High (transmission lines).</param>
        /// <param name="originalCapacity">The prefab's untouched capacity, in the game's internal units.</param>
        /// <returns>
        /// The new capacity. Returns <paramref name="originalCapacity"/> to leave a connection alone.
        /// The caller clamps the result to the range the flow solver supports.
        /// </returns>
        public static int GetNewCapacity(ElectricityConnection.Voltage voltage, int originalCapacity)
        {
            // Only transmission lines. Low voltage (cables, roads) keeps its original limit.
            if (voltage != ElectricityConnection.Voltage.High)
            {
                return originalCapacity;
            }

            // Never lower a capacity that something else already raised above ours.
            return Math.Max(originalCapacity, UnlimitedCapacity);
        }
    }
}
