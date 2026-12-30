using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Text;

// Offline provenance only. A type reference, a constructor and a post are
// different evidence. None alone proves a button is usable for a given player.
internal static partial class NativeRoutes
{
    private const string Prefix="Amplitude.Mercury.";
    private const string Order=Prefix+"Interop.Order", Request=Prefix+"Interop.Request";
    private sealed record Entry(string Name,string Kind)
    {
        public SortedSet<string> BridgeNew = new(), BridgePosts = new(), BridgeReads = new(),
            Ui = new(), Cursor = new(), Debug = new(), Brain = new(), Other = new(),
            UiRefs = new(), Validate = new(), Process = new(), Evaluate = new();
        // A UI namespace is not a permission. Keep the original sites and add
        // independent branch evidence at the individual constructor offset.
        public SortedSet<string> GodOnly = new(), DebugMethods = new(), AsyncMapper = new();
        public bool EditorOrder => Name.StartsWith("EditorOrder",StringComparison.Ordinal);
        public IEnumerable<string> OtherUiSites => Ui.Concat(Cursor).Except(GodOnly).Except(DebugMethods);
        public bool OnlyGodSites => Ui.Count+Cursor.Count>0 && Ui.Count+Cursor.Count==GodOnly.Count;
        public string Reason => Name=="RequestBattleReload" ? "系统重载可补发客户端回执、清战报并重载状态机，禁止作为只读查询" :
            EditorOrder ? "编辑器订单" :
            OnlyGodSites ? "当前界面构造点均要求上帝模式" :
            Ui.Count+Cursor.Count>0 && !OtherUiSites.Any() ? "仅见受限分支或调试方法，需复核" :
            AsyncMapper.Count>0 && Ui.Count+Cursor.Count==0 ? "见异步提示查询，须回溯调用方" :
            (BridgeNew.Count>0,Ui.Count+Cursor.Count>0) switch
        {
            (true,true) => "桥与玩家端均有构造点",
            (false,true) => "仅见玩家端构造，核查是否有等效入口",
            (true,false) when Debug.Count>0 && Other.Count==0 => "仅见调试或编辑器构造，复核可见性",
            (true,false) => "暂未定位玩家端构造",
            _ => "未见两端直接构造"
        };
    }
    private static string Short(string text)=>text.Replace(Prefix,"",StringComparison.Ordinal);
    private static bool DebugType(string name)=>new[]{"FloatingWindow","Debug","Editor","Cheat","Testing","UnitTest","DevTool"}
        .Any(x=>name.Contains(x,StringComparison.OrdinalIgnoreCase));
    private static bool Presentation(string name)=>name.StartsWith("Presentation.",StringComparison.Ordinal) ||
        name.Contains("Cursor",StringComparison.Ordinal);
    private static string Name(TypeReference t)=>t.GetElementType().FullName;
    private static void Scan(ModuleDefinition module, Dictionary<string,Entry> entries, bool bridge)
    {
        bool isBrain=module.Name.Contains("AI.Brain",StringComparison.Ordinal);
        foreach(var type in module.GetTypes())
        {
            string owner=Short(type.FullName);
            bool debug=!bridge && DebugType(owner);
            bool ui=!bridge && !debug && (owner.StartsWith("UI.",StringComparison.Ordinal) ||
                owner.StartsWith("UserInterface.",StringComparison.Ordinal));
            bool cursor=!bridge && !debug && !ui && Presentation(owner);
            bool ai=!bridge && !debug && (isBrain || owner.StartsWith("AI.") ||
                owner.StartsWith("Interop.AI."));
            foreach(var method in type.Methods)
            {
                if(!method.HasBody)continue;
                string site=owner+"."+method.Name;
                if(!bridge && !debug)
                {
                    foreach(var p in method.Parameters)
                    {
                        if(!entries.TryGetValue(Name(p.ParameterType),out var row))continue;
                        if(method.Name.StartsWith("Validate",StringComparison.Ordinal))row.Validate.Add(site);
                        if(method.Name.StartsWith("Process",StringComparison.Ordinal))row.Process.Add(site);
                        if(method.Name.StartsWith("Evaluate",StringComparison.Ordinal))row.Evaluate.Add(site);
                    }
                }
                // A post may share a switch body with several constructors.
                // Keep method-level evidence separate from a dispatch receipt.
                bool post=bridge && method.Body.Instructions.Any(i=>i.Operand is MethodReference m &&
                    (m.Name is "PostAndWaitOrder" or "PostOrder"));
                HashSet<Instruction>? gated=null;
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var i in method.Body.Instructions)
                {
                    TypeReference? referenced=i.Operand switch
                    {
                        TypeReference t => t,
                        MemberReference r => r.DeclaringType,
                        _ => null
                    };
                    if(referenced==null || !entries.TryGetValue(Name(referenced),out var e))continue;
                    if(i.OpCode.Code is Code.Newobj or Code.Initobj)
                    {
                        string point=site+"@IL_"+i.Offset.ToString("X4");
                        if(bridge)
                        {
                            e.BridgeNew.Add(point);
                            if(post)e.BridgePosts.Add(site);
                        }
                        else if(debug)e.Debug.Add(point);
                        else if(ai)e.Brain.Add(point);
                        else if(ui)e.Ui.Add(point);
                        else if(cursor)e.Cursor.Add(point);
                        else e.Other.Add(point);
                        if (ui || cursor)
                        {
                            gated??=ExclusiveGodBranches(method);
                            if (gated.Contains(i))e.GodOnly.Add(point);
                            if (DebugType(method.Name))e.DebugMethods.Add(point);
                        }
                        if (!bridge && owner.StartsWith("EffectMapper.",StringComparison.Ordinal))e.AsyncMapper.Add(point);
                    }
                    if(!seen.Add(e.Name))continue;
                    if(bridge)e.BridgeReads.Add(site);
                    else if(ui || cursor)e.UiRefs.Add(site);
                }
            }
        }
    }

    private static void Write(string path,IEnumerable<Entry> rows)
    {
        static string Join(SortedSet<string> sites) => string.Join(" | ",sites);
        static string Csv(string input)
        {
            if(input.Length>0 && "=+-@".Contains(input[0]))input="'"+input;
            return "\""+input.Replace("\"","\"\"")+"\"";
        }
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var output=new StreamWriter(file,new UTF8Encoding(true));
        output.WriteLine("类型,原生类,静态证据,桥构造,同方法存在发单调用（非回执）,桥引用,玩家界面构造,光标或表现层构造,调试或编辑器构造,内置AI构造,其他构造,界面或光标引用,原生校验,原生处理,原生评估,编辑器订单,仅上帝模式可达的界面构造点,带调试标记的方法构造点,其他界面构造点（待核非权限）,效果提示异步构造点");
        foreach(var r in rows.OrderBy(x=>x.Kind,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal))
            output.WriteLine(string.Join(",",new[]{r.Kind,r.Name,r.Reason,Join(r.BridgeNew),Join(r.BridgePosts),
                Join(r.BridgeReads),Join(r.Ui),Join(r.Cursor),Join(r.Debug),Join(r.Brain),Join(r.Other),Join(r.UiRefs),
                Join(r.Validate),Join(r.Process),Join(r.Evaluate),r.EditorOrder.ToString(),Join(r.GodOnly),Join(r.DebugMethods),
                r.EditorOrder ? "" : string.Join(" | ",r.OtherUiSites),Join(r.AsyncMapper)}.Select(Csv)));
    }
    public static int Run(string root,string managed,string csv)
    {
        var modules=new List<ModuleDefinition>();
        try
        {
            string bridgePath=Path.Combine(root,"src/HumankindLLMBridge/bin/Release/net472/HumankindLLMBridge.dll");
            using var bridge=ModuleDefinition.ReadModule(bridgePath);
            foreach(var name in new[]{"Amplitude.Mercury.Firstpass","Amplitude.Mercury.Data","Assembly-CSharp",
                "Assembly-CSharp-firstpass","Amplitude.Mercury.AI.Brain"})
                modules.Add(ModuleDefinition.ReadModule(Path.Combine(managed,name+".dll")));
            var native=modules[0].GetTypes().ToDictionary(t=>t.FullName,StringComparer.Ordinal);
            string? Root(TypeDefinition type)
            {
                string? parent=type.BaseType?.FullName;
                var visited=new HashSet<string>(StringComparer.Ordinal);
                while(parent!=null && visited.Add(parent))
                {
                    if(parent is Order or Request)return parent;
                    if(!native.TryGetValue(parent,out var current))break;
                    parent=current.BaseType?.FullName;
                }
                return null;
            }
            var entries=new Dictionary<string,Entry>(StringComparer.Ordinal);
            foreach(var t in native.Values.Where(x=>!x.IsAbstract && !x.HasGenericParameters))
                if(Root(t) is {} parent)
                    entries.Add(t.FullName,new(t.Name,parent==Order?"Order":"Request"));
            if(!entries.ContainsKey(Prefix+"Interop.OrderEmpireReady") ||
               !entries.ContainsKey(Prefix+"Interop.RequestPathfindAsync"))
                throw new InvalidDataException("Game does not match the expected native namespaces.");
            Scan(bridge,entries,true);
            foreach(var module in modules) Scan(module,entries,false);
            Write(csv,entries.Values);
            foreach(var g in entries.Values.GroupBy(x=>x.Kind))
                Console.WriteLine($"{g.Key} native={g.Count()} bridgeCtor={g.Count(e=>e.BridgeNew.Count>0)} uiOrCursorCtor={g.Count(e=>e.Ui.Count+e.Cursor.Count>0)}");
            Console.WriteLine($"Editor order types={entries.Values.Count(e=>e.EditorOrder)} UI all GodMode-guarded={entries.Values.Count(e=>e.OnlyGodSites)} async effect mapper={entries.Values.Count(e=>e.AsyncMapper.Count>0)}");
            return 0;
        }
        catch(Exception ex) when (ex is IOException or InvalidDataException or BadImageFormatException or ArgumentException)
        {
            Console.Error.WriteLine("Could not map the specified game assemblies. "+ex.Message);
            return 4;
        }
        finally {foreach(var m in modules)m.Dispose();}
    }
}
