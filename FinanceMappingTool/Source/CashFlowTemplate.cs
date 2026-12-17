using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace FinanceMappingTool
{
    public static class CashFlowTemplate
    {
        private static string Literal(string value) { return "'" + value.Replace("'", "''") + "'"; }
        internal static string AddEnglishSeparator(string value)
        {
            if (string.IsNullOrEmpty(value) || value.EndsWith(" ", StringComparison.Ordinal)) return value;
            bool hasLetter = false;
            foreach (char c in value)
            {
                if (c < 32 || c > 126) return value;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) hasLetter = true;
            }
            return hasLetter ? value + " " : value;
        }
        private static string RenderAbstracts(IEnumerable<AbstractRule> rows, string table, string type, string currency)
        {
            return string.Join(Environment.NewLine, rows.Select(row =>
                "    INSERT INTO " + table + "(OriginalAuxiliary, TranslateAuxiliary, OverseasType, LanguageType, Memo, CreateDate, IsDeleted) VALUES(N" +
                Literal(row.Original) + ",N" + Literal(AddEnglishSeparator(row.Translation)) + "," +
                Literal(type) + "," + Literal(currency) + ",'',getdate(),0);" + Environment.NewLine +
                "    SET @abstractInserted += @@ROWCOUNT;"));
        }

        public static string Render(string primaryType, string secondaryType, string currency, string database, string companyCode = "", IEnumerable<CashFlowRule> cashFlowRules = null, IEnumerable<AbstractRule> abstractRules = null)
        {
            if (CompanyExportOptions.ComposeSecondaryMappingType(primaryType) != secondaryType)
                throw new InvalidDataException("现金流副账簿类型必须为主账簿类型追加02。");
            if (string.IsNullOrWhiteSpace(currency)) throw new InvalidDataException("现金流及凭证摘要的币制不能为空。");
            var manual = CashFlowRules.Validate(cashFlowRules ?? new CashFlowRule[0]);
            using (var stream = typeof(CashFlowTemplate).Assembly.GetManifestResourceStream("FinanceMappingTool.cash-flow-template.sql"))
            {
                if (stream == null) throw new InvalidDataException("未找到内置现金流SQL模板，请重新编译完整工程。");
                using (var reader = new StreamReader(stream))
                {
                    var abstracts = AbstractRules.ForExport(abstractRules);
                    string abstractTable = MappingEngine.SqlTable(database, "VoucherAbstractRelation");
                    var values = new Dictionary<string,string> { {"{{PRIMARY_TYPE}}",Literal(primaryType)},
                        {"{{SECONDARY_TYPE}}",Literal(secondaryType)},
                        {"{{AUXILIARY_TABLE}}",MappingEngine.SqlTable(database, "VoucherAuxiliaryRelation")},
                        {"{{ABSTRACT_TABLE}}",abstractTable},
                        {"{{ABSTRACT_COUNT}}",abstracts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)},
                        {"{{ABSTRACT_INSERTS}}",RenderAbstracts(abstracts, abstractTable, primaryType, currency)} };
                    string template = reader.ReadToEnd();
                    // Replace only the 0007 JSON for the configured company and ledger, before substituting user text.
                    var selected = manual.Where(r => r.CompanyCode == companyCode).ToDictionary(r => r.AccountType);
                    if (selected.Count > 0)
                    {
                        var matches = new HashSet<string>(StringComparer.Ordinal);
                        template = Regex.Replace(template,
                            @"(INSERT INTO dbo\.VoucherAuxiliaryRelation\([^\r\n]*\)VALUES\('0007','现金流量','现金流量','现金流量',)'(?:''|[^'])*'(,\{\{(PRIMARY|SECONDARY)_TYPE\}\},'')",
                            match => {
                                string ledger = match.Groups[3].Value == "PRIMARY" ? "@01" : "@02";
                                CashFlowRule rule;
                                if (!selected.TryGetValue(ledger, out rule)) return match.Value;
                                if (!matches.Add(ledger)) throw new InvalidDataException("内置现金流模板存在重复0007行：" + ledger);
                                string token = ledger == "@01" ? "{{PRIMARY_CASH_JSON}}" : "{{SECONDARY_CASH_JSON}}";
                                values.Add(token, Literal(CashFlowRules.Json(rule)));
                                return match.Groups[1].Value + token + match.Groups[2].Value;
                            });
                        if (matches.Count != selected.Count) throw new InvalidDataException("内置现金流模板缺少所配置账簿的0007行。");
                    }
                    // Qualify fixed template reads and writes before inserting any user-provided values.
                    template = template.Replace("INSERT INTO dbo.VoucherAuxiliaryRelation", "INSERT INTO {{AUXILIARY_TABLE}}")
                        .Replace("[dbo].[VoucherAuxiliaryRelation]", "{{AUXILIARY_TABLE}}")
                        .Replace("[dbo].[VoucherAbstractRelation]", "{{ABSTRACT_TABLE}}");
                    return Regex.Replace(template, @"\{\{(?:PRIMARY_TYPE|SECONDARY_TYPE|AUXILIARY_TABLE|ABSTRACT_TABLE|ABSTRACT_COUNT|ABSTRACT_INSERTS|PRIMARY_CASH_JSON|SECONDARY_CASH_JSON)\}\}", m => values[m.Value]);
                }
            }
        }
    }
}
