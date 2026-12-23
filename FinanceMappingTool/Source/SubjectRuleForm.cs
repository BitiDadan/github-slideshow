using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FinanceMappingTool
{
    public sealed class SubjectRuleForm : Form
    {
        private readonly BindingList<SubjectRule> items;
        private readonly TextBox company = new TextBox { Width = 150, MaxLength = 17 };
        private readonly ComboBox ledger = new ComboBox { Width = 100, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox feeNo = new TextBox { Width = 150, MaxLength = 20 };
        private readonly TextBox feeName = new TextBox { Width = 240, MaxLength = 400 };
        private readonly TextBox overseasNo = new TextBox { Width = 150, MaxLength = 20 };
        private readonly TextBox overseasName = new TextBox { Width = 240, MaxLength = 400 };
        private readonly ComboBox customer = new ComboBox { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly DataGridView grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
            AutoGenerateColumns = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White };
        private bool populating, dirty;
        public IReadOnlyList<SubjectRule> Rules { get; private set; }
        public SubjectRuleForm(string ruleFile, IEnumerable<SubjectRule> initial, string currentCompany)
        {
            Text = "设置科目特例"; Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1080, 650); MinimumSize = new Size(880, 520);
            items = new BindingList<SubjectRule>(CompanySubjectRules.Validate(initial));
            ledger.Items.AddRange(new object[] { "@01", "@02" }); ledger.SelectedIndex = 0;
            customer.Items.AddRange(new object[] { "1（客户）", "2（供应商）" }); customer.SelectedIndex = 1;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(1000, 0), Text =
                "按公司编码、账簿及国内科目编码保存关系，编码按文本保留前导零。仅当前公司完全匹配的特例写入SQL，Excel未包含也会生成。\r\n特例放在普通科目之后单独处理并统计；相同账簿/国内编码由特例接管。配置名称和客商值优先，收付属性仅660303为4，其余为NULL，备注为空。" }, 0, 0);
            var first = Row(); Add(first, "公司编码", company); Add(first, "主/副账簿", ledger); Add(first, "客户/供应商", customer);
            var second = Row(); Add(second, "国内科目编码", feeNo); Add(second, "国内科目名称", feeName);
            var third = Row(); Add(third, "海外科目编码", overseasNo); Add(third, "海外科目名称", overseasName);
            var upsert = new Button { Text = "新增/更新", AutoSize = true }; third.Controls.Add(upsert);
            var clear = new Button { Text = "清空输入", AutoSize = true }; third.Controls.Add(clear);
            layout.Controls.Add(first, 0, 1); layout.Controls.Add(second, 0, 2); layout.Controls.Add(third, 0, 3);
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; grid.ColumnHeadersHeight = 42;
            AddColumn("CompanyCode", "公司编码"); AddColumn("AccountType", "主/副账簿"); AddColumn("FeeNo", "国内科目编码");
            AddColumn("FeeName", "国内科目名称"); AddColumn("FeeNoOverseas", "海外科目编码");
            AddColumn("FeeNameOverseas", "海外科目名称"); AddColumn("DisplayCustomerType", "客户/供应商");
            grid.DataSource = items; layout.Controls.Add(grid, 0, 4);
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            var save = new Button { Text = "保存并应用", AutoSize = true }; var remove = new Button { Text = "删除选中", AutoSize = true };
            actions.Controls.Add(cancel); actions.Controls.Add(save); actions.Controls.Add(remove); layout.Controls.Add(actions, 0, 5);
            Controls.Add(layout); CancelButton = cancel; AcceptButton = upsert;
            foreach (var input in new[] { company, feeNo, feeName, overseasNo, overseasName })
                input.TextChanged += (s, e) => { if (!populating) dirty = true; };
            ledger.SelectedIndexChanged += (s, e) => { if (!populating) dirty = true; };
            customer.SelectedIndexChanged += (s, e) => { if (!populating) dirty = true; };
            Action clearInputs = () => {
                populating = true; company.Text = currentCompany ?? ""; feeNo.Clear(); feeName.Clear(); overseasNo.Clear(); overseasName.Clear();
                ledger.SelectedIndex = 0; customer.SelectedIndex = 1; populating = false; dirty = false;
            };
            Action selected = () => {
                var r = grid.CurrentRow?.DataBoundItem as SubjectRule;
                if (r == null) return;
                populating = true; company.Text = r.CompanyCode; ledger.SelectedItem = r.AccountType;
                feeNo.Text = r.FeeNo; feeName.Text = r.FeeName; overseasNo.Text = r.FeeNoOverseas;
                overseasName.Text = r.FeeNameOverseas; customer.SelectedIndex = r.CustomerType == "1" ? 0 : 1;
                populating = false; dirty = false;
            };
            grid.SelectionChanged += (s, e) => selected(); grid.CellClick += (s, e) => selected();
            upsert.Click += (s, e) => Attempt(() => { Upsert(); clearInputs(); feeNo.Focus(); });
            clear.Click += (s, e) => { grid.CurrentCell = null; grid.ClearSelection(); clearInputs(); company.Focus(); };
            remove.Click += (s, e) => {
                var row = grid.CurrentRow?.DataBoundItem as SubjectRule;
                if (row != null) items.Remove(row); clearInputs();
            };
            save.Click += (s, e) => Attempt(() => {
                if (dirty) Upsert();
                var validated = CompanySubjectRules.Validate(items);
                CompanySubjectRules.Save(ruleFile, validated); Rules = validated; DialogResult = DialogResult.OK; Close();
            });
            Shown += (s, e) => { grid.CurrentCell = null; grid.ClearSelection(); clearInputs(); };
        }
        private static FlowLayoutPanel Row() { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true }; }
        private static void Add(FlowLayoutPanel p, string text, Control input)
        { p.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new Padding(0, 7, 4, 0) }); p.Controls.Add(input); }
        private void AddColumn(string property, string title)
        { grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = property, HeaderText = title, MinimumWidth = 80, SortMode = DataGridViewColumnSortMode.NotSortable }); }
        private void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "科目特例未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private void Upsert()
        {
            var value = CompanySubjectRules.Validate(new[] { new SubjectRule { CompanyCode=company.Text, AccountType=ledger.SelectedItem as string,
                FeeNo=feeNo.Text, FeeName=feeName.Text, FeeNoOverseas=overseasNo.Text, FeeNameOverseas=overseasName.Text,
                CustomerType=customer.SelectedIndex == 0 ? "1" : "2" } }).Single();
            var old = items.FirstOrDefault(r => r.CompanyCode == value.CompanyCode && r.AccountType == value.AccountType &&
                string.Equals(r.FeeNo, value.FeeNo, StringComparison.OrdinalIgnoreCase));
            if (old == null) items.Add(value); else items[items.IndexOf(old)] = value;
            dirty = false;
        }
    }
}
