using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FinanceMappingTool;
using Microsoft.SqlServer.TransactSql.ScriptDom;

static class AbstractRuleChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    public static void Run()
    {
        string file = Path.Combine(Path.GetTempPath(), "abstract-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            var company = new CompanyExportOptions("KDVoucher", "000123", "Demo", "IDR");
            var type = company.OverseasType;
            var otherCompany = new CompanyExportOptions("KDVoucher", "123", "Other", "IDR");
            var blank = new CompanyExportOptions("KDVoucher", "", "", "IDR");
            var rows = AbstractRules.Load(file, company);
            Check(!File.Exists(file) && rows.Select(r => r.Original).SequenceEqual(new[] { "收运费", "付运费", "预收运费" }),
                "three fixed abstracts by default without creating a file");
            AbstractRules.Save(file, company, rows);
            Check(!File.Exists(file), "default rows do not create a company override");
            rows[0] = new AbstractRule("收运费", "Menerima ongkos kirim ");
            rows.Add(new AbstractRule("费用'甲 & 乙", "Dépôt d'or {{PRIMARY_TYPE}}"));
            AbstractRules.Save(file, company, rows);
            var other = AbstractRules.Load(file, otherCompany);
            Check(otherCompany.OverseasType == type && other.Select(r => r.Translation).SequenceEqual(new[] {
                "collect freight charges", "pay freight", "receive in advance" }),
                "same type and account prefix, different full company codes start with independent English defaults");
            string defaultSql = CashFlowTemplate.Render(type, type + "02", "IDR", "Settlesnap", otherCompany.CompanyCode, abstractRules: other);
            var defaultRows = defaultSql.Split('\n').Where(s => s.Contains("INSERT INTO [Settlesnap].[dbo].[VoucherAbstractRelation]")).ToArray();
            Check(defaultRows.Length == 3 && defaultRows.Select((s, i) => s.Contains("VALUES(N'" + other[i].Original +
                "',N'" + other[i].Translation + " ','KDVoucherIDR','IDR','',getdate(),0)")).All(ok => ok),
                "default company exports exactly the requested three primary IDR abstracts");
            Check(AbstractRules.Load(file, blank).Count == 3 && AbstractRules.Load(file, blank)[0].Translation == "collect freight charges",
                "empty company uses only defaults");
            bool noCodeRejected = false;
            try { AbstractRules.Save(file, blank, rows); }
            catch (InvalidDataException) { noCodeRejected = true; }
            Check(noCodeRejected, "empty company cannot overwrite defaults");
            other[2] = new AbstractRule("预收运费", "Advance");
            AbstractRules.Save(file, otherCompany, other);
            var saved = AbstractRules.Load(file, company);
            Check(saved.Count == 4 && saved[3].Original == rows[3].Original && saved[0].Translation == rows[0].Translation,
                "custom names and translations survive saving another company");

            var row = new MappingRow { ExcelRow = 2, FeeNo = "0001", FeeName = "Local", FeeNoOverseas = "F1",
                FeeNameOverseas = "Foreign", OverseasType = type, CustomerType = "1", CreditDebitType = "", Memo = "" };
            string sql = MappingEngine.Sql(new[] { row }, "Settlesnap", company, abstractRules: saved);
            IList<ParseError> errors;
            new TSql120Parser(true).Parse(new StringReader(sql), out errors);
            Check(errors.Count == 0, "custom abstract SQL Server 2014 syntax " + string.Join(" ", errors.Select(e => e.Message)));
            var inserts = sql.Split('\n').Where(s => s.Contains("INSERT INTO [Settlesnap].[dbo].[VoucherAbstractRelation]")).ToList();
            Check(inserts.Count == 4 && inserts.All(s => s.Contains(",'KDVoucherIDR','IDR','',getdate(),0)")),
                "every configured abstract uses primary type and current currency only");
            Check(inserts[0].Contains("VALUES(N'收运费',N'Menerima ongkos kirim ',"), "Indonesian example has exactly one trailing space");
            Check(inserts[3].Contains("N'费用''甲 & 乙',N'Dépôt d''or {{PRIMARY_TYPE}}',"),
                "Unicode, apostrophes and template markers stay literal");
            Check(sql.Contains("SET @abstractSkipped += 4;") && sql.Split('\n').Count(l => l.Contains("SET @abstractInserted += @@ROWCOUNT;")) == 4,
                "skip and insert counters cover custom rows");

            var changed = new CompanyExportOptions("Other", "000123", "Renamed", "AUD", false);
            var changedRows = AbstractRules.Load(file, changed);
            string changedSql = CashFlowTemplate.Render(changed.OverseasType, changed.SecondaryOverseasType, changed.Currency,
                "Settlesnap", changed.CompanyCode, abstractRules: changedRows);
            Check(changedRows.Count == 4 && changedSql.Contains("N'Menerima ongkos kirim ','OtherAUD','AUD','',getdate(),0)") &&
                !changedSql.Contains("KDVoucherIDR"), "same company keeps custom rows and uses live mapping type and currency");
            string before = File.ReadAllText(file);
            foreach (var invalid in new[] {
                saved.Take(2), saved.Skip(1), saved.Concat(new[] { new AbstractRule(" 收运费 ", "new") }),
                saved.Concat(new[] { new AbstractRule("", "empty") }), saved.Concat(new[] { new AbstractRule("test", "  ") }),
                saved.Concat(new[] { new AbstractRule("test", "a\nb") })
            })
            {
                bool rejected = false;
                try { AbstractRules.Save(file, company, invalid); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected && File.ReadAllText(file) == before, "reject invalid abstract without changing saved rules");
            }
            AbstractRules.Save(file, company, saved.Take(3));
            Check(AbstractRules.Load(file, company).Count == 3 && AbstractRules.Load(file, otherCompany)[2].Translation == "Advance",
                "deleting a custom row leaves the other company intact");
            AbstractRules.Save(file, company, AbstractRules.Load(file, blank));
            Check(AbstractRules.Load(file, company)[0].Translation == "collect freight charges" &&
                AbstractRules.Load(file, otherCompany)[2].Translation == "Advance" && !File.ReadAllText(file).Contains("000123"),
                "restoring defaults removes only that company override");
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }
}
