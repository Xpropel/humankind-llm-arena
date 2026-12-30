using System.Text.Json;

internal sealed partial class Trial
{
    static void DefinitionEraReceiptControls(Func<string,string,string,DefinitionResult> read,Action<bool> check)
    {
        const string star="Fame_EraStar_A",delta="Fame_EraStar_OtherDelta",basis="Fame_EraStar_SeparateBase";
        const string page="[Definition page 1/1]\n";
        const string meta="Orientation Farmer | Orientation bonus yes | Factor 1.5 | MaxFame basis 120";
        const string refs="Threshold base "+basis+" | L1 formula "+delta+" | L2 formula Delta_2";
        const string observation="Exact star level 1/2 | Score 18 | Next 24 | Goals L1 12, L2 24 | Earned L1 T7 Fame 30 | Current L2 Fame 45";
        const string card="Era Star rule "+star+" [public rules T19 F77]\n"+meta+"\n"+refs+"\n"+EraReceiptBasis+
            "\nPlayer E2 T19 F72 | "+observation+"\n"+EraReceiptHelp;
        const string direct=page+card;
        const string group=direct+"\n"+EraReceiptGroup+"\nBase = BaseA + 1\nL1, L2 increment = Pop * 2";
        string Formula(string key,string slot)=>page+"Public objective formula "+key+" | "+slot+" for "+star+
            "\nExpression (unevaluated) Pop * 2\n"+EraReceiptFormula+"\n"+card;
        string args(string key)=>JsonSerializer.Serialize(new{definitionType="era",definitionName=key});
        string Inspect(string body,string key,string? target=null)=>read(body,args(key),target??"era:"+key).Object;
        string f=Formula(delta,"L1 threshold increment"),b=Formula(basis,"threshold base");
        bool FormulaOk(string body)=>Inspect(body,delta)=="FormulaAndOwner";
        bool StarOk(string body)=>Inspect(body,star)=="EraRuleHeader";
        check(FormulaOk(f)); check(Inspect(b,basis)=="FormulaAndOwner");
        check(StarOk(direct));check(StarOk(group));check(StarOk(direct.Replace(observation,EraReceiptEmpty)));
        check(StarOk(group.Replace("L1, L2 increment = Pop * 2","L1 increment = Pop * 2\nL2 increment = Pop * 3")));
        check(StarOk(direct.Replace("L2 formula Delta_2","L2 delta -2.5")));
        check(StarOk(direct.Replace(observation,"Exact star level 0/2 | Score unknown | Next unknown | Current L1 Fame unknown")));
        check(StarOk(direct.Replace(observation,"Exact star level 2/2 | Score 45 | Next complete | Earned Fame unknown")));
        check(StarOk(direct.Replace("\n","\r\n")));
        foreach(string key in new[]{star,delta,basis}){
            string text=key==star?direct:key==delta?f:b;
            string valid=key==star?"EraRuleHeader":"FormulaAndOwner";
            check(Inspect(text.Replace("F77","F72"),key)==valid);
            check(Inspect(text.Replace("F77","F71"),key)=="RuleClockBehind");
            check(Inspect(text,key,"era:Other")=="Conflict");
            check(Inspect(text.Replace("T19 F77","T18 F77"),key)=="Conflict");
            check(Inspect(text.Replace("T19 F72","T18 F72"),key)=="Conflict");
            foreach(var changed in new[]{
                text.Replace("F77","F077"),text.Replace("F77","F2147483648"),
                text.Replace("F72","F71"),text.Replace("E2","E1"),text.Replace("Player","Person"),
                text.Replace("rule "+star,"rule Fame_EraStar_B"),text.Replace("L2 formula","L3 formula"),
                text.Replace("basis 120","basis -1"),text.Replace("Factor 1.5","Factor NaN"),
                text.Replace("1/2","1/3"),text.Replace("Next 24","Next 25"),text.Replace("T7","T20"),
                text.Replace("Current L2","Current L1"),text.Replace(observation,"partial"),
                text.Replace(EraReceiptBasis,"partial"),text.Replace(EraReceiptHelp,""),
                text.Replace(page,"[Definition page 1/2 | next page=2]\n"),
                text.Replace(page,page+"Extra\n"),text+"\nPlayer E2 T19 F72 | other",text+"\n"+card,
                text+"\n- Type=other",text+"\nPublic objective formula X",text+"\nEra Star rule X"})
                check(Inspect(changed,key)!=valid);
        }
        foreach(var bad in new[]{
            f.Replace("L1 threshold","L0 threshold"), f.Replace("L1 threshold","L2 threshold"),
            f.Replace("L1 threshold increment","threshold base"),f.Replace("for "+star,"for Fame_EraStar_B"),
            f.Replace("L1 formula "+delta,"L1 formula Alternate"),f.Replace("L1 formula "+delta,"L1 delta 8"),
            f.Replace("L2 formula Delta_2","L2 formula "+delta),f.Replace("base "+basis,"base "+delta),
            f.Replace("formula "+delta+" | L1 threshold","formula Alternate | L1 threshold"),
            f.Replace("Expression (unevaluated)","Observed"),f.Replace("Pop * 2","[sample]"),
            f.Replace(EraReceiptFormula,"other"),f.Replace(EraReceiptFormula,EraReceiptFormula+" wrong")})check(!FormulaOk(bad));
        check(Inspect(b.Replace("Threshold base "+basis,"Threshold base Other"),basis)!="FormulaAndOwner");
        check(Inspect(f,delta,"era:"+star)!="FormulaAndOwner");
        foreach(var bad in new[]{group.Replace("L1, L2","L2, L1"),group.Replace("L1, L2","L1, L1"),
            group.Replace("L1, L2","L1"),group.Replace("L1, L2","L1, L3"),
            group.Replace("L2 formula Delta_2","L2 delta 2"),group.Replace("Base = ","Base = [X]"),
            group.Replace("Pop * 2",""),group+"\nL1 increment = X",direct+"\n"+EraReceiptGroup})
            check(!StarOk(bad));
    }
}
