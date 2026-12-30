namespace HumankindArena.Contracts
{
    /// <summary>
    /// A unit name and a slot above the major empires cannot establish that
    /// the formation belongs to wildlife or an independent people.
    /// </summary>
    public sealed partial class ArmyCompleteState
    {
        // Direct evidence for the current visible formation only. Keep the
        // remaining army flags private. Old recordings carry neither field.
        public bool? IsAnimal {get;set;}
        public bool? IsMinorEmpireArmy {get;set;}
    }
}
