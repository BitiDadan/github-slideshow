using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using FinanceMappingTool;

static class ExcelImportChecks
{
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Rejected(Action action, string name)
    { bool failed = false; try { action(); } catch (InvalidDataException) { failed = true; } Check(failed, name); }
    public static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "finance-excel-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "template.xlsx"), rules = Path.Combine(dir, "rules.xml");
        File.WriteAllText(rules, "<MappingRules />");
        // Reordered columns: codes are now F/B, while A is a non-code text column.
        var map = new Dictionary<ExcelField, int> {
            {ExcelField.DomesticName,1},{ExcelField.OverseasCode,2},{ExcelField.OverseasName,3},
            {ExcelField.AccountKind,4},{ExcelField.DomesticCode,6}
        };
        try
        {
            using (var book = new XLWorkbook())
            {
                var s = book.AddWorksheet("Demo");
                foreach (var field in ExcelSchema.Fields) s.Cell(2, map[field.Field]).Value = field.Header;
                s.Cell(1,1).Value = "title above header";
                s.Cell(3,1).Value = "国内名称"; s.Cell(3,2).Value = "0009";
                s.Cell(3,3).Value = "Tiền mặt"; s.Cell(3,4).Value = "资产";
                s.Cell(3,6).Value = 12; s.Cell(3,6).Style.NumberFormat.Format = "000000";
                s.Cell(2,7).Value = "unrelated"; s.Cell(3,7).Value = XLError.DivisionByZero;
                book.SaveAs(file);
            }
            using (var session = MappingEngine.Open(file, "Demo", 2))
            {
                Check(session.AutomaticMapping.Count == 5 && session.AutomaticMapping[ExcelField.DomesticCode] == 6, "reordered headers auto-match by name");
                var row = session.Read(session.AutomaticMapping, rules).Rows.Single();
                Check(row.ExcelRow == 3 && row.FeeNo == "000012" && row.FeeNoOverseas == "0009" && row.CustomerType == "1", "mapped columns, header row and leading zero formats used during data read");
                Check(session.Columns.Single(c=>c.Number==5).Label.Contains("空表头"), "blank headers remain selectable by column letter");
            }
            using (var book = new XLWorkbook(file))
            { book.Worksheet("Demo").Cell(2,6).Value = "本地账户号"; book.Save(); }
            using (var session = MappingEngine.Open(file, "Demo", 2))
            {
                Check(session.AutomaticMapping.Count == 4, "renamed header requires manual mapping");
                Rejected(()=>session.Read(session.AutomaticMapping, rules), "incomplete mapping blocks import");
                Check(session.Read(map, rules).Rows.Single().FeeNo == "000012", "manual mapping reads renamed source column");
                var duplicate = new Dictionary<ExcelField,int>(map); duplicate[ExcelField.DomesticName] = 2;
                Rejected(()=>session.Read(duplicate, rules), "same source cannot serve multiple required fields");
                var invalid = new Dictionary<ExcelField,int>(map); invalid[ExcelField.DomesticName] = 999;
                Rejected(()=>session.Read(invalid, rules), "nonexistent source column rejected");
                // Change the file after opening: the dialog/session continues using its original in-memory snapshot.
                using (var changed = new XLWorkbook(file)) { changed.Worksheet("Demo").Cell(3,6).Value = 999; changed.Save(); }
                Check(session.Read(map, rules).Rows.Single().FeeNo == "000012", "mapping and read use same workbook snapshot");
            }
            using (var book = new XLWorkbook(file))
            {
                var s = book.Worksheet("Demo"); s.Cell(2,6).Value = "科目编码"; s.Cell(2,5).Value = "科目编码";
                s.Cell(3,6).Value = 12.5; book.Save();
            }
            using (var session = MappingEngine.Open(file, "Demo", 2))
            {
                Check(session.AutomaticMapping.Count == 4 && !session.AutomaticMapping.ContainsKey(ExcelField.DomesticCode), "duplicate header is ambiguous and never picks first silently");
                Rejected(()=>session.Read(map, rules), "numeric code validation follows selected role rather than original A/D positions");
            }
            using (var book = new XLWorkbook(file))
            { var s = book.Worksheet("Demo"); s.Cell(3,6).Value = 12; s.Cell(3,1).Value = 12.5; book.Save(); }
            using (var session = MappingEngine.Open(file, "Demo", 2))
                Check(session.Read(map, rules).Rows.Count==1, "non-code source in original A column does not inherit code validation");
            Rejected(()=>MappingEngine.Open(file,"Missing",2), "missing worksheet produces explicit error");
            Check(ExcelSchema.Fields.Select(f=>f.DisplayName).SequenceEqual(new[]{"海外科目编码","海外科目名称","国内科目编码","国内科目名称","科目类型"}), "required-field labels describe generic roles without template-specific language");
            string wideFile=Path.Combine(dir,"wide-current.xlsx"), otherFile=Path.Combine(dir,"other-current.xlsx");
            using(var book=new XLWorkbook())
            {
                var ws=book.AddWorksheet("科目对照表");
                ws.Cell(1,1).Value="*编码";ws.Cell(2,1).Value="03";
                ws.Cell(1,3).Value="*名称.Tiếng Việt (Việt Nam)";
                string[] headers={"科目类型","源科目.编码","源科目.名称","目标科目.编码","目标科目.名称","行索引","科目表.编码","科目表.名称","字段标识"};
                for(int i=0;i<headers.Length;i++)ws.Cell(1,31+i).Value=headers[i];
                ws.Cell(2,31).Value="资产";ws.Cell(2,32).Value="111";ws.Cell(2,33).Value="现金";
                ws.Cell(2,34).Value="1001";ws.Cell(2,35).Value="库存现金";book.SaveAs(wideFile);
            }
            using(var wide=MappingEngine.Open(wideFile,"科目对照表",1))
            {
                Check(wide.Columns.Count==39 && wide.Columns.Single(c=>c.Letter=="AE").Header=="科目类型" && wide.Columns.Single(c=>c.Letter=="AF").Header=="源科目.编码" && wide.Columns.Single(c=>c.Letter=="AI").Header=="目标科目.名称", "wide current workbook exposes AE-AI source headers alongside metadata columns A-AD");
                Check(wide.Columns.Single(c=>c.Letter=="C").Header=="*名称.Tiếng Việt (Việt Nam)" && wide.Columns.Single(c=>c.Letter=="A").Sample=="03", "Vietnamese source-column text and A-column samples come from the selected workbook itself");
                Check(wide.FilePath==Path.GetFullPath(wideFile) && wide.SourceDescription.Contains(wide.FilePath) && wide.SourceDescription.Contains("工作表：科目对照表；表头行：1"), "mapping dialog source context identifies actual file, worksheet and header row");
                Check(wide.AutomaticMapping.Count==2 && wide.AutomaticMapping[ExcelField.OverseasCode]==1 && wide.AutomaticMapping[ExcelField.AccountKind]==31, "different source/target header names require manual selection instead of guessing their business direction");
                var wideMap=new Dictionary<ExcelField,int>{{ExcelField.OverseasCode,32},{ExcelField.OverseasName,33},{ExcelField.DomesticCode,34},{ExcelField.DomesticName,35},{ExcelField.AccountKind,31}};
                var wideRow=wide.Read(wideMap,rules).Rows.Single();
                Check(wideRow.FeeNoOverseas=="111" && wideRow.FeeNo=="1001" && wideRow.FeeNameOverseas=="现金" && wideRow.FeeName=="库存现金", "explicitly choosing AF-AG and AH-AI reads those columns rather than preselected metadata A");
                using(var book=new XLWorkbook())
                {
                    var ws=book.AddWorksheet("科目对照表");string[] headers={"外码","外名","内码","内名","科目类型"};
                    for(int i=0;i<headers.Length;i++)ws.Cell(1,i+1).Value=headers[i];
                    ws.Cell(2,1).Value="F1";ws.Cell(2,2).Value="Foreign";ws.Cell(2,3).Value="2222";ws.Cell(2,4).Value="国内名称";ws.Cell(2,5).Value="资产";book.SaveAs(otherFile);
                }
                var otherMap=new Dictionary<ExcelField,int>{{ExcelField.OverseasCode,1},{ExcelField.OverseasName,2},{ExcelField.DomesticCode,3},{ExcelField.DomesticName,4},{ExcelField.AccountKind,5}};
                using(var other=MappingEngine.Open(otherFile,"科目对照表",1))
                    Check(other.Columns.Count==5 && other.Columns[2].Header=="内码" && other.Read(otherMap,rules).Rows.Single().FeeNo=="2222" && wide.Columns[2].Header.Contains("Tiếng"), "two files with the same worksheet name keep separate current headers and data without cross-file cache reuse");
                using(var book=new XLWorkbook(otherFile)){book.Worksheet("科目对照表").Cell(1,3).Value="已修改内码";book.Worksheet("科目对照表").Cell(2,3).Value="3333";book.Save();}
                using(var reopened=MappingEngine.Open(otherFile,"科目对照表",1))
                    Check(reopened.Columns[2].Header=="已修改内码" && reopened.Read(otherMap,rules).Rows.Single().FeeNo=="3333", "reopening a saved workbook picks up changed headers and data rather than an earlier import snapshot");
            }
            using (var book = new XLWorkbook(wideFile))
            {
                var sheet = book.Worksheet("科目对照表");
                sheet.Columns(1, 30).Hide();
                sheet.Cell("AG1").Value = " 源科目.名称 ";
                book.Save();
            }
            using (var visible = MappingEngine.Open(wideFile, "科目对照表", 1))
            {
                Check(visible.Columns.First().Letter == "AE" && visible.Columns.Count == 9, "hidden A-AD excluded from candidate list while actual worksheet letters are retained");
                Check(!visible.AutomaticMapping.ContainsKey(ExcelField.OverseasCode), "hidden metadata is never preselected");
                Check(visible.Columns.Single(c => c.Number == 33).Header == " 源科目.名称 ", "candidate label preserves literal spaces in the saved Excel header");
                var mapping = new Dictionary<ExcelField,int> { { ExcelField.AccountKind,31 }, { ExcelField.OverseasCode,32 }, { ExcelField.OverseasName,33 }, { ExcelField.DomesticCode,34 }, { ExcelField.DomesticName,35 } };
                var row = visible.Read(mapping, rules).Rows.Single();
                Check(row.FeeNoOverseas == "111" && row.FeeNo == "1001", "selection uses worksheet columns after hiding leading metadata");
            }

        }
        finally { Directory.Delete(dir, true); }
    }
}
