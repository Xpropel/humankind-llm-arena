using System.Text.Json;

internal static partial class ReportOutput
{
    static readonly JsonSerializerOptions Format=new(){WriteIndented=true};

    internal static void Write(string target,object value)=>
        Publish(target,Guid.NewGuid(),stream=>WriteJson(stream,value));

    static void WriteJson(Stream stream,object value)=>JsonSerializer.Serialize(stream,value,Format);

    // An exclusive sibling keeps competing writers separate, including during close and rename.
    static string Pending(string target,Guid token)=>
        Path.Combine(Path.GetDirectoryName(target)!,$".{token:N}.pending");

    static void Publish(string target,Guid token,Action<Stream> write)
    {
        string pending=Pending(target,token);
        bool owned=false;
        string step="create";
        try
        {
            using(var stream=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                owned=true;
                step="write";
                write(stream);
            }
            step="commit";
            File.Move(pending,target,overwrite:true);
        }
        catch(Exception error)
        {
            if(owned)
            {
                try { File.Delete(pending); }
                catch(Exception cleanup)
                {
                    throw new InvalidDataException($"Report {step} and temporary file cleanup failed.",
                        new AggregateException(error,cleanup));
                }
            }
            throw new InvalidDataException($"Report {step} failed ({error.GetType().Name}).",error);
        }
    }
}
