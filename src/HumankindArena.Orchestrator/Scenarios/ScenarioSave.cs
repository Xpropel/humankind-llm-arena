using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Copy only a hash-pinned, single-player HUMANKIND container. No extraction, no edits, no
// replacement of an existing game save even when the archive uses the same title.
internal static class ScenarioSave
{
    public static bool Import(ScenarioPlan plan, string planPath,bool validateOnly=false)
    {
        if (plan.SourceFile==null) return false;
        string source=Path.GetFullPath(plan.SourceFile,Path.GetDirectoryName(Path.GetFullPath(planPath))!);
        if (!string.Equals(Path.GetFileName(source),plan.SourceTitle+".ctr",StringComparison.Ordinal) ||
            !ExperimentFiles.IsSource(plan.SourceTitle) ||
            plan.SourceTitle.Equals("quick-save",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use an unchanged named or automatic local source file.");
        string destination=NativeJourney.ActiveSaves();
        if (!validateOnly && !Directory.Exists(destination)) throw new DirectoryNotFoundException("The active HUMANKIND save directory is unavailable. Import the save in the game and use SourceTitle and SourceTurn.");
        return CopyChecked(source,destination,plan.SourceTitle,plan.SourceTurn,plan.SourceSha256!,validateOnly);
    }

    internal static (string Title,int Turn) ReadStamp(Stream input)
    {
        using(var zip=new ZipArchive(input,ZipArchiveMode.Read,true))
        {
            foreach(string name in new[]{"Meta.xml","Sandbox.bin","SaveDescriptor.bin","AI.bin"})
                if (zip.Entries.Count(e=>e.FullName==name && e.Length>0)!=1)
                    throw new InvalidDataException("Incomplete save container.");
            using var meta=zip.GetEntry("Meta.xml")!.Open();
            using var xml=XmlReader.Create(meta,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,
                MaxCharactersInDocument=4*1024*1024});
            var doc=XDocument.Load(xml);
            var values=doc.Descendants("Key").Where(e=>e.Value.StartsWith("GameSaveMetadata::",StringComparison.Ordinal))
                .ToDictionary(e=>e.Value,e=>e.ElementsAfterSelf("Value").FirstOrDefault()?.Value);
            string? title=values.GetValueOrDefault("GameSaveMetadata::Title");
            if (string.IsNullOrWhiteSpace(title) ||
                !int.TryParse(values.GetValueOrDefault("GameSaveMetadata::Turn"),out int recorded) || recorded<0 ||
                !bool.TryParse(values.GetValueOrDefault("GameSaveMetadata::IsSoloSave"),out bool solo) || !solo)
                throw new InvalidDataException("Invalid single-player save metadata.");
            return (title,recorded);
        }
    }

    internal static bool CopyChecked(string source,string folder,string title,int turn,string expected,bool validateOnly=false)
    {
        if (!ExperimentFiles.IsSource(title) || title.Equals("quick-save",StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(source)!=title+".ctr" || turn<0)
            throw new InvalidDataException("Invalid checkpoint name or turn.");
        using var input=File.Open(source,FileMode.Open,FileAccess.Read,FileShare.Read);
        bool HashMatches(Stream stream)=>Convert.ToHexString(SHA256.HashData(stream)).Equals(expected,StringComparison.OrdinalIgnoreCase);
        if (!HashMatches(input)) throw new InvalidDataException("The source save hash changed.");
        input.Position=0;
        if (ReadStamp(input)!=(title,turn))
            throw new InvalidDataException("Save metadata and local scenario differ.");
        if (validateOnly)return false;
        string path=Path.Combine(folder,title+".ctr");
        if (File.Exists(path))
        {
            using var existing=File.OpenRead(path);
            if (!HashMatches(existing)) throw new IOException("A different save already occupies the source title.");
            return false;
        }
        string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".scenario.tmp");
        try
        {
            input.Position=0;
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) input.CopyTo(output);
            using(var verify=File.OpenRead(temp))
                if (!HashMatches(verify)) throw new IOException("Checkpoint copy differs.");
            File.Move(temp,path,false);
            return true;
        }
        finally {File.Delete(temp);}
    }
}
