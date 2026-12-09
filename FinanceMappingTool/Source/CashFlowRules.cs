using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace FinanceMappingTool
{
    public sealed class CashFlowMap
    {
        public string Source { get; set; }
        public string Target { get; set; }
        public CashFlowMap Copy() { return (CashFlowMap)MemberwiseClone(); }
    }
    public sealed class CashFlowRule
    {
        public string CompanyCode { get; set; }
        public string AccountType { get; set; }
        public List<CashFlowMap> Maps { get; set; } = new List<CashFlowMap>();
        public CashFlowRule Copy() { return new CashFlowRule { CompanyCode=CompanyCode, AccountType=AccountType, Maps=Maps.Select(r=>r.Copy()).ToList() }; }
    }
    public static class CashFlowRules
    {
        public static List<CashFlowMap> EmptyMaps() { return new[] { "1111", "1121", "111310", "111313", "111314", "112410", "112413", "112414" }
            .Select(code => new CashFlowMap { Source=code, Target="" }).ToList(); }
        private static string Code(string value, int max, string label)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0 || value.Length > max || value.Any(c => c < 33 || c > 126))
                throw new InvalidDataException(label + "须为1～" + max + "个无空格的ASCII字符；编码按文本保存，保留前导零。");
            return value;
        }
        public static void ValidateScope(string company, string ledger)
        {
            Code(company, 17, "公司编码");
            if (ledger != "@01" && ledger != "@02") throw new InvalidDataException("现金流账簿只能选择@01或@02。");
        }
        public static List<CashFlowRule> Validate(IEnumerable<CashFlowRule> rules)
        {
            var result = new List<CashFlowRule>(); var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var input in rules)
            {
                if (input == null) throw new InvalidDataException("现金流配置不能是空记录。");
                var r = new CashFlowRule { CompanyCode=Code(input.CompanyCode, 17, "公司编码"), AccountType=input.AccountType };
                if (r.AccountType != "@01" && r.AccountType != "@02") throw new InvalidDataException("现金流账簿只能选择@01或@02。");
                if (!keys.Add(r.CompanyCode + "\t" + r.AccountType)) throw new InvalidDataException("现金流公司及账簿重复：" + r.CompanyCode + "/" + r.AccountType);
                if (input.Maps == null || input.Maps.Count == 0) throw new InvalidDataException("现金流至少需要一条对应关系；使用固定内容请点击“恢复内置默认”。");
                var sources = new HashSet<string>(StringComparer.Ordinal);
                foreach (var map in input.Maps)
                {
                    if (map == null) throw new InvalidDataException("现金流对应关系不能为空。");
                    var item = new CashFlowMap { Source=Code(map.Source, 100, "原编号"), Target=Code(map.Target, 100, "目标编号") };
                    if (!sources.Add(item.Source)) throw new InvalidDataException("现金流原编号重复：" + item.Source);
                    r.Maps.Add(item);
                }
                result.Add(r);
            }
            return result;
        }
        public static List<CashFlowMap> CopyFrom(IEnumerable<CashFlowRule> rules, string sourceCompany, string ledger)
        {
            sourceCompany = Code(sourceCompany, 17, "源公司编码");
            if (ledger != "@01" && ledger != "@02") throw new InvalidDataException("请选择@01或@02账簿。");
            var match = Validate(rules).SingleOrDefault(r => r.CompanyCode == sourceCompany && r.AccountType == ledger);
            if (match == null) throw new InvalidDataException("未找到源公司“" + sourceCompany + "”账簿“" + ledger + "”已保存的现金流配置。");
            return match.Maps.Select(r => r.Copy()).ToList();
        }
        public static List<CashFlowRule> Load(string file)
        {
            if (!File.Exists(file)) return new List<CashFlowRule>();
            var root = XDocument.Load(file).Root;
            if (root == null || root.Name != "CashFlowRules" || root.Elements().Any(e => e.Name != "Company"))
                throw new InvalidDataException("现金流配置文件根节点必须为CashFlowRules，且只包含Company节点。");
            var companies = new HashSet<string>(StringComparer.Ordinal); var result = new List<CashFlowRule>();
            foreach (var company in root.Elements("Company"))
            {
                string code = Code((string)company.Attribute("code"), 17, "公司编码");
                if (!companies.Add(code) || company.Elements().Any(e => e.Name != "Ledger")) throw new InvalidDataException("现金流配置包含重复公司或未知公司子节点。");
                foreach (var ledger in company.Elements("Ledger"))
                {
                    if (ledger.Elements().Any(e => e.Name != "Map")) throw new InvalidDataException("现金流账簿包含未知配置节点。");
                    result.Add(new CashFlowRule { CompanyCode=code, AccountType=(string)ledger.Attribute("accountType"), Maps=ledger.Elements("Map")
                        .Select(e => new CashFlowMap { Source=(string)e.Attribute("source"), Target=(string)e.Attribute("target") }).ToList() });
                }
            }
            return Validate(result);
        }
        public static void Save(string file, IEnumerable<CashFlowRule> rules)
        {
            var values = Validate(rules);
            var doc = new XDocument(new XElement("CashFlowRules", values.GroupBy(r => r.CompanyCode, StringComparer.Ordinal).Select(g =>
                new XElement("Company", new XAttribute("code", g.Key), g.Select(r => new XElement("Ledger", new XAttribute("accountType", r.AccountType),
                    r.Maps.Select(row => new XElement("Map", new XAttribute("source", row.Source), new XAttribute("target", row.Target)))))))));
            string target = Path.GetFullPath(file), temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { doc.Save(temp); if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static string Json(CashFlowRule rule)
        {
            var value = Validate(new[] { rule }).Single();
            return "[" + string.Join(",", value.Maps.Select(r => "{\"key\":\"" + Escape(r.Source) + "\",\"value\":\"" + Escape(r.Target) + "\"}")) + "]";
        }
        private static string Escape(string text) { return text.Replace("\\", "\\\\").Replace("\"", "\\\""); }
    }
}
