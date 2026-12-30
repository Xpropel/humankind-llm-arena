using System;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class SandboxLegalityAccess
    {
        // Called only for a revealed, owned site after ReadDepositPurchases. The
        // pre-post guard still repeats the live check on the sandbox sync thread.
        internal static void BindDepositChannels(int viewer, ulong city, DepositDevelopmentOptionDto site,
            ConstructibleDefinition definition, bool conflict)
        {
            AvailableConstructionDto cursor=null;
            try
            {
                if (!conflict && MetaEraL1Facts.IsOnSandboxSyncThreadSafe() &&
                    site.CatalogMatchCount.HasValue && site.SimulationCatalogMatchCount.HasValue &&
                    site.CatalogMatchCount<=1 && site.SimulationCatalogMatchCount<=1)
                {
                    // A reviewed extractor may legitimately have no ordinary city menu row.
                    if (definition==null && site.CatalogMatchCount==0)
                    {
                        var db=Amplitude.Framework.Databases.GetDatabase<ConstructibleDefinition>(false);
                        if (db!=null && db.TryGetValue(new StaticString(site.ExtractorDefinitionName),out var found))
                            definition=found;
                    }
                    if (definition!=null && definition.IsPositionable && definition.Name.ToString()==site.ExtractorDefinitionName &&
                        TryReadDirectBuyoutProbe(viewer,city,definition,site.FailureFlags,out var quote,out _))
                        cursor=quote;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            DepositPurchaseChecks.Bind(site,cursor);
        }
    }
}
