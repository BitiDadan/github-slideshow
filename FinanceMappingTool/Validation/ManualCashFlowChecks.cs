using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FinanceMappingTool;
using Microsoft.SqlServer.TransactSql.ScriptDom;

static class ManualCashFlowChecks
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Reject(Action action,string name){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,name);}
    static CashFlowRule Rule(string company,string ledger,string prefix)
    {var r=new CashFlowRule {CompanyCode=company,AccountType=ledger,Maps=CashFlowRules.EmptyMaps()};foreach(var m in r.Maps)m.Target=prefix+m.Source;return r;}
    sealed class AuxRows:TSqlFragmentVisitor
    {
        public readonly List<string[]> Rows=new List<string[]>();
        public override void ExplicitVisit(InsertStatement node)
        {
            var table=node.InsertSpecification.Target as NamedTableReference;
            if(table?.SchemaObject.BaseIdentifier.Value=="VoucherAuxiliaryRelation")
                Rows.AddRange(((ValuesInsertSource)node.InsertSpecification.InsertSource).RowValues.Select(r=>r.ColumnValues.Select(c=>((Literal)c).Value).ToArray()));
            base.ExplicitVisit(node);
        }
    }
    static List<string[]> Read(string sql)
    {
        IList<ParseError> errors;var tree=new TSql120Parser(true).Parse(new StringReader(sql),out errors);
        Check(errors.Count==0,"manual cash-flow SQL2014 syntax: "+string.Join(";",errors.Select(e=>e.Message)));
        var v=new AuxRows();tree.Accept(v);return v.Rows;
    }
    static string JsonFor(List<string[]> rows,string type){return rows.Single(r=>r[0]=="0007"&&r[5]==type)[4];}
    static void CheckJsonPaste()
    {
        var rows = CashFlowRules.EmptyMaps();
        string json = "[\n  {\n    \"key\": \"1111\",\n    \"value\": \"CFI-ID-01.01.01\"\n  },\n  {\n    \"key\": \"1121\",\n    \"value\": \"CFI-ID-01.02.01\"\n  },\n  {\n    \"key\": \"111310\",\n    \"value\": \"CFI-ID-01.01.02\"\n  },\n  {\n    \"key\": \"111313\",\n    \"value\": \"CFI-ID-01.01.02\"\n  },\n  {\n    \"key\": \"111314\",\n    \"value\": \"CFI-IFRS-01.01.03.11\"\n  },\n  {\n    \"key\": \"112410\",\n    \"value\": \"CFI-ID-01.02.04\"\n  },\n  {\n    \"key\": \"112413\",\n    \"value\": \"CFI-ID-01.02.04\"\n  },\n  {\n    \"key\": \"112414\",\n    \"value\": \"CFI-IFRS-01.02.04.12\"\n  }\n]";
        int count;
        var filled = CashFlowRules.FillFromJson(rows.AsEnumerable().Reverse(), json, out count);
        Check(count == 8 && filled.Select(r => r.Source).SequenceEqual(rows.Select(r => r.Source).Reverse()), "JSON paste matches all eight sample keys in current grid order");
        using (var expected = JsonDocument.Parse(json))
            Check(expected.RootElement.EnumerateArray().All(pair => filled.Single(r => r.Source == pair.GetProperty("key").GetString()).Target == pair.GetProperty("value").GetString()), "sample values fill by key, including duplicate targets");
        var partial = CashFlowRules.FillFromJson(filled, @"[{""value"":""0009"",""key"":""1111""}]", out count);
        Check(count == 1 && partial.Single(r => r.Source == "1111").Target == "0009" && partial.Take(7).Select(r=>r.Target).SequenceEqual(filled.Take(7).Select(r=>r.Target)), "partial paste preserves untouched targets and text zeros");
        foreach (var invalid in new[] { "", "{", "[]", "{}", "[true]", @"[{""key"":1111,""value"":""A""}]", @"[{""key"":""1111""}]", @"[{""key"":""1111"",""value"":"" ""}]", @"[{""key"":""1111"",""value"":""A""},{""key"":""01111"",""value"":""B""}]", @"[{""key"":""1111"",""value"":""A""},{""key"":""1111"",""value"":""B""}]" })
            Reject(() => CashFlowRules.FillFromJson(rows, invalid, out count), "invalid paste rejected as one batch");
        Check(rows.All(r => r.Target == ""), "original rows remain intact after a rejected paste or unconfirmed edits");
    }
    public static void Run()
    {
        CheckJsonPaste();
        var empty=CashFlowRules.EmptyMaps();
        Check(empty.Select(r=>r.Source).SequenceEqual(new[]{"1111","1121","111310","111313","111314","112410","112413","112414"})&&empty.All(r=>r.Target==""),"new maintenance page gets exact eight original codes and blank targets");
        empty[0].Target="edit";Check(CashFlowRules.EmptyMaps()[0].Target=="","default input rows never share mutable state");
        var main=Rule("090102","@01","MAIN-");var sub=Rule("090102","@02","SUB-");var other=Rule("000123","@01","OTHER-");
        var configs=new List<CashFlowRule>{main,sub,other};
        string original=CashFlowTemplate.Render("DemoIDR","DemoIDR02","IDR","SettleSnap");var originalRows=Read(original);
        string sql=CashFlowTemplate.Render("DemoIDR","DemoIDR02","IDR","SettleSnap","090102",configs);var rows=Read(sql);
        Check(JsonFor(rows,"DemoIDR")==CashFlowRules.Json(main)&&JsonFor(rows,"DemoIDR02")==CashFlowRules.Json(sub),"company and ledger independently select the main/sub cash-flow JSON");
        Check(rows.Count==18&&rows.Where(r=>r[0]!="0007").Select(r=>string.Join("\t",r)).SequenceEqual(originalRows.Where(r=>r[0]!="0007").Select(r=>string.Join("\t",r))),"manual cash-flow leaves all other auxiliary INSERT fields and row counts unchanged");
        Check(sql.Contains("IF EXISTS (SELECT 1 FROM [SettleSnap].[dbo].[VoucherAuxiliaryRelation]")&&sql.Contains("@cashFlowSkipped += 9")&&sql.Contains("collect freight charges "),"full database addresses, existence skips and English abstract spacing remain intact");
        using(var parsed=JsonDocument.Parse(JsonFor(rows,"DemoIDR")))
            Check(parsed.RootElement.GetArrayLength()==8&&parsed.RootElement[0].GetProperty("key").GetString()=="1111"&&parsed.RootElement[0].GetProperty("value").GetString()=="MAIN-1111","generated JSON has lowercase key/value fields and preserves configured order");
        foreach(string code in new[]{"90102","0090102","0901020","","090103"})
            Check(CashFlowTemplate.Render("DemoIDR","DemoIDR02","IDR","SettleSnap",code,configs)==original,"unmatched textual company gets original template: "+code);
        var mainOnly=Read(CashFlowTemplate.Render("DemoIDR","DemoIDR02","IDR","SettleSnap","090102",new[]{main}));
        Check(JsonFor(mainOnly,"DemoIDR")==CashFlowRules.Json(main)&&JsonFor(mainOnly,"DemoIDR02")==JsonFor(originalRows,"DemoIDR02"),"main-only custom mapping preserves original secondary JSON");
        var subOnly=Read(CashFlowTemplate.Render("DemoIDR","DemoIDR02","IDR","SettleSnap","090102",new[]{sub}));
        Check(JsonFor(subOnly,"DemoIDR")==JsonFor(originalRows,"DemoIDR")&&JsonFor(subOnly,"DemoIDR02")==CashFlowRules.Json(sub),"secondary-only custom mapping preserves original IFRS main JSON");
        foreach(string ledger in new[]{"@01","@02"})
        {
            var copy=CashFlowRules.CopyFrom(configs,"090102",ledger);
            Check(copy[0].Target==(ledger=="@01"?"MAIN-1111":"SUB-1111"),"copy matches selected ledger: "+ledger);
            copy[0].Target="EDITED";Check((ledger=="@01"?main:sub).Maps[0].Target!="EDITED","editing copied mappings never mutates the source company: "+ledger);
        }
        Reject(()=>CashFlowRules.CopyFrom(new[]{main},"090102","@02"),"copy refuses missing source ledger instead of using the other ledger");
        Reject(()=>CashFlowRules.CopyFrom(configs,"90102","@01"),"copy preserves source company leading zeros");
        Reject(()=>CashFlowRules.CopyFrom(configs,"","@01"),"copy requires source company code");
        var escaped=Rule("090102","@01","X");escaped.Maps[0].Source="0\"1\\2'";escaped.Maps[0].Target="A\"B\\C'{{CURRENCY}}{{AUXILIARY_TABLE}}";
        var escapedRows=Read(CashFlowTemplate.Render("Demo'Type","Demo'Type02","U'SD","Demo]DB","090102",new[]{escaped}));
        using(var parsed=JsonDocument.Parse(JsonFor(escapedRows,"Demo'Type")))
            Check(parsed.RootElement[0].GetProperty("key").GetString()==escaped.Maps[0].Source&&parsed.RootElement[0].GetProperty("value").GetString()==escaped.Maps[0].Target,"JSON quotes/backslashes, SQL quotes and placeholder-like code text round-trip unchanged");
        var inputs=new List<MappingRow>{new MappingRow{ExcelRow=2,FeeNo="1001",FeeName="Cash",FeeNoOverseas="1111",FeeNameOverseas="Cash",OverseasType="DemoIDR",CustomerType="1",Memo="",CreditDebitType=""}};
        var options=new CompanyExportOptions("Demo","090102","Company","IDR");var integrated=Read(MappingEngine.Sql(inputs,"Demo]DB",options,null,null,configs));
        Check(JsonFor(integrated,"DemoIDR")==CashFlowRules.Json(main)&&JsonFor(integrated,"DemoIDR02")==CashFlowRules.Json(sub)&&inputs.Count==1&&inputs[0].FeeNoOverseas=="1111","SQL export integrates manual mappings without changing preview data");
        foreach(var invalid in new Action<CashFlowRule>[] {r=>r.CompanyCode="",r=>r.CompanyCode=new string('1',18),r=>r.AccountType="@010",r=>r.Maps.Clear(),r=>r.Maps[0].Target="",r=>r.Maps[0].Source="a b",r=>r.Maps[0].Target="A\nB",r=>r.Maps.Add(r.Maps[0].Copy())})
        {var bad=main.Copy();invalid(bad);Reject(()=>CashFlowRules.Validate(new[]{bad}),"invalid or incomplete cash-flow settings rejected");}
        Reject(()=>CashFlowRules.Validate(new[]{main,main.Copy()}),"duplicate company/ledger settings rejected");
        var single=Rule("090102","@02","X");single.Maps=single.Maps.Take(1).ToList();Check(CashFlowRules.Validate(new[]{single}).Single().Maps.Count==1,"users can maintain a different number of mapping rows");
        string dir=Path.Combine(Path.GetTempPath(),"cash-flow-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            string file=Path.Combine(dir,"cash-flow-rules.xml");Check(CashFlowRules.Load(file).Count==0,"missing local file keeps built-in SQL defaults");
            CashFlowRules.Save(file,configs);var loaded=CashFlowRules.Load(file);
            Check(loaded.Count==3&&loaded.Count(r=>r.CompanyCode=="090102")==2&&loaded.Any(r=>r.CompanyCode=="000123"),"local file preserves all companies, leading zeros and both ledgers");
            Check(CashFlowRules.CopyFrom(loaded,"090102","@02")[0].Target=="SUB-1111","copy uses persisted ledger data after reload");
            var cloned=CashFlowRules.CopyFrom(loaded,"090102","@02");loaded.Add(new CashFlowRule{CompanyCode="000456",AccountType="@02",Maps=cloned});CashFlowRules.Save(file,loaded);
            Check(CashFlowRules.Load(file).Count==4&&CashFlowRules.CopyFrom(CashFlowRules.Load(file),"000456","@02")[0].Target=="SUB-1111","copied records can be saved for a separate destination company and ledger");
            loaded.RemoveAll(r=>r.CompanyCode=="090102"&&r.AccountType=="@01");CashFlowRules.Save(file,loaded);
            Check(CashFlowRules.Load(file).Count==3&&CashFlowRules.CopyFrom(CashFlowRules.Load(file),"090102","@02")[0].Target=="SUB-1111","restoring main defaults preserves secondary and other company settings");
            string before=File.ReadAllText(file);var invalid=main.Copy();invalid.Maps[0].Target="";Reject(()=>CashFlowRules.Save(file,new[]{invalid}),"invalid save fails before replacing the local file");
            Check(File.ReadAllText(file)==before&&Directory.GetFiles(dir,"*.tmp").Length==0,"failed save preserves configuration and leaves no temporary file");
            CashFlowRules.Save(file,new CashFlowRule[0]);Check(CashFlowRules.Load(file).Count==0,"clearing saved rules restores built-in defaults");
            foreach(string xml in new[]{"<Wrong/>","<CashFlowRules><Typo/></CashFlowRules>","<CashFlowRules><Company code='090102'/><Company code='090102'/></CashFlowRules>","<CashFlowRules><Company code='090102'><Ledger accountType='@01'><Bad/></Ledger></Company></CashFlowRules>"})
            {File.WriteAllText(file,xml);Reject(()=>CashFlowRules.Load(file),"malformed configuration fails visibly");}
        }
        finally{Directory.Delete(dir,true);}
    }
}
