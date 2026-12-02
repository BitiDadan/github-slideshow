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
        public readonly List<ScalarExpression[]> Rows=new List<ScalarExpression[]>();
        public override void ExplicitVisit(InsertStatement node)
        {
            var target=node.InsertSpecification.Target as VariableTableReference;
            if(target?.Variable.Name=="@Import")
                Rows.AddRange(((ValuesInsertSource)node.InsertSpecification.InsertSource).RowValues.Select(r=>r.ColumnValues.ToArray()));
            base.ExplicitVisit(node);
        }
    }
    static string Value(ScalarExpression expression)
    {if(expression is NullLiteral)return null;return ((Literal)expression).Value;}
    static List<string[]> ReadRows(string sql)
    {
        IList<ParseError> errors;var tree=new TSql120Parser(true).Parse(new StringReader(sql),out errors);
        Check(errors.Count==0,"company fixed subject SQL2014 syntax");
        var visitor=new Imports();tree.Accept(visitor);return visitor.Rows.Select(r=>r.Select(Value).ToArray()).ToList();
    }
    static MappingRow Row(string code){return new MappingRow{ExcelRow=7,FeeNo=code,FeeName="Existing domestic name",FeeNoOverseas="EXCEL",FeeNameOverseas="Excel overseas name",OverseasType="DemoAUD",CustomerType="1",CreditDebitType="9",Memo="keep"};}
    static void FixedPair(List<string[]> rows,CompanyExportOptions company,string domesticName)
    {
        var pair=rows.Where(r=>r[1]=="22211201").ToList();
        Check(pair.Count==2,"exactly one fixed subject per ledger");
        var main=pair.Single(r=>r[5]==company.OverseasType);var secondary=pair.Single(r=>r[5]==company.SecondaryOverseasType);
        Check(main[2]==domesticName && main[3]=="21060101" && main[4]=="GST-input" && main[7]=="2" && main[8]==null,"primary fixed GST mapping, supplier and SQL NULL credit/debit");
        Check(secondary[2]==domesticName && secondary[3]=="2221010101" && secondary[4]=="成本进项" && secondary[7]=="2" && secondary[8]==null,"secondary fixed mapping overrides normal domestic-code copy");
    }
    public static void Run()
    {
        var company=new CompanyExportOptions("Demo","090102","Demo","AUD");
        var preview=new List<MappingRow>{Row("1001")};
        var missing=ReadRows(MappingEngine.Sql(preview,"DemoDB",company));FixedPair(missing,company,"应交增值税");
        Check(missing.Count==4 && missing.Where(r=>r[1]=="22211201").All(r=>r[0]=="0" && r[6]==""),"missing Excel subject is supplemented and counted with synthetic row zero");
        Check(preview.Count==1 && preview[0].FeeNo=="1001" && preview[0].FeeNoOverseas=="EXCEL","missing-subject generation does not add rows to UI/Excel preview");
        Check(CompanySubjectRules.AdditionalPrimaryRows(preview,company)==1,"UI export count includes supplementary subject pair");
        var existing=new List<MappingRow>{Row("22211201"),Row("1001")};
        var custom=new Dictionary<string,string>{{"22211201","1"}};
        var present=ReadRows(MappingEngine.Sql(existing,"DemoDB",company,custom));FixedPair(present,company,"Existing domestic name");
        Check(present.Count==4 && CompanySubjectRules.AdditionalPrimaryRows(existing,company)==0,"existing Excel subject is replaced in SQL without duplicate count");
        Check(present.Where(r=>r[1]=="22211201").All(r=>r[0]=="7" && r[6]=="keep"),"existing source row metadata and unspecified memo are retained");
        Check(existing[0].FeeNoOverseas=="EXCEL" && existing[0].FeeNameOverseas=="Excel overseas name" && existing[0].CustomerType=="1" && existing[0].CreditDebitType=="9","fixed company SQL has higher priority than global customer rule without changing preview");
        existing[0].FeeName="";FixedPair(ReadRows(MappingEngine.Sql(existing,"DemoDB",company)),company,"应交增值税");
        foreach(string code in new[]{"090103","90102","","0901020"})
        {
            var other=new CompanyExportOptions("Demo",code,"Demo","AUD");
            var normal=ReadRows(MappingEngine.Sql(new List<MappingRow>{Row("22211201")},"DemoDB",other));
            Check(normal.Count==2 && normal.Single(r=>r[5]==other.OverseasType)[3]=="EXCEL" && normal.Single(r=>r[5]==other.SecondaryOverseasType)[3]=="22211201" && normal.All(r=>r[4]=="Excel overseas name" && r[7]=="1" && r[8]=="9"),"other company retains ordinary mappings: "+code);
            Check(CompanySubjectRules.AdditionalPrimaryRows(preview,other)==0,"other company does not receive synthetic subject: "+code);
        }
        var nonAud=new CompanyExportOptions("Demo","090102","Demo","VND",false);
        var nonAudSource=new List<MappingRow>{Row("1001")};nonAudSource[0].OverseasType=nonAud.OverseasType;
        FixedPair(ReadRows(MappingEngine.Sql(nonAudSource,"DemoDB",nonAud)),nonAud,"应交增值税");
        FixedPair(ReadRows(MappingEngine.Sql(new List<MappingRow>(),"DemoDB",company)),company,"应交增值税");
    }
}
