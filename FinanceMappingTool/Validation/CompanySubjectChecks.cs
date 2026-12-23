using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FinanceMappingTool;
using Microsoft.SqlServer.TransactSql.ScriptDom;

static class CompanySubjectChecks
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    sealed class Imports : TSqlFragmentVisitor
    {
        public readonly List<string[]> Normal = new List<string[]>(), Special = new List<string[]>();
        public override void ExplicitVisit(InsertStatement node)
        {
            var name=(node.InsertSpecification.Target as VariableTableReference)?.Variable.Name;
            if(name=="@Import" || name=="@SubjectImport")
                (name=="@Import"?Normal:Special).AddRange(((ValuesInsertSource)node.InsertSpecification.InsertSource).RowValues.Select(r=>r.ColumnValues.Select(Value).ToArray()));
            base.ExplicitVisit(node);
        }
    }
    static string Value(ScalarExpression expression){return expression is NullLiteral?null:((Literal)expression).Value;}
    static Imports ReadRows(string sql)
    {
        IList<ParseError> errors;var tree=new TSql120Parser(true).Parse(new StringReader(sql),out errors);
        Check(errors.Count==0,"subject exception SQL2014 syntax: "+string.Join(";",errors.Select(e=>e.Message)));
        var visitor=new Imports();tree.Accept(visitor);return visitor;
    }
    static MappingRow Row(string code){return new MappingRow{ExcelRow=7,FeeNo=code,FeeName="Existing domestic name",FeeNoOverseas="EXCEL",FeeNameOverseas="Excel overseas name",OverseasType="DemoAUD",CustomerType="1",CreditDebitType="9",Memo="keep"};}
    internal static List<SubjectRule> SamplePair => new List<SubjectRule> {
        new SubjectRule { CompanyCode="090102", AccountType="@01", FeeNo="22211201", FeeName="应交增值税", FeeNoOverseas="21060101", FeeNameOverseas="GST-input", CustomerType="2" },
        new SubjectRule { CompanyCode="090102", AccountType="@02", FeeNo="22211201", FeeName="应交增值税", FeeNoOverseas="2221010101", FeeNameOverseas="成本进项", CustomerType="2" }
    };
    static void FixedPair(Imports parsed,CompanyExportOptions company)
    {
        var pair=parsed.Special;
        Check(pair.Count==2 && pair.All(r=>r[1]=="22211201" && r[0]=="0" && r[2]=="应交增值税" && r[6]=="" && r[7]=="2" && r[8]==null),"saved custom names, supplier, NULL credit and metadata in separate special batch");
        var main=pair.Single(r=>r[5]==company.OverseasType);var secondary=pair.Single(r=>r[5]==company.SecondaryOverseasType);
        Check(main[3]=="21060101" && main[4]=="GST-input","configured primary GST");
        Check(secondary[3]=="2221010101" && secondary[4]=="成本进项","configured secondary GST overrides ordinary secondary mapping");
    }
    static void Reject(Action action,string name){bool bad=false;try{action();}catch(InvalidDataException){bad=true;}Check(bad,name);}
    public static void Run()
    {
        var company=new CompanyExportOptions("Demo","090102","Demo","AUD");
        foreach (var code in new[] { "090102", "90102", "000123" })
        {
            var subjects = new List<MappingRow> { Row("22211201"), Row("1001") };
            subjects[0].FeeNoOverseas = "001000";
            var same = new CompanyExportOptions("Demo", code, "Test", "AUD", sameLedgerCodes:true);
            var normal = new CompanyExportOptions("Demo", code, "Test", "AUD");
            var paired = ReadRows(MappingEngine.Sql(subjects, "DemoDB", same));
            Check(paired.Normal.Count == 4 && paired.Special.Count == 0 && subjects.All(r =>
                paired.Normal.Where(n => n[1] == r.FeeNo).All(n => n[3] == r.FeeNoOverseas && n[4] == r.FeeNameOverseas) &&
                paired.Normal.Where(n => n[1] == r.FeeNo).Select(n => n[5]).OrderBy(t => t).SequenceEqual(new[] {"DemoAUD","DemoAUD02"})),
                "checked uses both primary overseas codes with distinct ledger types and no preset: " + code);
            var separate = ReadRows(MappingEngine.Sql(subjects, "DemoDB", normal));
            Check(separate.Normal.Count == 4 && separate.Special.Count == 0 &&
                separate.Normal.Where(r => r[5] == "DemoAUD02").All(r => r[3] == r[1]) &&
                separate.Normal.Single(r => r[5] == "DemoAUD" && r[1] == "22211201")[3] == "001000" &&
                subjects[0].FeeNoOverseas == "001000", "unchecked restores domestic code and leaves preview intact: " + code);
            var absent = ReadRows(MappingEngine.Sql(new[] {Row("1001")}, "DemoDB", same));
            Check(absent.Normal.Count == 2 && absent.Normal.All(r => r[1] == "1001") && absent.Special.Count == 0,
                "no inferred subject when 22211201 missing from Excel: " + code);
        }
        var linked = new CompanyExportOptions("Demo","090102","Demo","AUD",sameLedgerCodes:true);
        var overrides = SamplePair;
        var extra = overrides[0].Copy();
        extra.FeeNo = "999999";
        overrides.Add(extra);
        var source = new[] { Row("22211201") };
        var linkedSql = MappingEngine.Sql(source, "DemoDB", linked, subjectRules:overrides);
        var linkedBatch = ReadRows(linkedSql);
        Check(linkedBatch.Normal.Count == 2 && linkedBatch.Normal.All(r => r[1]=="22211201" && r[3]=="EXCEL" &&
            r[4]=="Excel overseas name" && r[7]=="1" && r[8]=="9") && linkedBatch.Special.Count == 0 &&
            !linkedSql.Contains("@SubjectImport") && !linkedSql.Contains("999999") && !linkedSql.Contains("GST-input"),
            "checked ignores both ledger overrides and supplemental subjects, preserving preview fields");
        var normalAgain = ReadRows(MappingEngine.Sql(source,"DemoDB",company,subjectRules:overrides));
        Check(normalAgain.Special.Count==3 && normalAgain.Normal.Count==0 && overrides[1].FeeNoOverseas=="2221010101",
            "unchecking restores matching manual rules without changing original configuration");
        var ignoredRule = new SubjectRule { CompanyCode = "090102" };
        Check(CompanySubjectRules.Prepare(source,linked,subjectRules:new[]{ ignoredRule }).SubjectRows.Count == 0,
            "disabled special rules are never evaluated");
        Reject(()=>CompanySubjectRules.Prepare(Array.Empty<MappingRow>(),linked,subjectRules:overrides),
            "checked cannot create an export from exceptions alone");
        var preview=new List<MappingRow>{Row("1001")};
        string sql=MappingEngine.Sql(preview,"DemoDB",company,subjectRules:SamplePair);var missing=ReadRows(sql);FixedPair(missing,company);
        Check(missing.Normal.Count==2 && preview.Count==1 && preview[0].FeeNoOverseas=="EXCEL","SQL-only supplementation preserves preview");
        var plan=CompanySubjectRules.Prepare(preview,company,subjectRules:SamplePair);
        Check(plan.TotalCount==4 && plan.ExcelRows.Count==2 && plan.SubjectRows.Count==2,"export count splits ordinary and special subjects");
        Check(sql.IndexOf("    -- 科目特例",StringComparison.Ordinal)>sql.IndexOf("SET @inserted = @@ROWCOUNT;",StringComparison.Ordinal) && sql.IndexOf("SET @subjectInserted = @@ROWCOUNT;",StringComparison.Ordinal)<sql.IndexOf("COMMIT TRANSACTION",StringComparison.Ordinal),"separate special insertion after ordinary subjects within same transaction");
        Check(sql.Contains("@subjectInserted AS [科目特例新增条数]") && sql.Contains("@subjectExpected-@subjectInserted AS [科目特例跳过条数]") && sql.Contains("@subjectExpected AS [科目特例总条数]") && sql.Contains("@expected+@subjectExpected AS [全部科目数据条数]"),"independent special counters and combined total");
        Check(sql.Contains("INNER JOIN @SubjectImport AS i ON") && sql.Contains("FROM @SubjectExisting GROUP BY") && sql.Contains("FROM @SubjectImport AS i INNER JOIN @SubjectExisting AS e") && sql.Contains("WHERE NOT EXISTS (SELECT 1 FROM @SubjectExisting AS e"),"special batch preserves existing duplicate, conflict and idempotent skip guards");
        var existing=new List<MappingRow>{Row("22211201"),Row("1001")};
        var custom=new Dictionary<string,string>{{"22211201","1"}};
        var present=ReadRows(MappingEngine.Sql(existing,"DemoDB",company,custom,subjectRules:SamplePair));FixedPair(present,company);
        Check(present.Normal.Count==2 && present.Normal.All(r=>r[1]=="1001") && CompanySubjectRules.Prepare(existing,company,subjectRules:SamplePair).TotalCount==4,"overlapping Excel keys reserved for special batch with no duplicate insertion");
        Check(existing[0].FeeName=="Existing domestic name" && existing[0].FeeNoOverseas=="EXCEL" && existing[0].CustomerType=="1" && existing[0].CreditDebitType=="9" && existing[0].Memo=="keep","special configuration overrides global customer rules without mutating UI/Excel data");
        var allSpecial=ReadRows(MappingEngine.Sql(new List<MappingRow>{Row("22211201")},"DemoDB",company,subjectRules:SamplePair));
        Check(allSpecial.Normal.Count==0 && allSpecial.Special.Count==2,"valid SQL when all ordinary subjects are reserved by exceptions");
        foreach(string code in new[]{"090103","90102","","0901020","0090102","090102@01"})
        {
            var other=new CompanyExportOptions("Demo",code,"Demo","AUD");
            string otherSql=MappingEngine.Sql(new List<MappingRow>{Row("22211201")},"DemoDB",other,subjectRules:SamplePair);var normal=ReadRows(otherSql);
            Check(normal.Normal.Count==2 && normal.Normal.Single(r=>r[5]==other.OverseasType)[3]=="EXCEL" && normal.Normal.Single(r=>r[5]==other.SecondaryOverseasType)[3]=="22211201" && normal.Normal.All(r=>r[4]=="Excel overseas name" && r[7]=="1" && r[8]=="9"),"other company retains ordinary mappings: "+code);
            Check(normal.Special.Count==0 && !otherSql.Contains("    -- 科目特例") && !otherSql.Contains("@SubjectImport") && !otherSql.Contains("GST-input") && !otherSql.Contains("21060101"),"no special SQL or data leaked to unmatched company: "+code);
        }
        var nonAud=new CompanyExportOptions("Demo","090102","Demo","VND",false);var nonAudSource=new List<MappingRow>{Row("1001")};nonAudSource[0].OverseasType=nonAud.OverseasType;
        FixedPair(ReadRows(MappingEngine.Sql(nonAudSource,"DemoDB",nonAud,subjectRules:SamplePair)),nonAud);
        FixedPair(ReadRows(MappingEngine.Sql(new List<MappingRow>(),"DemoDB",company,subjectRules:SamplePair)),company);
        var one=SamplePair.Take(1).ToList();one[0].FeeNo="1001";one[0].FeeName="Domestic O'Brien";one[0].FeeNoOverseas="00001";one[0].FeeNameOverseas="Overseas @Import O'Brien";one[0].CustomerType="1";
        var oneSql=MappingEngine.Sql(preview,"DemoDB",company,null,one);var oneParsed=ReadRows(oneSql);
        Check(oneParsed.Normal.Count==1 && oneParsed.Normal[0][5]==company.SecondaryOverseasType && oneParsed.Normal[0][3]=="1001","primary-only override leaves secondary ordinary Excel mapping unchanged");
        Check(oneParsed.Special.Single()[2]=="Domestic O'Brien" && oneParsed.Special.Single()[3]=="00001" && oneParsed.Special.Single()[4]=="Overseas @Import O'Brien" && oneParsed.Special.Single()[7]=="1","saved names, leading zeros and SQL quoting preserved");
        one[0].AccountType="@02";var secondaryOnly=ReadRows(MappingEngine.Sql(preview,"DemoDB",company,null,one));
        Check(secondaryOnly.Normal.Single()[5]==company.OverseasType && secondaryOnly.Normal.Single()[3]=="EXCEL" && secondaryOnly.Special.Single()[5]==company.SecondaryOverseasType,"secondary-only override leaves main Excel mapping unchanged");
        one[0].FeeNo="112202";var fixedCredit=ReadRows(MappingEngine.Sql(preview,"DemoDB",company,null,one));
        Check(fixedCredit.Special.Single()[8]==null,"configured subject CreditDebitType stays NULL even for ordinary fixed credit code");
        var fixedRules = SamplePair;
        foreach (var rule in fixedRules) rule.FeeNo = "660303";
        var fixedBoth = ReadRows(MappingEngine.Sql(preview,"DemoDB",company,subjectRules:fixedRules));
        Check(fixedBoth.Special.Count == 2 && fixedBoth.Special.All(r => r[1] == "660303" && r[8] == "4"),
            "660303 forces 4 for both manually configured ledger rows even without an Excel row");
        var empty=ReadRows(MappingEngine.Sql(preview,"DemoDB",company,null,new SubjectRule[0]));
        Check(empty.Normal.Count==2 && empty.Special.Count==0,"explicit empty settings apply no rules");
        Reject(()=>CompanySubjectRules.Validate(new[]{one[0],one[0]}),"duplicate composite subject key rejected");
        foreach(var alter in new Action<SubjectRule>[] {r=>r.CompanyCode="",r=>r.CompanyCode=new string('1',18),r=>r.AccountType="@010",r=>r.CustomerType="0",r=>r.FeeNo=" ",r=>r.FeeNoOverseas=new string('1',21),r=>r.FeeName="",r=>r.FeeNameOverseas="\n"})
        {var invalid=one[0].Copy();alter(invalid);Reject(()=>CompanySubjectRules.Validate(new[]{invalid}),"invalid subject configuration rejected");}
        var directory=Path.Combine(Path.GetTempPath(),"subject-rules-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            string path=Path.Combine(directory,"subject-rules.xml");
            Check(CompanySubjectRules.Load(path).Count==0,"no built-in subject rules for a fresh installation");
            var saved=SamplePair;var other=one[0].Copy();other.CompanyCode="000123";saved.Add(other);
            CompanySubjectRules.Save(path,saved);var loaded=CompanySubjectRules.Load(path);
            var legacy=System.Xml.Linq.XDocument.Load(path);
            legacy.Root.Attribute("version").Remove();
            legacy.Save(path);
            var legacyText=File.ReadAllText(path);
            Check(CompanySubjectRules.Load(path).Single().CompanyCode=="000123" && File.ReadAllText(path)==legacyText,
                "legacy defaults ignored on load without changing the original file or unrelated rules");
            legacy.Root.Descendants("Rule").First().SetAttributeValue("overseas","CUSTOM");
            legacy.Save(path);
            var migrated=CompanySubjectRules.Load(path);
            Check(migrated.Count==2 && migrated.Any(r=>r.FeeNoOverseas=="CUSTOM"),"edited legacy row preserved");
            CompanySubjectRules.Save(path,saved);
            Check(loaded.Count==3 && loaded.Count(r=>r.CompanyCode=="090102")==2 && loaded.Single(r=>r.CompanyCode=="000123").FeeNoOverseas=="00001","local XML persists multiple companies and textual zeros");
            Check(System.Xml.Linq.XDocument.Load(path).Root.Elements("Company").Count()==2,"local records grouped by company");
            var otherCompany=new CompanyExportOptions("Demo","000123","Other","AUD");
            string savedXml = File.ReadAllText(path);
            Check(CompanySubjectRules.LoadForExport(path,linked).Count==0, "checked company skips saved rules");
            var otherBatch=ReadRows(MappingEngine.Sql(preview,"DemoDB",otherCompany,null,CompanySubjectRules.LoadForExport(path,otherCompany)));
            Check(savedXml==File.ReadAllText(path) && CompanySubjectRules.LoadForExport(path,company).Count==3,
                "switch to another company keeps all saved rules unchanged");
            Check(otherBatch.Special.Count==1 && otherBatch.Special[0][1]==other.FeeNo && !otherBatch.Special.Any(r=>r[1]=="22211201"),"switching companies uses only matching saved rules");
            Check(CompanySubjectRules.Load(path).Count==3,"company switches and exports never clear persisted records");
            saved[0].FeeNameOverseas="Edited";CompanySubjectRules.Save(path,saved);Check(CompanySubjectRules.Load(path)[0].FeeNameOverseas=="Edited","existing configuration atomically replaced on edit");
            string before=File.ReadAllText(path);Reject(()=>CompanySubjectRules.Save(path,new[]{saved[0],saved[0]}),"invalid save rejected before touching file");
            Check(File.ReadAllText(path)==before && Directory.GetFiles(directory,"*.tmp").Length==0,"failed save preserves previous configuration and leaves no temp files");
            CompanySubjectRules.Save(path,new SubjectRule[0]);Check(CompanySubjectRules.Load(path).Count==0,"saved empty configuration does not resurrect deleted defaults");
            File.WriteAllText(path,"<Wrong/>");
            Check(CompanySubjectRules.LoadForExport(path,linked).Count==0, "checked skips even a malformed subject file");
            Reject(()=>CompanySubjectRules.Load(path),"wrong XML root fails visibly");
            File.WriteAllText(path,"<SubjectRules><Company code='090102'/><Company code='090102'/></SubjectRules>");Reject(()=>CompanySubjectRules.Load(path),"duplicate company groups rejected");
            File.WriteAllText(path,"<SubjectRules><Typo/></SubjectRules>");Reject(()=>CompanySubjectRules.Load(path),"unknown XML nodes rejected instead of silently dropping settings");
        }
        finally{Directory.Delete(directory,true);}
    }
}
