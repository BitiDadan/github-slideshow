using System;
using System.IO;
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
        public static string Render(string primaryType, string secondaryType, string currency, string database)
        {
            if (CompanyExportOptions.ComposeSecondaryMappingType(primaryType) != secondaryType)
                throw new InvalidDataException("现金流副账簿类型必须为主账簿类型追加02。");
            if (string.IsNullOrWhiteSpace(currency)) throw new InvalidDataException("现金流及凭证摘要的币制不能为空。");
            using (var stream = typeof(CashFlowTemplate).Assembly.GetManifestResourceStream("FinanceMappingTool.cash-flow-template.sql"))
            {
                if (stream == null) throw new InvalidDataException("未找到内置现金流SQL模板，请重新编译完整工程。");
                using (var reader = new StreamReader(stream))
                {
                    var values = new Dictionary<string,string> { {"{{PRIMARY_TYPE}}",Literal(primaryType)},
                        {"{{SECONDARY_TYPE}}",Literal(secondaryType)},{"{{CURRENCY}}",Literal(currency)},
                        {"{{AUXILIARY_TABLE}}",MappingEngine.SqlTable(database, "VoucherAuxiliaryRelation")},
                        {"{{ABSTRACT_TABLE}}",MappingEngine.SqlTable(database, "VoucherAbstractRelation")} };
                    // Only format the second string literal (TranslateAuxiliary) of abstract INSERTs.
                    string template = Regex.Replace(reader.ReadToEnd(),
                        @"(INSERT INTO dbo\.VoucherAbstractRelation\([^\r\n]*?\)\s*VALUES\s*\(\s*N?'(?:''|[^'])*'\s*,\s*N?')((?:''|[^'])*)(')",
                        m => m.Groups[1].Value + AddEnglishSeparator(m.Groups[2].Value) + m.Groups[3].Value);
                    // Qualify fixed template reads and writes before inserting any user-provided values.
                    template = template.Replace("INSERT INTO dbo.VoucherAuxiliaryRelation", "INSERT INTO {{AUXILIARY_TABLE}}")
                        .Replace("INSERT INTO dbo.VoucherAbstractRelation", "INSERT INTO {{ABSTRACT_TABLE}}")
                        .Replace("[dbo].[VoucherAuxiliaryRelation]", "{{AUXILIARY_TABLE}}")
                        .Replace("[dbo].[VoucherAbstractRelation]", "{{ABSTRACT_TABLE}}");
                    return Regex.Replace(template, @"\{\{(?:PRIMARY_TYPE|SECONDARY_TYPE|CURRENCY|AUXILIARY_TABLE|ABSTRACT_TABLE)\}\}", m => values[m.Value]);
                }
            }
        }
    }
}
