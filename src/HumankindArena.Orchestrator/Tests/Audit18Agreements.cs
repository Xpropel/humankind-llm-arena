using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void VerifyDynamicAgreementLookup(EmpireCompleteHumanView view,EmpireCompleteHumanView afterView,
        NativeExtraQueryRequest dipReq,NativeExtraQueryResponse dipResp)
    {
        var catalog=afterView.Diplomacy.AgreementCatalog;
        Assert(NativeExtrasChecks.TryResolveAgreementPair(catalog,"Additional",27,null,out _,out _,out var added) && added=="NewLevel",
            "Unknown-to-client native category did not resolve.");
        catalog[0].Ability="Changed";
        Assert(!NativeExtrasChecks.SafeResponse(view,afterView,dipReq,dipResp), "Stale category mapping.");
        catalog[0].Ability="ScientificAgreement";
        catalog.Add(new(){Category="Additional",Level=28,Ability="CulturalAgreement"});
        Assert(!NativeExtrasChecks.TryResolveAgreementPair(catalog,null,null,"CulturalAgreement",out _,out _,out _) &&
               !NativeExtrasChecks.TryResolveAgreementPair(catalog,null,27,"NewLevel",out _,out _,out _),
               "Ambiguous or partially-specified lookup.");
    }
}
