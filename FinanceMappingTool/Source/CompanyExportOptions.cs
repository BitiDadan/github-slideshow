using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace FinanceMappingTool
{
    public sealed class CompanyExportOptions
    {
        public string BaseMappingType { get; }
        public string CompanyCode { get; }
        public string CompanyName { get; }
        public string Currency { get; }
        public bool RemoveAccountLeadingZeros { get; }
        public bool SameLedgerCodes { get; }
        public const string SecondaryCurrency = "CNY";
        public bool HasCompany => CompanyCode.Length > 0;
        public string OverseasType => ComposeMappingType(BaseMappingType, Currency);
        public string SecondaryOverseasType => ComposeSecondaryMappingType(OverseasType);
        public string AccountCompanyCode
        {
            get
            {
                if (!RemoveAccountLeadingZeros) return CompanyCode;
                string value = CompanyCode.TrimStart('0'); return HasCompany && value.Length == 0 ? "0" : value;
            }
        }
        public IReadOnlyList<string> AccountTypes => new[] { AccountCompanyCode + "@01", AccountCompanyCode + "@02" };
        public string Memo => "[" + CompanyCode + "]" + CompanyName;
        public CompanyExportOptions(string mappingType, string code, string name, string currency, bool removeAccountLeadingZeros = true, bool sameLedgerCodes = false)
        { BaseMappingType = (mappingType ?? "").Trim(); CompanyCode = (code ?? "").Trim(); CompanyName = (name ?? "").Trim(); Currency = (currency ?? "").Trim(); RemoveAccountLeadingZeros = removeAccountLeadingZeros; SameLedgerCodes = sameLedgerCodes; }
        internal static bool TryParseCompanyText(string input, out string code, out string name)
        {
            code = name = "";
            var match = Regex.Match(input ?? "", @"\A(?<before>[^\[\]]*)\[(?<code>[0-9]+)\](?<after>[^\[\]]*)\z");
            if (!match.Success) return false;
            code = match.Groups["code"].Value;
            name = (match.Groups["before"].Value + match.Groups["after"].Value).Trim();
            return true;
        }
        public static string ComposeMappingType(string mappingType, string currency)
        {
            string type = (mappingType ?? "").Trim(), unit = (currency ?? "").Trim();
            Check(type, 50, true, true, "映射类型"); Check(unit, 50, true, true, "币制");
            Check(type + unit, 50, true, true, "最终映射类型"); return type + unit;
        }
        public static string ComposeSecondaryMappingType(string primary)
        {
            Check(primary, 50, true, true, "最终映射类型");
            Check(primary + "02", 50, true, true, "副账簿最终映射类型"); return primary + "02";
        }
        public string GetCompanyOverseasType(string accountType)
        { return IsSecondaryAccount(accountType) ? SecondaryOverseasType : OverseasType; }
        public string GetCompanyCurrency(string accountType)
        { return IsSecondaryAccount(accountType) ? SecondaryCurrency : Currency; }
        public byte GetCompanySendVoucherType(string accountType)
        {
            bool secondary = IsSecondaryAccount(accountType);
            return CompanyCode == "60080305" && !secondary ? (byte)1 : (byte)0;
        }
        private bool IsSecondaryAccount(string accountType)
        {
            Check(CompanyCode, 17, true, true, "公司编码");
            if (accountType == AccountCompanyCode + "@01") return false;
            if (accountType == AccountCompanyCode + "@02") return true;
            throw new InvalidDataException("公司账套必须按当前“账套编码去除前导零”选项处理公司编码后加@01或@02。");
        }
        public void Validate()
        {
            ComposeSecondaryMappingType(OverseasType);
            Check(CompanyCode, 17, false, true, "公司编码");
            if (HasCompany) Check(Memo, 400, true, false, "公司备注（[公司编码]公司名称）");
        }
        private static void Check(string value, int max, bool required, bool ascii, string label)
        {
            if (required && value.Length == 0) throw new InvalidDataException(label + "不能为空。");
            if (value.Length > max) throw new InvalidDataException(label + "超过字段长度限制" + max + "。");
            if (value.Any(c => c == '\0' || (ascii && (c < 32 || c > 126))))
                throw new InvalidDataException(label + "包含不支持的字符，请使用可打印ASCII字符填写编码及币制。");
        }
    }
}
