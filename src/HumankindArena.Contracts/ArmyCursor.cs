using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    // These selections follow the world cursor. A* search options for map_route are a different request.
    public sealed class ArmyCursorSelection
    {
        public FormationSelection Source {get;set;}
        public FormationSelection Receiver {get;set;}
        public ulong[] SelectedUnits {get;set;}
        public string Cursor {get;set;}
        public int? Target {get;set;}
        public int? Penultimate {get;set;}
        public bool? Ranged {get;set;}
    }

    public sealed class ArmyCursorStep
    {
        public int? Tile {get;set;}
        public int? TurnIndex {get;set;}
        public decimal? TransitionCost {get;set;}
        public int? TransitionCostRaw {get;set;}
        public string Transition {get;set;}
    }

    public sealed class ArmyCursorAnswer
    {
        public ArmyCursorSelection Selection {get;set;}
        public int? Frame {get;set;}
        public string RequestStatus {get;set;}
        public string ForcedAction {get;set;}
        public string ActionAtPosition {get;set;}
        public string PathResult {get;set;}
        public List<EngineFlags> PathFailures {get;set;}
        public List<EngineFlags> ArmyFailures {get;set;}
        public List<EngineFlags> Conditions {get;set;}
        public List<ArmyCursorStep> Steps {get;set;}
    }
}
