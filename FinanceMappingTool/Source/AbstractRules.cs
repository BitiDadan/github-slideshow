using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace FinanceMappingTool
{
    public sealed class AbstractRule
    {
        public string Original { get; }
        public string Translation { get; }

        public AbstractRule(string original, string translation)
        {
            Original = (original ?? "").Trim();
            Translation = (translation ?? "").Trim();
        }
    }

    public static class AbstractRules
    {
        private static readonly AbstractRule[] defaults = {
            new AbstractRule("收运费", "collect freight charges"),
            new AbstractRule("付运费", "pay freight"),
            new AbstractRule("预收运费", "receive in advance")
        };
        public static int FixedCount => defaults.Length;

        public static List<AbstractRule> Validate(IEnumerable<AbstractRule> rows)
        {
            var list = rows.ToList();
            if (list.Count < FixedCount) throw new InvalidDataException("缺少固定摘要，请保留前三行。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                var row = list[i];
                string prefix = "摘要第 " + (i + 1) + " 行";
                if (row == null || row.Original.Length == 0 || row.Translation.Length == 0)
                    throw new InvalidDataException(prefix + "的摘要名称和转换名称均需填写。");
                if (i < FixedCount && row.Original != defaults[i].Original)
                    throw new InvalidDataException(prefix + "的名称必须为“" + defaults[i].Original + "”。");
                if (row.Original.Any(char.IsControl) || row.Translation.Any(char.IsControl))
                    throw new InvalidDataException(prefix + "的名称不能包含换行等控制字符。");
                if (!names.Add(row.Original))
                    throw new InvalidDataException(prefix + "与之前的摘要名称重复，名称为“" + row.Original + "”。");
            }
            return list;
        }

        private static XElement ReadRoot(string file)
        {
            if (!File.Exists(file)) return new XElement("AbstractRules");
            var root = XDocument.Load(file).Root;
            var codes = new HashSet<string>(StringComparer.Ordinal);
            if (root == null || root.Name != "AbstractRules" || root.Elements().Any(group =>
                group.Name != "Company" || string.IsNullOrWhiteSpace((string)group.Attribute("code")) ||
                !codes.Add((string)group.Attribute("code")) || group.Elements().Any(r => r.Name != "Row")))
                throw new InvalidDataException("摘要配置格式错误或公司编码重复，请检查 " + file);
            return root;
        }

        private static XElement FindCompany(XElement root, string code)
        {
            return root.Elements("Company").SingleOrDefault(g => (string)g.Attribute("code") == code);
        }

        public static List<AbstractRule> Load(string file, CompanyExportOptions company)
        {
            if (!company.HasCompany) return defaults.ToList();
            var group = FindCompany(ReadRoot(file), company.CompanyCode);
            if (group == null) return defaults.ToList();
            return Validate(group.Elements("Row").Select(r =>
                new AbstractRule((string)r.Attribute("original"), (string)r.Attribute("translation"))));
        }

        public static void Save(string file, CompanyExportOptions company, IEnumerable<AbstractRule> rows)
        {
            if (!company.HasCompany) throw new InvalidDataException("请先填写公司编码，再保存摘要。");
            company.Validate();
            var validated = Validate(rows);
            var root = ReadRoot(file);
            var previous = FindCompany(root, company.CompanyCode);
            // The first three names and their order are fixed by Validate.
            if (validated.Select(r => r.Translation).SequenceEqual(defaults.Select(r => r.Translation)))
            {
                if (previous == null) return;
                previous.Remove();
            }
            else
            {
                var group = new XElement("Company", new XAttribute("code", company.CompanyCode),
                    validated.Select(r => new XElement("Row", new XAttribute("original", r.Original),
                        new XAttribute("translation", r.Translation))));
                if (previous == null) root.Add(group);
                else previous.ReplaceWith(group);
            }

            string target = Path.GetFullPath(file), temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                root.Save(temp);
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static List<AbstractRule> ForExport(IEnumerable<AbstractRule> rows) => Validate(rows ?? defaults);
    }
}
