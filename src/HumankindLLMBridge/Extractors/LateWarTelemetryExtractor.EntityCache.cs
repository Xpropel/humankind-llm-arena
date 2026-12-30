using System;

namespace HumankindLLMBridge
{
    internal static partial class LateWarTelemetryExtractor
    {
        // Per-(SandboxFrame, LoadId) cache of raw SimulationEntityRepository GUID dictionaries.
        // Holds strictly raw simulation entity pointers (zero viewer-specific or FoW-filtered data)
        // and clears automatically whenever SandboxFrame or LoadId changes.
        private static readonly object EntityMapsCacheLock = new object();
        private static int cachedEntityMapsFrame = -1;
        private static string cachedEntityMapsLoadId;
        private static EntityMaps cachedEntityMaps;

        internal static void ClearLiveEntityMapsCache()
        {
            lock (EntityMapsCacheLock)
            {
                cachedEntityMapsFrame = -1;
                cachedEntityMapsLoadId = null;
                cachedEntityMaps = default(EntityMaps);
            }
        }

        private static EntityMaps GetOrBuildLiveEntityMaps(int sandboxFrame, string loadId)
        {
            if (sandboxFrame < 0 || string.IsNullOrEmpty(loadId))
                return BuildLiveEntityMaps();

            lock (EntityMapsCacheLock)
            {
                if (cachedEntityMaps.Ready &&
                    cachedEntityMapsFrame == sandboxFrame &&
                    string.Equals(cachedEntityMapsLoadId, loadId, StringComparison.Ordinal))
                {
                    return cachedEntityMaps;
                }
                if (cachedEntityMapsFrame != sandboxFrame ||
                    !string.Equals(cachedEntityMapsLoadId, loadId, StringComparison.Ordinal))
                {
                    cachedEntityMapsFrame = -1;
                    cachedEntityMapsLoadId = null;
                    cachedEntityMaps = default(EntityMaps);
                }
            }

            EntityMaps built = BuildLiveEntityMaps();
            if (!built.Ready) return built;

            lock (EntityMapsCacheLock)
            {
                cachedEntityMapsFrame = sandboxFrame;
                cachedEntityMapsLoadId = loadId;
                cachedEntityMaps = built;
            }
            return built;
        }
    }
}
