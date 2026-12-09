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
    static void FixedPair(Imports parsed,CompanyExportOptions company)
    {
        var pair=parsed.Special;
        Check(pair.Count==2 && pair.All(r=>r[1]=="22211201" && r[0]=="0" && r[2]=="应交增值税" && r[6]=="" && r[7]=="2" && r[8]==null),"saved default names, supplier, NULL credit and metadata in separate special batch");
        var main=pair.Single(r=>r[5]==company.OverseasType);var secondary=pair.Single(r=>r[5]==company.SecondaryOverseasType);
        Check(main[3]=="21060101" && main[4]=="GST-input","primary GST default");
        Check(secondary[3]=="2221010101" && secondary[4]=="成本进项","secondary GST default overrides ordinary secondary mapping");
    }
    static void Reject(Action action,string name){bool bad=false;try{action();}catch(InvalidDataException){bad=true;}Check(bad,name);}
    public static void Run()
    {
        var company=new CompanyExportOptions("Demo","090102","Demo","AUD");
        var preview=new List<MappingRow>{Row("1001")};
        string sql=MappingEngine.Sql(preview,"DemoDB",company);var missing=ReadRows(sql);FixedPair(missing,company);
        Check(missing.Normal.Count==2 && preview.Count==1 && preview[0].FeeNoOverseas=="EXCEL","SQL-only supplementation preserves preview");
        var plan=CompanySubjectRules.Prepare(preview,company);
        Check(plan.TotalCount==4 && plan.ExcelRows.Count==2 && plan.SubjectRows.Count==2,"export count splits ordinary and special subjects");
        Check(sql.IndexOf("    -- 科目特例",StringComparison.Ordinal)>sql.IndexOf("SET @inserted = @@ROWCOUNT;",StringComparison.Ordinal) && sql.IndexOf("SET @subjectInserted = @@ROWCOUNT;",StringComparison.Ordinal)<sql.IndexOf("COMMIT TRANSACTION",StringComparison.Ordinal),"separate special insertion after ordinary subjects within same transaction");
        Check(sql.Contains("@subjectInserted AS [科目特例新增条数]") && sql.Contains("@subjectExpected-@subjectInserted AS [科目特例跳过条数]") && sql.Contains("@subjectExpected AS [科目特例总条数]") && sql.Contains("@expected+@subjectExpected AS [全部科目数据条数]"),"independent special counters and combined total");
        Check(sql.Contains("INNER JOIN @SubjectImport AS i ON") && sql.Contains("FROM @SubjectExisting GROUP BY") && sql.Contains("FROM @SubjectImport AS i INNER JOIN @SubjectExisting AS e") && sql.Contains("WHERE NOT EXISTS (SELECT 1 FROM @SubjectExisting AS e"),"special batch preserves existing duplicate, conflict and idempotent skip guards");
        var existing=new List<MappingRow>{Row("22211201"),Row("1001")};
        var custom=new Dictionary<string,string>{{"22211201","1"}};
        var present=ReadRows(MappingEngine.Sql(existing,"DemoDB",company,custom));FixedPair(present,company);
        Check(present.Normal.Count==2 && present.Normal.All(r=>r[1]=="1001") && CompanySubjectRules.Prepare(existing,company).TotalCount==4,"overlapping Excel keys reserved for special batch with no duplicate insertion");
        Check(existing[0].FeeName=="Existing domestic name" && existing[0].FeeNoOverseas=="EXCEL" && existing[0].CustomerType=="1" && existing[0].CreditDebitType=="9" && existing[0].Memo=="keep","special configuration overrides global customer rules without mutating UI/Excel data");
        var allSpecial=ReadRows(MappingEngine.Sql(new List<MappingRow>{Row("22211201")},"DemoDB",company));
        Check(allSpecial.Normal.Count==0 && allSpecial.Special.Count==2,"valid SQL when all ordinary subjects are reserved by exceptions");
        foreach(string code in new[]{"090103","90102","","0901020","0090102","090102@01"})
        {
            var other=new CompanyExportOptions("Demo",code,"Demo","AUD");
            string otherSql=MappingEngine.Sql(new List<MappingRow>{Row("22211201")},"DemoDB",other);var normal=ReadRows(otherSql);
            Check(normal.Normal.Count==2 && normal.Normal.Single(r=>r[5]==other.OverseasType)[3]=="EXCEL" && normal.Normal.Single(r=>r[5]==other.SecondaryOverseasType)[3]=="22211201" && normal.Normal.All(r=>r[4]=="Excel overseas name" && r[7]=="1" && r[8]=="9"),"other company retains ordinary mappings: "+code);
            Check(normal.Special.Count==0 && !otherSql.Contains("    -- 科目特例") && !otherSql.Contains("@SubjectImport") && !otherSql.Contains("GST-input") && !otherSql.Contains("21060101"),"no special SQL or data leaked to unmatched company: "+code);
        }
        var nonAud=new CompanyExportOptions("Demo","090102","Demo","VND",false);var nonAudSource=new List<MappingRow>{Row("1001")};nonAudSource[0].OverseasType=nonAud.OverseasType;
        FixedPair(ReadRows(MappingEngine.Sql(nonAudSource,"DemoDB",nonAud)),nonAud);
        FixedPair(ReadRows(MappingEngine.Sql(new List<MappingRow>(),"DemoDB",company)),company);
        var one=CompanySubjectRules.Defaults.Take(1).ToList();one[0].FeeNo="1001";one[0].FeeName="Domestic O'Brien";one[0].FeeNoOverseas="00001";one[0].FeeNameOverseas="Overseas @Import O'Brien";one[0].CustomerType="1";
        var oneSql=MappingEngine.Sql(preview,"DemoDB",company,null,one);var oneParsed=ReadRows(oneSql);
        Check(oneParsed.Normal.Count==1 && oneParsed.Normal[0][5]==company.SecondaryOverseasType && oneParsed.Normal[0][3]=="1001","primary-only override leaves secondary ordinary Excel mapping unchanged");
        Check(oneParsed.Special.Single()[2]=="Domestic O'Brien" && oneParsed.Special.Single()[3]=="00001" && oneParsed.Special.Single()[4]=="Overseas @Import O'Brien" && oneParsed.Special.Single()[7]=="1","saved names, leading zeros and SQL quoting preserved");
        one[0].AccountType="@02";var secondaryOnly=ReadRows(MappingEngine.Sql(preview,"DemoDB",company,null,one));
        Check(secondaryOnly.Normal.Single()[5]==company.OverseasType && secondaryOnly.Normal.Single()[3]=="EXCEL" && secondaryOnly.Special.Single()[5]==company.SecondaryOverseasType,"secondary-only override leaves main Excel mapping unchanged");
        one[0].FeeNo="112202";var fixedCredit=ReadRows(MappingEngine.Sql(preview,"DemoDB",company,null,one));
        Check(fixedCredit.Special.Single()[8]==null,"configured subject CreditDebitType stays NULL even for ordinary fixed credit code");
        var empty=ReadRows(MappingEngine.Sql(preview,"DemoDB",company,null,new SubjectRule[0]));
        Check(empty.Normal.Count==2 && empty.Special.Count==0,"explicit empty settings disable initial subject defaults");
        Reject(()=>CompanySubjectRules.Validate(new[]{one[0],one[0]}),"duplicate composite subject key rejected");
        foreach(var alter in new Action<SubjectRule>[] {r=>r.CompanyCode="",r=>r.CompanyCode=new string('1',18),r=>r.AccountType="@010",r=>r.CustomerType="0",r=>r.FeeNo=" ",r=>r.FeeNoOverseas=new string('1',21),r=>r.FeeName="",r=>r.FeeNameOverseas="\n"})
        {var invalid=one[0].Copy();alter(invalid);Reject(()=>CompanySubjectRules.Validate(new[]{invalid}),"invalid subject configuration rejected");}
        var directory=Path.Combine(Path.GetTempPath(),"subject-rules-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            string path=Path.Combine(directory,"subject-rules.xml");
            Check(CompanySubjectRules.Load(path).Count==2,"missing settings initialize previous company-specific defaults");
            var saved=CompanySubjectRules.Defaults;var other=one[0].Copy();other.CompanyCode="000123";saved.Add(other);
            CompanySubjectRules.Save(path,saved);var loaded=CompanySubjectRules.Load(path);
            Check(loaded.Count==3 && loaded.Count(r=>r.CompanyCode=="090102")==2 && loaded.Single(r=>r.CompanyCode=="000123").FeeNoOverseas=="00001","local XML persists multiple companies and textual zeros");
            Check(System.Xml.Linq.XDocument.Load(path).Root.Elements("Company").Count()==2,"local records grouped by company");
            var otherCompany=new CompanyExportOptions("Demo","000123","Other","AUD");
            var otherBatch=ReadRows(MappingEngine.Sql(preview,"DemoDB",otherCompany,null,loaded));
            Check(otherBatch.Special.Count==1 && otherBatch.Special[0][1]==other.FeeNo && !otherBatch.Special.Any(r=>r[1]=="22211201"),"switching companies uses only matching saved rules");
            Check(CompanySubjectRules.Load(path).Count==3,"company switches and exports never clear persisted records");
            saved[0].FeeNameOverseas="Edited";CompanySubjectRules.Save(path,saved);Check(CompanySubjectRules.Load(path)[0].FeeNameOverseas=="Edited","existing configuration atomically replaced on edit");
            string before=File.ReadAllText(path);Reject(()=>CompanySubjectRules.Save(path,new[]{saved[0],saved[0]}),"invalid save rejected before touching file");
            Check(File.ReadAllText(path)==before && Directory.GetFiles(directory,"*.tmp").Length==0,"failed save preserves previous configuration and leaves no temp files");
            CompanySubjectRules.Save(path,new SubjectRule[0]);Check(CompanySubjectRules.Load(path).Count==0,"saved empty configuration does not resurrect deleted defaults");
            File.WriteAllText(path,"<Wrong/>");Reject(()=>CompanySubjectRules.Load(path),"wrong XML root fails visibly");
            File.WriteAllText(path,"<SubjectRules><Company code='090102'/><Company code='090102'/></SubjectRules>");Reject(()=>CompanySubjectRules.Load(path),"duplicate company groups rejected");
            File.WriteAllText(path,"<SubjectRules><Typo/></SubjectRules>");Reject(()=>CompanySubjectRules.Load(path),"unknown XML nodes rejected instead of silently dropping settings");
        }
        finally{Directory.Delete(directory,true);}
    }
}
