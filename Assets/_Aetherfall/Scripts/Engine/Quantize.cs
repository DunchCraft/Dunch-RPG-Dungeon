using System;

namespace Aetherfall.Engine
{
    /// <summary>All engine coordinates are held to hundredths of a tile, so a replay always lands on the same numbers.</summary>
    public static class Quantize
    {
        /// <summary>The + 0.0 turns a negative zero into zero, so two peers always print the same number.</summary>
        public static double Round2(double v) => Math.Round(v * 100.0) / 100.0 + 0.0;

        /// <summary>Round half up, as the TypeScript reference does wherever it is not quantizing a coordinate.</summary>
        public static int RoundHalfUp(double v) => (int)Math.Floor(v + 0.5);
    }
}
