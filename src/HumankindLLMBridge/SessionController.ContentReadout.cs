using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.DigitalDistribution;

namespace HumankindLLMBridge
{
    internal static partial class SessionController
    {
        private static string lastMenuContent;

        // Operator log only. TryGetValue reads the game's already populated DLC
        // dictionary. Never contact a storefront or request ownership from here.
        private static void ObserveDiplomacyContentAtMenu()
        {
            string line = "Manager entry unavailable";
            try
            {
                var pack = DownloadableContentPrerequisite.DownloadableContents.DiplomacyExpansionPack;
                var service = Services.GetService<IDownloadableContentService>();
                if (service != null && service.TryGetValue((int)pack, out var content) && content != null &&
                    content.Number == (int)pack && content.Name.ToString() == pack.ToString())
                {
                    var state = content.Accessibility;
                    bool Cached(DownloadableContentAccessibility flag) => (state & flag) == flag;
                    line = $"Installed={Cached(DownloadableContentAccessibility.Installed)} " +
                        $"Subscribed={Cached(DownloadableContentAccessibility.Subscribed)} " +
                        $"Activated={Cached(DownloadableContentAccessibility.Activated)} " +
                        $"Available={Cached(DownloadableContentAccessibility.Available)}";
                }
            }
            catch { line = "Manager reading unavailable"; }
            if (line == lastMenuContent) return;
            lastMenuContent = line;
            Plugin.Log?.LogInfo("[MenuContent] DiplomacyExpansionPack cached availability. " + line);
        }
    }
}
