#nullable disable
using System;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Mirrors the single-city toggle in AllSettlementsWindow. The action identifies
    // the participation definition, never the project definition or a queue alias.
    public static class SharedProjectExit
    {
        public const string Field = "expectedProject";

        // The server recomputes this from the private load key under the
        // dispatch lock. The reference cannot be used as a project selector.
        public static string Bind(string key, int viewer, int pool, int tile, string definition, string participation)
        {
            if (string.IsNullOrEmpty(key) || viewer<0 || pool<0 || string.IsNullOrWhiteSpace(definition) ||
                string.IsNullOrWhiteSpace(participation) || definition==participation) return null;
            var plain=string.Join("/",viewer.ToString(CultureInfo.InvariantCulture),pool.ToString(CultureInfo.InvariantCulture),
                tile.ToString(CultureInfo.InvariantCulture),definition.Length.ToString(CultureInfo.InvariantCulture),definition,participation);
            using (var mac=new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(key)))
                return BitConverter.ToString(mac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(plain))).Replace("-","");
        }

        public static string Identity(EmpireWideConstructionDto project)
        {
            string stamp=project?.ProjectReference;
            return stamp!=null && stamp.Length==64 && stamp.All(Uri.IsHexDigit) ? stamp : null;
        }

        public static EmpireWideConstructionDto Find(EmpireCompleteHumanView view, ulong city, string name, bool member)
        {
            if (view?.Meta == null || view.Settlements == null || city == 0 || string.IsNullOrWhiteSpace(name) ||
                view.WondersAndProjects?.EmpireWideConstructions == null) return null;
            var cities = view.Settlements.Where(c => c != null && c.SettlementGuid == city).Take(2).ToArray();
            if (cities.Length != 1 || cities[0].Status != "City" || cities[0].ConstructionQueue == null ||
                cities[0].ConstructionQueue.Count(q => q != null && q.DefinitionName == name) != (member ? 1 : 0))
                return null;
            var candidates = view.WondersAndProjects.EmpireWideConstructions.Where(p => p != null &&
                p.EmpireIndex == view.Meta.EmpireIndex && p.IsAllocated && p.ParticipationDefinitionName == name &&
                (p.Status == "InConstruction" || p.Status == "Freezed")).Take(2).ToArray();
            if (candidates.Length != 1) return null;
            var project = candidates[0];
            var ids = project.ParticipatingSettlementGuids;
            if (Identity(project) == null || project.DefinitionName == name || project.ParticipantsObserved != true ||
                ids == null || ids.Contains(0UL) || ids.Distinct().Count() != ids.Count || ids.Contains(city) != member)
                return null;
            return project;
        }
    }
}
