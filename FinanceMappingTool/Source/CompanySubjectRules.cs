using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace FinanceMappingTool
{
    public sealed class SubjectRule
    {
        public string CompanyCode { get; set; }
        public string AccountType { get; set; }
        public string FeeNo { get; set; }
        public string FeeName { get; set; }
        public string FeeNoOverseas { get; set; }
        public string FeeNameOverseas { get; set; }
        public string CustomerType { get; set; }
        public string DisplayCustomerType => CustomerType == "1" ? "1（客户）" : "2（供应商）";
        public SubjectRule Copy() { return (SubjectRule)MemberwiseClone(); }
    }
    public sealed class SubjectExportPlan
    {
        public List<MappingRow> ExcelRows { get; } = new List<MappingRow>();
        public List<MappingRow> SubjectRows { get; } = new List<MappingRow>();
        public int TotalCount => ExcelRows.Count + SubjectRows.Count;
    }
    public static class CompanySubjectRules
    {
        // Only used to migrate unversioned XML that included the retired built-in rows.
        private static bool IsRetiredPreset(SubjectRule rule)
        {
            if (rule.CompanyCode != "090102" || rule.FeeNo != "22211201" ||
                rule.FeeName != "应交增值税" || rule.CustomerType != "2") return false;
            return (rule.AccountType == "@01" && rule.FeeNoOverseas == "21060101" && rule.FeeNameOverseas == "GST-input") ||
                   (rule.AccountType == "@02" && rule.FeeNoOverseas == "2221010101" && rule.FeeNameOverseas == "成本进项");
        }
        public static List<SubjectRule> Validate(IEnumerable<SubjectRule> rules)
        {
            var result = new List<SubjectRule>();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in rules)
            {
                if (value == null) throw new InvalidDataException("科目特例不能是空记录。");
                var r = value.Copy();
                r.CompanyCode = (r.CompanyCode ?? "").Trim(); r.AccountType = (r.AccountType ?? "").Trim();
                r.FeeNo = (r.FeeNo ?? "").Trim(); r.FeeName = (r.FeeName ?? "").Trim();
                r.FeeNoOverseas = (r.FeeNoOverseas ?? "").Trim(); r.FeeNameOverseas = (r.FeeNameOverseas ?? "").Trim();
                r.CustomerType = (r.CustomerType ?? "").Trim();
                Code(r.CompanyCode, 17, "公司编码"); Code(r.FeeNo, 20, "国内科目编码"); Code(r.FeeNoOverseas, 20, "海外科目编码");
                if (r.AccountType != "@01" && r.AccountType != "@02") throw new InvalidDataException("账簿只能选择@01或@02。");
                Name(r.FeeName, "国内科目名称"); Name(r.FeeNameOverseas, "海外科目名称");
                if (r.CustomerType != "1" && r.CustomerType != "2") throw new InvalidDataException("客户/供应商只能为1（客户）或2（供应商）。");
                if (!keys.Add(r.CompanyCode + "\t" + r.AccountType + "\t" + r.FeeNo))
                    throw new InvalidDataException("科目特例重复：" + r.CompanyCode + " / " + r.AccountType + " / " + r.FeeNo);
                result.Add(r);
            }
            return result;
        }
        private static void Code(string value, int max, string label)
        {
            if (value.Length == 0 || value.Length > max || value.Any(c => c < 33 || c > 126))
                throw new InvalidDataException(label + "须为1～" + max + "个无空格的ASCII字符；编码按文本保存。");
        }
        private static void Name(string value, string label)
        {
            if (value.Length == 0 || value.Length > 400 || value.Any(char.IsControl))
                throw new InvalidDataException(label + "不能为空、不能包含控制字符，最多400字符。");
        }
        public static List<SubjectRule> Load(string file)
        {
            if (!File.Exists(file)) return new List<SubjectRule>();
            var root = XDocument.Load(file).Root;
            if (root == null || root.Name != "SubjectRules" || root.Elements().Any(e => e.Name != "Company"))
                throw new InvalidDataException("科目特例文件根节点必须为SubjectRules，且只包含Company节点。");
            var companies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<SubjectRule>();
            foreach (var company in root.Elements("Company"))
            {
                string code = ((string)company.Attribute("code") ?? "").Trim(); Code(code, 17, "公司编码");
                if (!companies.Add(code) || company.Elements().Any(e => e.Name != "Rule"))
                    throw new InvalidDataException("科目特例文件包含重复公司或未知配置节点。");
                result.AddRange(company.Elements("Rule").Select(e => new SubjectRule {
                    CompanyCode=code, AccountType=(string)e.Attribute("accountType"), FeeNo=(string)e.Attribute("feeNo"),
                    FeeName=(string)e.Attribute("feeName"), FeeNoOverseas=(string)e.Attribute("overseas"),
                    FeeNameOverseas=(string)e.Attribute("overseasName"), CustomerType=(string)e.Attribute("customerType") }));
            }
            var rules = Validate(result);
            if (root.Attribute("version") == null) rules.RemoveAll(IsRetiredPreset);
            return rules;
        }
        public static List<SubjectRule> LoadForExport(string file, CompanyExportOptions company)
        {
            return company.SameLedgerCodes ? new List<SubjectRule>() : Load(file);
        }

        public static void Save(string file, IEnumerable<SubjectRule> rules)
        {
            var values = Validate(rules);
            var doc = new XDocument(new XElement("SubjectRules", new XAttribute("version", "2"), values.GroupBy(r => r.CompanyCode, StringComparer.Ordinal)
                .Select(g => new XElement("Company", new XAttribute("code", g.Key), g.Select(r => new XElement("Rule",
                    new XAttribute("accountType", r.AccountType), new XAttribute("feeNo", r.FeeNo), new XAttribute("feeName", r.FeeName),
                    new XAttribute("overseas", r.FeeNoOverseas), new XAttribute("overseasName", r.FeeNameOverseas), new XAttribute("customerType", r.CustomerType)))))));
            string target = Path.GetFullPath(file), temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                doc.Save(temp);
                if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static SubjectExportPlan Prepare(IList<MappingRow> source, CompanyExportOptions company,
            IReadOnlyDictionary<string, string> customerRules = null, IEnumerable<SubjectRule> subjectRules = null)
        {
            if (company != null) company.Validate();
            var plan = new SubjectExportPlan();
            if (company != null && company.HasCompany && !company.SameLedgerCodes && subjectRules != null)
                plan.SubjectRows.AddRange(Validate(subjectRules).Where(r => r.CompanyCode == company.CompanyCode).Select(r => new MappingRow {
                    ExcelRow=0, FeeNo=r.FeeNo, FeeName=r.FeeName, FeeNoOverseas=r.FeeNoOverseas, FeeNameOverseas=r.FeeNameOverseas,
                    OverseasType=r.AccountType == "@01" ? company.OverseasType : company.SecondaryOverseasType,
                    CustomerType=r.CustomerType, DefaultCustomerType=r.CustomerType, CreditDebitType="", Memo="" }));
            var rows = source.Select(r => r.Copy()).ToList();
            MappingEngine.ApplyCustomerTypeExceptions(rows, customerRules);
            if (rows.Count > 0)
            {
                MappingEngine.Validate(rows);
                if (company != null) rows = MappingEngine.ForLedgers(rows, company.OverseasType, customerRules, company.SameLedgerCodes);
                plan.ExcelRows.AddRange(rows.Where(r => !plan.SubjectRows.Any(s =>
                    string.Equals(s.FeeNo, r.FeeNo, StringComparison.OrdinalIgnoreCase) && s.OverseasType == r.OverseasType)));
            }
            MappingEngine.Validate(plan.ExcelRows.Concat(plan.SubjectRows).ToList());
            return plan;
        }
    }
}
