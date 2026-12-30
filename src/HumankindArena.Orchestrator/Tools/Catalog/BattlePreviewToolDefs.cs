namespace HumankindArena.Orchestrator;

/// <summary>One preview for one explicit target in the requesting seat's view.</summary>
public static partial class TurnToolCatalog
{
    private static void AddBattlePreviewTools(List<ToolSpec> list)
    {
        list.Add(Make(
            "battle_preview",
            isFixed: true,
            ToolCardinalityKind.ReadOnlyInspection,
            maxCalls: 12,
            "",
            "",
            "Read-only. Pick one visible target. Armies can move or enter combat before refresh. Check position, MP and locks. Check adjacency for a direct preview. Inspect ongoing battles or sieges with view_panel(tab=\"military\",targetId=\"battle:<id>\"). " +
            Tools.BattleApproachFeedback.Help +
            " With maxTurns, compare [DirectEngagementPreview] and [ApproachRoutePreview]. Water, embarkation and diplomacy apply. Orders are checked separately.",
            new()
            {
                ["armyId"]=Prop("string","Own attacking armyId."),
                ["targetArmyId"]=Prop("string","Visible foreign armyId."),
                ["targetCityId"]=Prop("string","Visible cityId targets its center. Check adjacency to that tile."),
                ["targetDistrictId"]=Prop("string","Visible district GUID."),
                ["targetX"]=Prop("integer","Target x (with targetY)."),
                ["targetY"]=Prop("integer","Target y (with targetX)."),
                ["targetTileIndex"]=Prop("integer","Visible tile index."),
                ["maxTurns"] = Prop("integer", "Positive path horizon. For visible movement stops, use view_panel(tab=\"military\", targetId=\"range:<armyId>:<turns>\"). A withheld route is unknown."),
                ["forcedPenultimateTile"] = Prop("integer", "Optional visible penultimate tile index."),
                ["acceptFriendlyAtDestination"] = Prop("boolean","Allow friendly at dest."),
                ["acceptHostileAtDestination"] = Prop("boolean","Allow foreign/ally army at dest (needs maxTurns)."),
                ["oneStepBeforeDestinationMustBeStoppable"] = Prop("boolean","Require stoppable penultimate hex."),
                ["lastTransitionShouldNotEmbarkOrDisembark"] = Prop("boolean","Forbid embark change on arrival."),
                ["acceptDirectTransition"] = Prop("boolean","Allow direct transition."),
            },
            required: new[] { "armyId" }));
    }
}
