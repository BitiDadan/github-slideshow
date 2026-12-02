using System.Collections.Generic;
using System.Linq;

namespace FinanceMappingTool
{
    public static class CompanySubjectRules
    {
        public const string CompanyCode = "090102";
        public const string DomesticFeeNo = "22211201";
        private const string DefaultDomesticName = "应交增值税";
        private static bool Applies(CompanyExportOptions company)
        { return company != null && company.CompanyCode == CompanyCode; }
        public static int AdditionalPrimaryRows(IEnumerable<MappingRow> rows, CompanyExportOptions company)
        { return Applies(company) && !rows.Any(r => r.FeeNo == DomesticFeeNo) ? 1 : 0; }
        internal static void EnsurePrimary(IList<MappingRow> rows, CompanyExportOptions company)
        {
            if (Applies(company)) SetRow(rows, company.OverseasType, "21060101", "GST-input");
        }
        internal static void ApplyLedgers(IList<MappingRow> rows, CompanyExportOptions company)
        {
            if (!Applies(company)) return;
            SetRow(rows, company.OverseasType, "21060101", "GST-input");
            SetRow(rows, company.SecondaryOverseasType, "2221010101", "成本进项");
        }
        private static void SetRow(IList<MappingRow> rows, string type, string foreignCode, string foreignName)
        {
            var row = rows.SingleOrDefault(r => r.FeeNo == DomesticFeeNo && r.OverseasType == type);
            if (row == null)
            {
                row = new MappingRow { ExcelRow = 0, FeeNo = DomesticFeeNo, FeeName = DefaultDomesticName,
                    OverseasType = type, Memo = "", DefaultCustomerType = "2" };
                rows.Add(row);
            }
            if (string.IsNullOrWhiteSpace(row.FeeName)) row.FeeName = DefaultDomesticName;
            row.FeeNoOverseas = foreignCode;
            row.FeeNameOverseas = foreignName;
            row.CustomerType = "2";
            row.CreditDebitType = "";
        }
    }
}
