#nullable disable
using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Local two-party rendezvous. A normal command, a preparation id or an
    // "operator-" prefix cannot arm a witness. No key is written to disk.
    public static class SiegeExperimentFiles
    {
        public const string Header="X-Arena-Siege-Experiment";
        private const string Request="siege-request.pending";
        private const string Consumed="siege-request.claimed";
        private const string Result="siege-result.sealed";

        private static string Location(string id,string name)
        {
            if (!ExperimentFiles.ValidId(id))throw new InvalidDataException();
            string root=ExperimentFiles.DirectoryPath,folder=Path.Combine(root,id);
            foreach (var dir in new[]{root,folder})
                if ((File.GetAttributes(dir)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)
                    throw new InvalidDataException();
            return Path.Combine(folder,name);
        }

        public static string FreshChallenge()
        {
            var bytes=new byte[32];
            using (var random=RandomNumberGenerator.Create())random.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }

        private static string Seal(string key,params string[] parts)
        {
            if (key?.Length!=44)throw new InvalidDataException();
            var bytes=Convert.FromBase64String(key);
            if (bytes.Length!=32 || key!=Convert.ToBase64String(bytes))throw new InvalidDataException();
            using (var data=new MemoryStream())
            using (var writer=new BinaryWriter(data,Encoding.UTF8,true))
            using (var mac=new HMACSHA256(bytes))
            {
                foreach (var part in parts)writer.Write(part);
                writer.Flush();
                return Convert.ToBase64String(mac.ComputeHash(data.ToArray()));
            }
        }

        private static bool Same(string a,string b)
        {
            if (a==null || b==null || a.Length!=b.Length)return false;
            int difference=0;
            for (int i=0;i<a.Length;i++)difference|=a[i]^b[i];
            return difference==0;
        }

        private static string Read(string path)
        {
            if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
            using (var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (input.Length<=0 || input.Length>8192)throw new InvalidDataException();
                using (var reader=new StreamReader(input,new UTF8Encoding(false,true),false))
                    return reader.ReadToEnd();
            }
        }

        private static void Write(string path,string data)
        {
            var bytes=Encoding.UTF8.GetBytes(data);
            using (var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                output.Write(bytes,0,bytes.Length);
        }

        public static void Invite(string id,string key,string game,string load,int seat,string raw)
        {
            if (File.Exists(Location(id,Consumed)) || File.Exists(Location(id,Result)))throw new InvalidDataException();
            Write(Location(id,Request),Seal(key,"command",id,game,load,seat.ToString(CultureInfo.InvariantCulture),raw));
        }

        public static bool Consume(string id,string key,string game,string load,int seat,string raw)
        {
            string pending=Location(id,Request);
            string expected=Seal(key,"command",id,game,load,seat.ToString(CultureInfo.InvariantCulture),raw);
            if (!Same(Read(pending),expected))return false;
            string claimed=Location(id,Consumed);
            File.Move(pending,claimed);
            return Same(Read(claimed),expected);
        }

        public static void Publish(string id,string key,string data) =>
            Write(Location(id,Result),Seal(key,"receipt",id,data)+"\n"+data);

        public static string Authenticate(string id,string key)
        {
            string all=Read(Location(id,Result));
            int pos=all.IndexOf('\n');
            if (pos!=44)return null;
            string data=all.Substring(pos+1);
            return Same(Seal(key,"receipt",id,data),all.Substring(0,pos)) ? data : null;
        }

        public static bool Selection(GameActionBatchRequest request,int turn,out string action,
            out string decision,out ulong battle)
        {
            action=decision=null;battle=0;
            if (request?.ExpectedTurn!=turn || request.Commands?.Count!=1)return false;
            var c=request.Commands[0];
            if (c?.ActionType!="manage_siege" || string.IsNullOrEmpty(c.ActionId) ||
                !c.ActionId.StartsWith("operator-",StringComparison.Ordinal) ||
                !int.TryParse(c.ActionId.Substring("operator-".Length),NumberStyles.None,CultureInfo.InvariantCulture,out var step) ||
                step<1 || c.ActionId!="operator-"+step.ToString(CultureInfo.InvariantCulture) ||
                c.Parameters?.Count!=2 || !c.Parameters.TryGetValue("decision",out decision) ||
                (decision!="abandon" && decision!="surrender") ||
                !c.Parameters.TryGetValue("battleGuid",out var id) ||
                !ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out battle) ||
                battle==0 || battle.ToString(CultureInfo.InvariantCulture)!=id)return false;
            action=c.ActionId;
            return true;
        }
    }
}
