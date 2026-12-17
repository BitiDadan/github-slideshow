using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FinanceMappingTool
{
    public sealed class AbstractRuleForm : Form
    {
        private readonly DataGridView grid = new DataGridView {
            Dock = DockStyle.Fill, BackgroundColor = Color.White,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            RowHeadersVisible = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
        };
        private readonly Button remove = new Button { AutoSize = true, Text = "删除选中行", Enabled = false };
        private readonly string file;
        private readonly CompanyExportOptions company;

        public AbstractRuleForm(string file, CompanyExportOptions company)
        {
            this.file = file;
            this.company = company;
            Text = "设置摘要";
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(790, 450);
            MinimumSize = new Size(610, 340);
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 3 };
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(new Label { AutoSize = true, UseMnemonic = false, Padding = new Padding(0, 0, 0, 8),
                Text = "公司编码   " + company.CompanyCode + "     主账簿币制   " + company.Currency + "     仅对当前公司生效。\r\n前三行的摘要名称固定，可编辑转换名称。新增行可填写两项名称，灰色单元格只读。" }, 0, 0);
            grid.RowTemplate.Height = 32;
            grid.Columns.Add("Original", "摘要名称");
            grid.Columns.Add("Translation", "转换名称");
            grid.Columns.Add("Type", "类型");
            foreach (DataGridViewColumn column in grid.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns[1].FillWeight = 165;
            grid.Columns[2].ReadOnly = true;
            grid.Columns[2].DefaultCellStyle.BackColor = SystemColors.Control;
            foreach (var rule in AbstractRules.Load(file, company))
            {
                int index = grid.Rows.Add(rule.Original, rule.Translation, company.OverseasType);
                if (index < AbstractRules.FixedCount)
                {
                    var cell = grid[0, index];
                    cell.ReadOnly = true;
                    cell.Style.BackColor = SystemColors.Control;
                }
            }
            grid.CurrentCell = grid[1, 0];
            grid.CurrentCellChanged += (s, e) => remove.Enabled = grid.CurrentCell != null &&
                grid.CurrentCell.RowIndex >= AbstractRules.FixedCount;
            panel.Controls.Add(grid, 0, 1);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            var add = new Button { Text = "新增行", AutoSize = true };
            var save = new Button { Text = "保存", AutoSize = true };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            add.Click += (s, e) => {
                if (!grid.EndEdit()) return;
                int index = grid.Rows.Add("", "", company.OverseasType);
                grid.CurrentCell = grid[0, index];
                grid.BeginEdit(true);
            };
            remove.Click += (s, e) => {
                int index = grid.CurrentCell?.RowIndex ?? -1;
                if (index >= AbstractRules.FixedCount) grid.Rows.RemoveAt(index);
            };
            save.Click += SaveRules;
            CancelButton = cancel;
            actions.Controls.AddRange(new Control[] { cancel, save, remove, add });
            panel.Controls.Add(actions, 0, 2);
            Controls.Add(panel);
        }

        private void SaveRules(object sender, EventArgs e)
        {
            if (!grid.EndEdit()) return;
            try
            {
                var rows = grid.Rows.Cast<DataGridViewRow>().Select(r => new AbstractRule(
                    Convert.ToString(r.Cells[0].Value), Convert.ToString(r.Cells[1].Value)));
                AbstractRules.Save(file, company, rows);
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "摘要未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
