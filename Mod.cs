using Colossal.Logging;
using Game;
using Game.Modding;
using Game.Rendering;
using Game.SceneFlow;

namespace UnlimitedPowerLines
{
    /// <summary>
    /// Entry point. The game finds this class by scanning the assembly for IMod.
    /// </summary>
    /// <remarks>
    /// The game creates this object with FormatterServices.GetUninitializedObject, so the
    /// constructor and instance field initializers never run. Keep state in statics or
    /// assign it inside OnLoad.
    /// </remarks>
    public class Mod : IMod
    {
        public const string Name = "UnlimitedPowerLines";

        /// <summary>Writes to Logs/UnlimitedPowerLines.log in the game's user data folder.</summary>
        public static readonly ILog Log = LogManager.GetLogger(Name).SetShowsErrorsInUI(false);

        public void OnLoad(UpdateSystem updateSystem)
        {
            Log.Info($"{Name} loading");

            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                Log.Info($"Mod asset at {asset.path}");

            // Registering creates the system. It does its work from the game's pre-load
            // event rather than every frame, so the phase only matters for creation.
            updateSystem.UpdateAt<UnlimitedPowerLinesSystem>(SystemUpdatePhase.PrefabUpdate);

            // Must run after the game's overlay job has written the flow samples it replaces.
            updateSystem.UpdateAfter<PowerLineFlowOverlaySystem, NetColorSystem>(SystemUpdatePhase.Rendering);
        }

        public void OnDispose()
        {
            Log.Info($"{Name} disposed");
        }
    }
}
