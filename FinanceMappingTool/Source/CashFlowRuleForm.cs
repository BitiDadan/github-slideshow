using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FinanceMappingTool
{
    public sealed class CashFlowRuleForm : Form
    {
        private readonly TextBox company = new TextBox { Width=150, MaxLength=17 };
        private readonly ComboBox ledger = new ComboBox { Width=100, DropDownStyle=ComboBoxStyle.DropDownList };
        private readonly TextBox sourceCompany = new TextBox { Width=150, MaxLength=17 };
        private readonly TextBox jsonInput = new TextBox { Multiline=true, ScrollBars=ScrollBars.Vertical,
            Dock=DockStyle.Fill, AcceptsReturn=true, MaxLength=0 };
        private readonly Label current = new Label { AutoSize=true };
        private readonly DataGridView grid = new DataGridView { Dock=DockStyle.Fill, AutoGenerateColumns=false,
            AllowUserToAddRows=true, AllowUserToDeleteRows=true, RowHeadersVisible=true,
            AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor=Color.White };
        private BindingList<CashFlowMap> items;
        private List<CashFlowMap> original;
        private readonly string file;
        private string activeCompany, activeLedger;
        private bool loading, restoreDefault;
        public CashFlowRuleForm(string ruleFile, string currentCompany)
        {
            file=ruleFile; Text="手动设置现金流"; Font=new Font("Microsoft YaHei UI",9F);
            AutoScaleMode=AutoScaleMode.Dpi; StartPosition=FormStartPosition.CenterParent;
            Size=new Size(850,710); MinimumSize=new Size(700,570);
            ledger.Items.AddRange(new object[]{"@01","@02"}); ledger.SelectedIndex=0; company.Text=currentCompany ?? "";
            var layout=new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(12), ColumnCount=1, RowCount=8 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,80));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { AutoSize=true, MaximumSize=new Size(790,0), Text=
                "按公司编码＋主/副账簿保存现金流（0007）。公司编码按文本保留前导零。无配置时默认显示8个原编号，目标编号留空。\r\n可修改、增删对应关系，目标编号填完整后保存。复制只匹配源公司的当前账簿；生成SQL时分别应用到主、副账簿。" },0,0);
            var scope=Row(); Add(scope,"公司编码",company); Add(scope,"主/副账簿",ledger);
            var reload=new Button { Text="读取配置",AutoSize=true };scope.Controls.Add(reload);layout.Controls.Add(scope,0,1);
            var copyRow=Row();Add(copyRow,"源公司编码",sourceCompany);
            var copy=new Button { Text="复制",AutoSize=true };copyRow.Controls.Add(copy);layout.Controls.Add(copyRow,0,2);
            var jsonActions = Row();
            var fill = new Button { Text="解析并填充", AutoSize=true };
            Add(jsonActions, "现金流 JSON", fill);
            layout.Controls.Add(jsonActions, 0, 3);
            layout.Controls.Add(jsonInput, 0, 4);
            layout.Controls.Add(current, 0, 5);
            fill.Click += (sender, args) => Attempt(() => {
                if (!SwitchContext()) return;
                int matched;
                var filled = CashFlowRules.FillFromJson(ReadRows(), jsonInput.Text, out matched);
                SetRows(filled);
                restoreDefault = false;
                current.Text = "已为当前账簿 " + activeLedger + " 填充 " + matched + " 个目标编号，请核对后保存。";
            });
            grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;grid.ColumnHeadersHeight=40;
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="原编号",DataPropertyName="Source",MaxInputLength=100,SortMode=DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="目标编号",DataPropertyName="Target",MaxInputLength=100,SortMode=DataGridViewColumnSortMode.NotSortable });
            layout.Controls.Add(grid,0,6);
            var actions=new FlowLayoutPanel { AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft };
            var cancel=new Button { Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel };
            var save=new Button { Text="保存并应用",AutoSize=true };var reset=new Button { Text="恢复内置默认",AutoSize=true };
            actions.Controls.Add(cancel);actions.Controls.Add(save);actions.Controls.Add(reset);layout.Controls.Add(actions,0,7);
            Controls.Add(layout);CancelButton=cancel;
            company.Leave+=(s,e)=>Attempt(()=>SwitchContext());
            ledger.SelectedIndexChanged+=(s,e)=> { if(!loading) Attempt(()=>SwitchContext()); };
            reload.Click+=(s,e)=>Attempt(()=> { if(SwitchContext() && ConfirmDiscard()) LoadContext(); });
            copy.Click+=(s,e)=>Attempt(()=> {
                if(!SwitchContext())return;
                // Lookup completes first: a missing company or wrong ledger must leave the grid untouched.
                var copied=CashFlowRules.CopyFrom(CashFlowRules.Load(file),sourceCompany.Text,activeLedger);
                SetRows(copied);restoreDefault=false;
                current.Text="已复制源公司 "+sourceCompany.Text.Trim()+" / "+activeLedger+" → 公司 "+activeCompany+"，请保存。";
            });
            reset.Click+=(s,e)=>Attempt(()=> {
                if(!SwitchContext())return;
                SetRows(CashFlowRules.EmptyMaps());restoreDefault=true;
                current.Text="公司 "+activeCompany+" / "+activeLedger+"：保存后将恢复该账簿的内置固定内容。";
            });
            grid.CellValueChanged+=(s,e)=> { if(!loading)restoreDefault=false; };
            grid.UserDeletedRow+=(s,e)=>restoreDefault=false;
            grid.DataError+=(s,e)=> { e.ThrowException=false;MessageBox.Show(this,"请输入文本编号。","输入检查"); };
            save.Click+=(s,e)=>Attempt(()=> {
                if(!SwitchContext())return;
                var config=CashFlowRules.Load(file);
                if(restoreDefault)
                {
                    // Validate company and ledger even when removing the last manual mapping.
                    CashFlowRules.ValidateScope(activeCompany,activeLedger);
                    config.RemoveAll(r=>r.CompanyCode==activeCompany && r.AccountType==activeLedger);
                }
                else
                {
                    var value=CashFlowRules.Validate(new[]{new CashFlowRule { CompanyCode=activeCompany,AccountType=activeLedger,Maps=ReadRows() }}).Single();
                    config.RemoveAll(r=>r.CompanyCode==activeCompany && r.AccountType==activeLedger);config.Add(value);
                }
                CashFlowRules.Save(file,config);DialogResult=DialogResult.OK;Close();
            });
            LoadContext();
        }
        private static FlowLayoutPanel Row(){return new FlowLayoutPanel { AutoSize=true,Dock=DockStyle.Fill,WrapContents=true };}
        private static void Add(FlowLayoutPanel p,string text,Control input)
        {p.Controls.Add(new Label {Text=text,AutoSize=true,Margin=new Padding(0,7,4,0)});p.Controls.Add(input);}
        private void Attempt(Action action)
        {try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"现金流设置未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
        private List<CashFlowMap> ReadRows()
        {
            if(!grid.EndEdit())throw new InvalidOperationException("请先完成当前编号的编辑。");
            if(grid.DataSource!=null)BindingContext[grid.DataSource].EndCurrentEdit();
            return items.Where(r=>!string.IsNullOrWhiteSpace(r.Source)||!string.IsNullOrWhiteSpace(r.Target)).Select(r=>r.Copy()).ToList();
        }
        private bool ConfirmDiscard()
        {
            var rows=ReadRows();
            bool dirty=restoreDefault || rows.Count!=original.Count || rows.Where((r,i)=>i<original.Count && (r.Source!=original[i].Source||r.Target!=original[i].Target)).Any();
            return !dirty || MessageBox.Show(this,"当前现金流有未保存修改，继续读取将放弃这些修改。", "切换现金流配置",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK;
        }
        private bool SwitchContext()
        {
            if(loading)return false;
            if(company.Text.Trim()==activeCompany && (string)ledger.SelectedItem==activeLedger)return true;
            if(activeCompany.Length==0 && company.Text.Trim().Length>0 && (string)ledger.SelectedItem==activeLedger)
            {
                var rows=ReadRows();
                bool edited=restoreDefault || rows.Count!=original.Count || rows.Where((r,i)=>i<original.Count && (r.Source!=original[i].Source||r.Target!=original[i].Target)).Any();
                if(edited) { activeCompany=company.Text.Trim();current.Text="当前维护：公司 "+activeCompany+" / "+activeLedger+"，请保存。";return true; }
            }
            if(!ConfirmDiscard())
            {
                loading=true;company.Text=activeCompany;ledger.SelectedItem=activeLedger;loading=false;return false;
            }
            LoadContext();return true;
        }
        private void LoadContext()
        {
            var config=CashFlowRules.Load(file);
            string selectedCompany=company.Text.Trim(),selectedLedger=(string)ledger.SelectedItem;
            var saved=config.SingleOrDefault(r=>r.CompanyCode==selectedCompany && r.AccountType==selectedLedger);
            SetRows(saved==null?CashFlowRules.EmptyMaps():saved.Maps);
            jsonInput.Clear();
            activeCompany=selectedCompany;activeLedger=selectedLedger;restoreDefault=false;original=items.Select(r=>r.Copy()).ToList();
            current.Text="当前维护：公司 "+(activeCompany.Length==0?"（未填写）":activeCompany)+" / "+activeLedger+"。"+(saved==null?"尚无手动配置，SQL使用内置固定内容。":"已读取本地配置。");
        }
        private void SetRows(IEnumerable<CashFlowMap> rows)
        {
            loading=true;items=new BindingList<CashFlowMap>(rows.Select(r=>r.Copy()).ToList());grid.DataSource=items;loading=false;
        }
    }
}
