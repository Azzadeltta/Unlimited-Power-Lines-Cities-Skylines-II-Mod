using System;

namespace UnlimitedPowerLines
{
    /// <summary>
    /// How power flow on a high-voltage line is turned into the animation shown in the
    /// electricity overlay.
    /// </summary>
    /// <remarks>
    /// The game animates a line by flow divided by the line's capacity. With a capacity of
    /// 100,000 MW that ratio is always close to zero, and the game's 32-bit arithmetic also
    /// overflows above roughly 1,690 MW on one line. This replaces the divisor with a reference
    /// that means something for an unlimited line, using 64-bit arithmetic.
    /// </remarks>
    public static class FlowDisplayPolicy
    {
        /// <summary>The overlay stores flow as a signed byte: -127 (full, reversed) to 127 (full).</summary>
        public const int MaxDisplayValue = 127;

        /// <summary>
        /// The flow that is drawn at full speed.
        /// </summary>
        /// <param name="cityProduction">Total power production of the city, as shown in the electricity panel.</param>
        /// <param name="busiestLineFlow">Largest flow on any high-voltage line right now.</param>
        public static long GetReferenceFlow(int cityProduction, long busiestLineFlow)
        {
            // A line carrying everything the city generates runs at full speed, and every other
            // line is drawn as its share of that.
            if (cityProduction > 0)
            {
                return cityProduction;
            }

            // A city with no power plants of its own (everything imported) still has flow to
            // show, so fall back to the busiest line.
            return Math.Max(1L, busiestLineFlow);
        }

        /// <summary>
        /// Converts a flow to the overlay's signed byte. Any non-zero flow shows as at least
        /// one step, the same rule the game uses, so a live line never looks dead.
        /// </summary>
        public static sbyte ToDisplayValue(long flow, long referenceFlow)
        {
            long value = MaxDisplayValue * flow / Math.Max(1L, referenceFlow);
            if (value == 0)
            {
                value = Math.Sign(flow);
            }

            return (sbyte)Math.Max(-MaxDisplayValue, Math.Min(MaxDisplayValue, value));
        }
    }
}
