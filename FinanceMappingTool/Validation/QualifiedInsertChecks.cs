using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FinanceMappingTool;
using Microsoft.SqlServer.TransactSql.ScriptDom;

static class QualifiedInsertChecks
{
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message); }
    sealed class Inserts : TSqlFragmentVisitor
    {
        public readonly List<SchemaObjectName> Physical = new List<SchemaObjectName>(), AllReferences = new List<SchemaObjectName>();
        public readonly List<string> Variables = new List<string>(), Literals = new List<string>();
        public override void ExplicitVisit(InsertStatement node)
        {
            if (node.InsertSpecification.Target is NamedTableReference table) Physical.Add(table.SchemaObject);
            else if (node.InsertSpecification.Target is VariableTableReference variable) Variables.Add(variable.Variable.Name);
            else throw new Exception("Unexpected INSERT target type");
            base.ExplicitVisit(node);
        }
        public override void ExplicitVisit(NamedTableReference node)
        { AllReferences.Add(node.SchemaObject); base.ExplicitVisit(node); }
        public override void ExplicitVisit(StringLiteral node) { Literals.Add(node.Value); base.ExplicitVisit(node); }
    }
    public static void Run()
    {
        const string payload = "INSERT INTO dbo.VoucherAuxiliaryRelation; FROM [dbo].[VoucherAuxiliaryRelation]; {{AUXILIARY_TABLE}} O'Brien";
        foreach (string database in new[] { "SettleSnap", "OtherDatabase", "Demo]DB", "财务数据库", "DB'Name", "DB{{PRIMARY_TYPE}}" })
        foreach (string companyCode in new[] { "090102", "60080305", "" })
        {
            var company = new CompanyExportOptions("Demo", companyCode, "Company", "AUD");
            var row = new MappingRow { ExcelRow=2, FeeNo="1001", FeeName=payload, FeeNoOverseas="1111", FeeNameOverseas="Cash",
                OverseasType=company.OverseasType, CustomerType="1", CreditDebitType="", Memo=payload };
            string sql = MappingEngine.Sql(new List<MappingRow> { row }, database, company, subjectRules: CompanySubjectChecks.SamplePair);
            IList<ParseError> errors;var tree = new TSql120Parser(true).Parse(new StringReader(sql), out errors);
            Check(errors.Count == 0, "qualified INSERT SQL2014 syntax: " + database + "/" + companyCode);
            var visitor = new Inserts();tree.Accept(visitor);
            Check(visitor.Physical.Count > 0 && visitor.Physical.All(t => t.Identifiers.Count == 3 && t.DatabaseIdentifier.Value == database && t.SchemaIdentifier.Value == "dbo"),
                "every physical INSERT uses exact UI database and dbo: " + database + "/" + companyCode);
            Check(visitor.AllReferences.Count > visitor.Physical.Count && visitor.AllReferences.All(t => t.Identifiers.Count == 3 && t.DatabaseIdentifier.Value == database && t.SchemaIdentifier.Value == "dbo"),
                "every physical read/existence/conflict check and INSERT uses the same UI database: " + database + "/" + companyCode);
            var expected = new List<string> { "VoucherTypeRelation", "VoucherAuxiliaryRelation", "VoucherAbstractRelation", "VoucherFeeRelation" };
            if (company.HasCompany) expected.AddRange(new[] { "VoucherCompanyRelation", "BaseCurrencyDefine" });
            Check(visitor.Physical.Select(t => t.BaseIdentifier.Value).Distinct().OrderBy(t=>t).SequenceEqual(expected.OrderBy(t=>t)),
                "all expected physical tables covered including company/currency when configured");
            Check(visitor.Variables.Contains("@Import") && visitor.Variables.Contains("@Existing") && visitor.Variables.All(v => v.StartsWith("@", StringComparison.Ordinal)), "table variable INSERT targets remain local variables");
            Check(visitor.Literals.Contains(payload) && row.FeeName == payload && row.Memo == payload, "SQL-like user text and placeholder text remain unchanged");
            Check(visitor.Physical.Count(t => t.BaseIdentifier.Value == "VoucherFeeRelation") == (companyCode == "090102" ? 2 : 1), "ordinary and special subject INSERTs both qualified when present");
        }
        var legacyRow = new MappingRow { ExcelRow=2, FeeNo="1001", FeeName="Cash", FeeNoOverseas="1111", FeeNameOverseas="Cash", OverseasType="Demo", CustomerType="1", CreditDebitType="", Memo="" };
        string legacy = MappingEngine.Sql(new List<MappingRow> { legacyRow }, "NoCompanyDB");
        IList<ParseError> legacyErrors;var legacyTree = new TSql120Parser(true).Parse(new StringReader(legacy), out legacyErrors);
        var legacyVisitor = new Inserts();legacyTree.Accept(legacyVisitor);
        Check(legacyErrors.Count == 0 && legacyVisitor.AllReferences.All(t => t.Identifiers.Count == 3 && t.DatabaseIdentifier.Value == "NoCompanyDB"), "legacy export without company options also qualifies all physical reads and INSERTs");
    }
}
