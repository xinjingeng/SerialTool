using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows.Forms;

namespace SerialToolWithBESLog
{
    public partial class MainForm
    {
        private readonly Panel _library = new Panel { Dock=DockStyle.Fill, BackColor=Color.White, Padding=new Padding(5) };
        private readonly DataGridView _rows = new DataGridView();
        private readonly ComboBox _dest = new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Width=145 };
        private readonly ComboBox _category = new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Width=132 };
        private readonly TextBox _search = new TextBox { Width=125 };
        private readonly CheckBox _repeat = new CheckBox { Text="循环发送",AutoSize=true,Margin=new Padding(6,6,3,0) };
        private readonly Label _status = new Label { Dock=DockStyle.Bottom,Height=29,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.FromArgb(37,86,143),AutoEllipsis=true };
        private readonly Timer _timer = new Timer();
        private Button _start, _stop, _globalStop, _btnMultiSelect, _btnDeleteSelected;
        private bool _advanced, _multiSelect;
        private Panel _side;
        private Splitter _divider;
        private TabPage _libTab;
        private bool _allowLibTab;
        private int _lastTabIndex;
        private bool _dirty, _loading;
        private List<Shortcut> _batch;
        private SerialPortPane _output;
        private object _connection;
        private int _cursor, _round;
        private const string QueryExamples = @"@group 55 AA 查询示例
读软件版本|@hex 55 AA 02 01 01 01 00 00 FF
读硬件版本|@hex 55 AA 02 01 01 01 00 01 A1
读电量|@hex 55 AA 02 02 01 01 00 00 71
连接状态|@hex 55 AA 02 04 01 01 00 00 ED
获取蓝牙地址|@hex 55 AA 02 15 01 01 00 00 5C
获取蓝牙名|@hex 55 AA 02 16 01 01 00 00 12
获取颜色|@hex 55 AA 02 17 01 01 00 00 DF
获取频偏|@hex 55 AA 02 18 01 01 00 00 B0
获取 SN|@hex 55 AA 02 32 01 01 00 00 F5
获取 RTC|@hex 55 AA 02 2D 01 01 00 00 E6";
        private Button LibButton(FlowLayoutPanel bar,string text,Action action,bool primary=false)
        {
            var b=MakeToolButton(text,primary ? Color.FromArgb(23,103,194) : Color.FromArgb(233,240,248),primary ? Color.White : Color.FromArgb(35,65,101));
            b.Size=new Size(1,27); b.MinimumSize=new Size(0,27); b.Margin=new Padding(2,1,2,2);
            b.Click += delegate { try { action(); } catch(Exception ex){ ReportError(ex); } };
            bar.Controls.Add(b); return b;
        }
        private void ReportError(Exception ex)
        {
            _status.Text=ex.Message;
            MessageBox.Show(this,ex.Message,"指令库",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        private TabPage BuildLibrary(TabPage monitor)
        {
            _libTab=new TabPage("指令库 ▸"){BackColor=Color.White};
            _libTab.Controls.Add(_library);
            Shown+=delegate {
                if(!Environment.GetCommandLineArgs().Contains("--monitor")) MoveLibrary(true);
                if(Environment.GetCommandLineArgs().Contains("--open-configured"))
                    foreach(var p in _panes) if(!p.IsOpen) p.OpenPort();
            };
            _side=new Panel { Dock=DockStyle.Right,Width=680,Visible=false };
            _divider=new Splitter { Dock=DockStyle.Right,Width=5,MinSize=400,MinExtra=405,Visible=false,BackColor=Color.FromArgb(172,193,214) };
            monitor.Controls.Add(_divider); monitor.Controls.Add(_side);
            monitor.ClientSizeChanged += delegate {
                if (_side.Visible) FitLibraryWidth(monitor.ClientSize.Width);
            };
            _divider.SplitterMoved += delegate {
                if (monitor.ClientSize.Width > 0)
                    _libraryFraction = (double)_side.Width / monitor.ClientSize.Width;
            };
            _tabs.Selecting += (s, e) => {
                if (e.TabPage == _libTab && !_allowLibTab) {
                    e.Cancel = true;
                    if (_lastTabIndex == 0 && _side.Visible) MoveLibrary(false);
                    else {
                        if (_lastTabIndex != 0) BeginInvoke((Action)delegate { _tabs.SelectedIndex = 0; });
                        MoveLibrary(true);
                    }
                }
            };
            _tabs.SelectedIndexChanged += delegate {
                _lastTabIndex = _tabs.SelectedIndex;
                if (_tabs.SelectedTab==_libTab) MoveLibrary(false);
                if (_tabs.SelectedTab==monitor && _batch!=null && !_side.Visible) MoveLibrary(true);
                RefreshLibraryTargets();
            };
            var bar=new FlowLayoutPanel { Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Padding=new Padding(0,2,0,3) };
            var tools=new FlowLayoutPanel { Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Padding=new Padding(0,2,0,3) };
            bar.Controls.AddRange(new Control[]{_dest,_category,Caption("搜索"),_search});
            var more=LibButton(bar,"更多 ▾",delegate {});
            var actions=new ContextMenuStrip();
            Action<string,Action> add=(label,run)=>actions.Items.Add(label,null,delegate { try { run(); } catch(Exception ex){ReportError(ex);} });
            add("新增指令",AddNew);
            add("保存指令库    Ctrl+S",delegate {SaveLibrary();});
            add("导入",ImportRows); add("导出",ExportRows);
            actions.Items.Add(new ToolStripSeparator());
            add("显示 / 隐藏批量发送",delegate {
                if(_batch!=null) return;
                _advanced=!_advanced; tools.Visible=_advanced;
                _rows.Columns["use"].Visible=_multiSelect || _advanced;
                foreach(string col in new[]{"order","delay"}) _rows.Columns[col].Visible=_advanced;
                UpdateSummary();
            });
            add("切换整页 / 并排",ToggleLibrary);
            more.Click+=delegate { actions.Show(more,0,more.Height); };
            FormClosed+=delegate {actions.Dispose();};
            tools.Controls.Add(_repeat);
            LibButton(tools,"全选",delegate {SelectVisible(true);});
            LibButton(tools,"取消全选",delegate {SelectVisible(false);});
            _start=LibButton(tools,"发送选中",StartBatch,true);
            _stop=LibButton(tools,"停止",delegate {StopBatch("已停止");});
            _stop.Enabled=false; tools.Visible=false;
            var g=_rows;
            g.Dock=DockStyle.Fill; g.BackgroundColor=Color.White; g.BorderStyle=BorderStyle.None;
            g.AllowUserToAddRows=false; g.AllowUserToDeleteRows=false; g.AllowUserToResizeRows=false;
            g.RowHeadersVisible=false; g.MultiSelect=false; g.SelectionMode=DataGridViewSelectionMode.CellSelect;
            g.EditMode=DataGridViewEditMode.EditOnKeystrokeOrF2;
            g.EnableHeadersVisualStyles=false; g.ColumnHeadersHeight=Math.Max(34, Font.Height+14); g.RowTemplate.Height=Math.Max(32, Font.Height+12);
            g.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(222,234,247);
            g.ColumnHeadersDefaultCellStyle.ForeColor=Color.FromArgb(34,61,93);
            g.GridColor=Color.FromArgb(213,224,236);
            g.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(246,249,253);
            g.DefaultCellStyle.SelectionBackColor=Color.FromArgb(202,227,255);
            g.DefaultCellStyle.SelectionForeColor=Color.FromArgb(16,54,104);
            g.Columns.Add(new DataGridViewCheckBoxColumn { Name="use",HeaderText="选",Width=35 });
            g.Columns.Add(new DataGridViewCheckBoxColumn { Name="hex",HeaderText="HEX",Width=46,ThreeState=true,ToolTipText="勾选发原始字节，空白发文本，方块跟随串口设置" });
            g.Columns.Add(new DataGridViewTextBoxColumn { Name="body",HeaderText="指令内容",MinimumWidth=170, AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,DefaultCellStyle=new DataGridViewCellStyle {Font=new Font("Consolas",10f)} });
            g.Columns.Add(new DataGridViewButtonColumn { Name="send",HeaderText="点击发送",Width=120,FlatStyle=FlatStyle.Standard,ReadOnly=true });
            g.Columns.Add(new DataGridViewTextBoxColumn { Name="order",HeaderText="顺序",Width=50 });
            g.Columns.Add(new DataGridViewTextBoxColumn { Name="delay",HeaderText="延时 ms",Width=72 });
            g.Columns.Add(new DataGridViewTextBoxColumn { Name="group",HeaderText="分组",Width=112 });
            foreach(string col in new[]{"use","order","delay"}) g.Columns[col].Visible=false;
            foreach(DataGridViewColumn col in g.Columns) col.SortMode=DataGridViewColumnSortMode.NotSortable;
            g.CurrentCellDirtyStateChanged+=delegate { if(g.IsCurrentCellDirty && g.CurrentCell is DataGridViewCheckBoxCell) g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            g.CellValueChanged+=delegate { if(!_loading) { _dirty=true; UpdateSummary(); } };
            g.CellContentClick+=(s,e)=>{ if(e.RowIndex>=0 && e.ColumnIndex==3 && _batch==null) try { SendRow(g.Rows[e.RowIndex]); } catch(Exception ex){ReportError(ex);} };
            g.CellMouseDown+=(s,e)=>{ if(e.RowIndex>=0 && e.ColumnIndex>=0 && e.Button==MouseButtons.Right) g.CurrentCell=g.Rows[e.RowIndex].Cells[e.ColumnIndex]; };
            var menu=new ContextMenuStrip();
            menu.Items.Add("修改按钮名称",null,delegate { RenameRow(); });
            menu.Items.Add("填入串口输入框",null,delegate { if(g.CurrentRow!=null) try { FillRow(ReadRow(g.CurrentRow)); } catch(Exception ex){ReportError(ex);} });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("在上方新增指令",null,delegate { AddNewAt(false); });
            menu.Items.Add("在下方新增指令",null,delegate { AddNewAt(true); });
            menu.Items.Add("复制行",null,delegate { try { Duplicate(); } catch(Exception ex){ReportError(ex);} });
            menu.Items.Add("删除行",null,delegate { DeleteRow(); });
            g.ContextMenuStrip=menu;
            _category.SelectedIndexChanged+=delegate { FilterRows(); };
            _search.TextChanged+=delegate { FilterRows(); };
            _timer.Tick+=delegate { SendStep(); };
            FormClosed+=delegate { _timer.Dispose(); menu.Dispose(); };
            var statusBar=new Panel { Dock=DockStyle.Top,Height=31,BackColor=Color.AliceBlue,Padding=new Padding(6,3,4,3) };
            _status.Dock=DockStyle.Fill; _status.Padding=Padding.Empty; _status.BackColor=Color.Transparent;
            _btnMultiSelect=MakeToolButton("多选",Color.FromArgb(226,236,248),Color.FromArgb(35,65,101));
            _btnMultiSelect.AutoSize=false; _btnMultiSelect.Size=new Size(52,25); _btnMultiSelect.Dock=DockStyle.Right;
            _btnMultiSelect.Click+=delegate { ToggleMultiSelect(); };
            var btnGap=new Panel { Dock=DockStyle.Right,Width=5,BackColor=Color.Transparent };
            _btnDeleteSelected=MakeToolButton("删除",Color.FromArgb(220,226,234),Color.FromArgb(148,163,184));
            _btnDeleteSelected.AutoSize=false; _btnDeleteSelected.Size=new Size(52,25); _btnDeleteSelected.Dock=DockStyle.Right;
            _btnDeleteSelected.Enabled=false;
            _btnDeleteSelected.Click+=delegate { DeleteSelectedRows(); };
            statusBar.Controls.AddRange(new Control[]{_status,_btnMultiSelect,btnGap,_btnDeleteSelected});
            _library.Controls.AddRange(new Control[]{g,statusBar,tools,bar});
            return _libTab;
        }
        private void ToggleLibrary()
        {
            if(_side.Visible) { _allowLibTab=true; try { _tabs.SelectedTab=_libTab; } finally { _allowLibTab=false; } MoveLibrary(false); }
            else { _tabs.SelectedIndex=0; MoveLibrary(true); }
        }
        private double _libraryFraction = 0.46;
        private void FitLibraryWidth(int available)
        {
            // Reserve one complete channel even when restoring a maximized window.
            int preferred = (int)Math.Round(available * _libraryFraction);
            int limit = available - _divider.Width - _divider.MinExtra;
            _side.Width = Math.Max(_divider.MinSize, Math.Min(limit, Math.Min(900, preferred)));
        }
        private void MoveLibrary(bool side)
        {
            if(side) FitLibraryWidth(_side.Parent.ClientSize.Width);
            _side.Visible=_divider.Visible=side;
            if(_libTab!=null) _libTab.Text=side ? "指令库 ◂" : "指令库 ▸";
            if(_btnSideLibrary!=null)
            {
                _btnSideLibrary.Text=side ? "扩展指令集 ◂" : "扩展指令集 ▸";
                _btnSideLibrary.BackColor=side ? Color.FromArgb(13,148,136) : Color.FromArgb(204,251,241);
                _btnSideLibrary.ForeColor=side ? Color.White : Color.FromArgb(15,118,110);
                _btnSideLibrary.FlatAppearance.BorderColor=side ? Color.FromArgb(15,118,110) : Color.FromArgb(94,234,212);
            }
            if(_panes.Count==2 && EffectiveLayoutMode(2)==PaneLayoutMode.Auto && _grid.ColumnCount!=(side?1:2)) ArrangePanes();
            _library.Parent=side ? (Control)_side : _libTab;
            _rows.Columns["group"].Visible=!side;
            _rows.Columns["send"].Width=side?128:150;
            _quickBarContainer.Visible=!side && _chkShowQuick.Checked;

            RefreshLibraryTargets();
        }
        private void RefreshLibraryTargets()
        {
            if (_batch!=null) return;
            int i=_dest.SelectedIndex;
            _dest.Items.Clear();
            foreach(var p in _panes) _dest.Items.Add(p.Description+(p.IsOpen?"  已打开":"  未打开"));
            if(_panes.Count>0) _dest.SelectedIndex=i>=0 && i<_panes.Count ? i : Math.Max(0,_panes.IndexOf(_activePane));
        }
        private SerialPortPane Destination()
        {
            if(_dest.SelectedIndex<0 || _dest.SelectedIndex>=_panes.Count) throw new Exception("请选择一个通道");
            return _panes[_dest.SelectedIndex];
        }
        private void LoadLibrary(string content)
        {
            try {
                if(!File.Exists(Path.Combine(_baseDir,"commands_v3.saved")) && !content.Contains("@group 55 AA 查询示例")) content+="\n"+QueryExamples;
                RebuildQuickButtons(content);
                foreach(var c in _commands) InsertRow(c);
                RefreshGroups(); _dirty=false; UpdateSummary();
            } catch(Exception ex) { _allowLibTab=true; try { _tabs.SelectedTab=_libTab; } finally { _allowLibTab=false; } ReportError(ex); }
        }
        private DataGridViewRow InsertRow(Shortcut c, int index=-1)
        {
            _loading=true;
            try {
                object hex=c.Hex.HasValue ? (object)(c.Hex.Value ? CheckState.Checked : CheckState.Unchecked) : CheckState.Indeterminate;
                if(index>=0 && index<_rows.Rows.Count)
                {
                    _rows.Rows.Insert(index,c.Selected,hex,c.Body,c.Label,c.Order.ToString(),c.Delay.ToString(),c.Group);
                    return _rows.Rows[index];
                }
                int i=_rows.Rows.Add(c.Selected,hex,c.Body,c.Label,c.Order.ToString(),c.Delay.ToString(),c.Group);
                return _rows.Rows[i];
            } finally { _loading=false; }
        }
        private IEnumerable<DataGridViewRow> Rows { get { return _rows.Rows.Cast<DataGridViewRow>(); } }
        private void RefreshGroups()
        {
            string prev=_category.Text;
            _category.Items.Clear(); _category.Items.Add("全部分组");
            foreach(string group in Rows.Select(r=>Convert.ToString(r.Cells[6].Value)).Distinct()) _category.Items.Add(group);
            _category.SelectedIndex=_category.Items.Contains(prev)?_category.Items.IndexOf(prev):0;
        }
        private void FilterRows()
        {
            if(_loading || _batch!=null) return;
            _rows.EndEdit(); _rows.CurrentCell=null;
            foreach(var r in Rows)
                r.Visible=(_category.SelectedIndex<=0 || Convert.ToString(r.Cells[6].Value)==_category.Text) &&
                    (r.Cells[2].Value+" "+r.Cells[3].Value+" "+r.Cells[6].Value).IndexOf(_search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
            UpdateSummary();
        }
        private void UpdateSummary()
        {
            if(_batch!=null) return;
            bool showSelect=_multiSelect || _advanced;
            int selected=showSelect ? Rows.Count(r=>r.Visible && Equals(r.Cells[0].Value,true)) : 0;
            _status.ForeColor=Color.SteelBlue;
            _status.Text=(_dirty ? "● 未保存   " : "")+Rows.Count(r=>r.Visible)+" 条   ·   点击名称发送，右键编辑"+(showSelect ? "   已选 "+selected+" 条" : "");
            UpdateSelectionButtons(selected);
        }
        private void UpdateSelectionButtons(int selected)
        {
            if(_btnMultiSelect!=null)
            {
                _btnMultiSelect.Enabled=_batch==null;
                _btnMultiSelect.BackColor=_multiSelect ? Color.FromArgb(202,227,255) : Color.FromArgb(226,236,248);
                _btnMultiSelect.ForeColor=_multiSelect ? Color.FromArgb(21,85,164) : Color.FromArgb(35,65,101);
            }
            if(_btnDeleteSelected!=null)
            {
                bool canDelete=_batch==null && (_multiSelect || _advanced) && selected>0;
                _btnDeleteSelected.Enabled=canDelete;
                _btnDeleteSelected.BackColor=canDelete ? Color.FromArgb(214,54,56) : Color.FromArgb(220,226,234);
                _btnDeleteSelected.ForeColor=canDelete ? Color.White : Color.FromArgb(148,163,184);
            }
        }
        private void ToggleMultiSelect()
        {
            if(_batch!=null) return;
            _multiSelect=!_multiSelect;
            _rows.Columns["use"].Visible=_multiSelect || _advanced;
            UpdateSummary();
        }
        private void DeleteSelectedRows(bool confirm=true)
        {
            if(_batch!=null) return;
            _rows.EndEdit();
            var targets=Rows.Where(r=>r.Visible && Equals(r.Cells[0].Value,true)).ToList();
            if(targets.Count==0) return;
            if(confirm && MessageBox.Show(this,"确定删除选中的 "+targets.Count+" 条指令？","批量删除",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
                return;
            _loading=true;
            try { foreach(var r in targets) _rows.Rows.Remove(r); }
            finally { _loading=false; }
            _dirty=true; RefreshGroups(); UpdateSummary();
        }
        private void SelectVisible(bool value)
        {
            if(_batch!=null) return;
            _loading=true;
            foreach(var r in Rows.Where(r=>r.Visible)) r.Cells[0].Value=value;
            _loading=false; _dirty=true; UpdateSummary();
        }
        private void Reveal(DataGridViewRow r)
        {
            _dirty=true; _search.Clear(); RefreshGroups(); _category.SelectedIndex=0;
            _rows.CurrentCell=r.Cells[2]; _rows.BeginEdit(true); UpdateSummary();
        }
        private void AddNew()
        {
            if(_batch!=null) return;
            Reveal(InsertRow(new Shortcut{ Group=_category.SelectedIndex>0?_category.Text:"我的指令",Label="新指令",Body="",Hex=true }));
        }
        private void AddNewAt(bool below)
        {
            if(_batch!=null) return;
            if(_rows.CurrentRow==null) { AddNew(); return; }
            int targetIndex=_rows.CurrentRow.Index+(below ? 1 : 0);
            string group=Convert.ToString(_rows.CurrentRow.Cells[6].Value);
            if(string.IsNullOrWhiteSpace(group)) group=_category.SelectedIndex>0?_category.Text:"我的指令";
            var row=InsertRow(new Shortcut{ Group=group,Label="新指令",Body="",Hex=true },targetIndex);
            _dirty=true;
            if(_search.Text.Length>0) _search.Clear();
            RefreshGroups();
            _rows.CurrentCell=row.Cells[2];
            _rows.BeginEdit(true);
            UpdateSummary();
        }
        private void Duplicate()
        {
            if(_batch!=null || _rows.CurrentRow==null) return;
            var c=ReadRow(_rows.CurrentRow); c.Selected=false; c.Label+=" 副本"; Reveal(InsertRow(c));
        }
        private void DeleteRow()
        {
            if(_batch!=null || _rows.CurrentRow==null) return;
            if(MessageBox.Show(this,"删除「"+_rows.CurrentRow.Cells[3].Value+"」？","删除指令",MessageBoxButtons.YesNo)==DialogResult.Yes)
            { _rows.Rows.Remove(_rows.CurrentRow); _dirty=true; RefreshGroups(); UpdateSummary(); }
        }
        private void RenameRow()
        {
            if(_batch!=null || _rows.CurrentRow==null) return;
            var cell=_rows.CurrentRow.Cells[3];
            using(var dlg=new Form {Text="修改按钮名称",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(340,86),Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false})
            {
                var t=new TextBox{Text=Convert.ToString(cell.Value),Left=12,Top=10,Width=316};
                var ok=new Button{Text="确定",Left=249,Top=46,DialogResult=DialogResult.OK};
                dlg.Controls.AddRange(new Control[]{t,ok}); dlg.AcceptButton=ok;
                if(dlg.ShowDialog(this)==DialogResult.OK && t.Text.Trim().Length>0) cell.Value=t.Text.Trim();
            }
        }
        private Shortcut ReadRow(DataGridViewRow r)
        {
            _rows.EndEdit();
            string prefix="第 "+(r.Index+1)+" 行  ";
            int order,delay;
            if(!int.TryParse(Convert.ToString(r.Cells[4].Value),out order)||order<0) throw new FormatException(prefix+"顺序需为非负整数");
            if(!int.TryParse(Convert.ToString(r.Cells[5].Value),out delay)||delay<0||delay>3600000) throw new FormatException(prefix+"延时应为 0～3600000 ms");
            var state=(CheckState)r.Cells[1].FormattedValue;
            var c=new Shortcut { Group=Convert.ToString(r.Cells[6].Value).Trim(),Label=Convert.ToString(r.Cells[3].Value).Trim(),Body=Convert.ToString(r.Cells[2].Value).Trim(),Selected=Equals(r.Cells[0].Value,true),Order=order,Delay=delay,Hex=state==CheckState.Indeterminate ? (bool?)null : state==CheckState.Checked };
            if(c.Group.Length==0||c.Label.Length==0||c.Body.Length==0||c.Label.Contains("|")||c.Label.StartsWith("#")||c.Label.StartsWith("@group ",StringComparison.OrdinalIgnoreCase)) throw new FormatException(prefix+"请检查分组、名称和指令内容");
            if(c.Hex==true && !c.Body.Contains("{参数}")) try { SerialPortPane.ParseHex(c.Body); } catch(Exception ex) { throw new FormatException(prefix+ex.Message); }
            return c;
        }
        private string SerializeRows()
        {
            var text=new StringBuilder("# SerialTool  指令库 · #@row 顺序 延时(ms) 选中\r\n");
            string group=null;
            foreach(var r in Rows) {
                var c=ReadRow(r);
                if(group!=c.Group) { group=c.Group; text.AppendLine("@group "+group); }
                text.AppendLine("#@row "+c.Order+" "+c.Delay+" "+(c.Selected?1:0));
                text.AppendLine(c.Label+"|"+(c.Hex==true?"@hex ":c.Hex==false?"@text ":"")+c.Body);
            }
            return text.ToString();
        }
        private bool SaveLibrary()
        {
            try {
                string text=SerializeRows(); Shortcut.Parse(text);
                string temp=_quickCmdFile+".new";
                File.WriteAllText(temp,text,Encoding.UTF8);
                if(File.Exists(_quickCmdFile)) File.Replace(temp,_quickCmdFile,_quickCmdFile+".bak");
                else File.Move(temp,_quickCmdFile);
                File.WriteAllText(Path.Combine(_baseDir,"commands_v3.saved"),"3");
                RebuildQuickButtons(text); _dirty=false; RefreshGroups(); UpdateSummary(); return true;
            } catch(Exception ex) {ReportError(ex); return false;}
        }
        private bool ConfirmLibraryClose()
        {
            _rows.EndEdit();
            if(!_dirty) return true;
            var result=MessageBox.Show(this,"保存指令库的更改吗？","退出",MessageBoxButtons.YesNoCancel);
            return result==DialogResult.No || (result==DialogResult.Yes && SaveLibrary());
        }
        private DialogResult PromptImportMode(int importCount, int existingCount)
        {
            using(var dlg=new Form {
                Text="导入指令库",
                StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(420,148),
                Font=Font,
                FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,
                MinimizeBox=false,
                BackColor=Color.White
            })
            {
                var msg=new Label {
                    Text="识别到 "+importCount+" 条可导入指令，当前指令库已有 "+existingCount+" 条指令。\r\n\r\n请选择导入方式：\r\n• 尾部追加：保留现有指令，新指令添加到末尾\r\n• 全部覆盖：清空当前指令列表，仅保留本次导入的指令",
                    Left=16, Top=14, Width=388, Height=86,
                    ForeColor=Color.FromArgb(30,41,59)
                };
                var btnAppend=new Button {
                    Text="尾部追加", Left=114, Top=108, Width=92, Height=28,
                    FlatStyle=FlatStyle.Flat, BackColor=Color.FromArgb(23,103,194), ForeColor=Color.White,
                    DialogResult=DialogResult.No, Cursor=Cursors.Hand
                };
                btnAppend.FlatAppearance.BorderSize=0;
                var btnReplace=new Button {
                    Text="全部覆盖", Left=214, Top=108, Width=92, Height=28,
                    FlatStyle=FlatStyle.Flat, BackColor=Color.FromArgb(214,54,56), ForeColor=Color.White,
                    DialogResult=DialogResult.Yes, Cursor=Cursors.Hand
                };
                btnReplace.FlatAppearance.BorderSize=0;
                var btnCancel=new Button {
                    Text="取消", Left=314, Top=108, Width=90, Height=28,
                    FlatStyle=FlatStyle.Flat, BackColor=Color.FromArgb(232,238,245), ForeColor=Color.FromArgb(30,41,59),
                    DialogResult=DialogResult.Cancel, Cursor=Cursors.Hand
                };
                btnCancel.FlatAppearance.BorderSize=0;
                dlg.Controls.AddRange(new Control[]{msg,btnAppend,btnReplace,btnCancel});
                dlg.AcceptButton=btnAppend;
                dlg.CancelButton=btnCancel;
                return dlg.ShowDialog(this);
            }
        }
        private void ImportRows()
        {
            if(_batch!=null) return;
            using(var d=new OpenFileDialog{Filter="所有文件 (*.*)|*.*|常见指令文件|*.txt;*.ini;*.csv;*.tsv;*.json;*.cfg;*.conf;*.cmd;*.dat|文本与指令 (*.txt;*.cmd)|*.txt;*.cmd|INI / SSCOM 配置 (*.ini;*.cfg)|*.ini;*.cfg|CSV / TSV 表格 (*.csv;*.tsv)|*.csv;*.tsv|JSON 文件 (*.json)|*.json"})
            {
                if(d.ShowDialog(this)!=DialogResult.OK) return;
                int skipped;
                var items=CommandImporter.ImportFile(d.FileName,out skipped);
                if(items.Count==0) throw new FormatException("未在文件中识别到可导入的指令");
                bool replace=false;
                if(_rows.Rows.Count>0)
                {
                    var mode=PromptImportMode(items.Count,_rows.Rows.Count);
                    if(mode==DialogResult.Cancel) return;
                    replace=(mode==DialogResult.Yes);
                }
                if(replace) _rows.Rows.Clear();
                foreach(var c in items) InsertRow(c);
                _dirty=true; _search.Clear(); RefreshGroups(); _category.SelectedIndex=0; UpdateSummary();
                _status.ForeColor=Color.FromArgb(9,102,85);
                _status.Text=(replace ? "已覆盖导入 " : "已追加导入 ")+items.Count+" 条指令"+(skipped>0 ? "（跳过 "+skipped+" 行无效内容）" : "")+"   ·   请点击「保存指令库」生效";
            }
        }
        private void ExportRows()
        {
            string text=SerializeRows();
            using(var d=new SaveFileDialog{Filter="SerialTool 文本|*.txt|SerialTool INI|*.ini",FileName="SerialCommands"})
            {
                if(d.ShowDialog(this)!=DialogResult.OK) return;
                if(Path.GetExtension(d.FileName).Equals(".ini",StringComparison.OrdinalIgnoreCase)) text="[SerialTool]\r\nData="+Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
                File.WriteAllText(d.FileName,text,Encoding.UTF8);
            }
        }
        private void FillRow(Shortcut c)
        {
            var p=Destination(); _tabs.SelectedIndex=0; p.FillCommand(c.Body,c.Hex);
        }
        private void ShowFeedback(SerialPortPane pane,string message,bool error)
        {
            if(_batch!=null || _dest.SelectedIndex!=_panes.IndexOf(pane)) return;
            _status.ForeColor=error?Color.Firebrick:Color.FromArgb(9,102,85);
            _status.Text=DateTime.Now.ToString("HH:mm:ss.fff")+"   "+pane.Description+"   "+message;
        }
        private void SendRow(DataGridViewRow row)
        {
            var c=ReadRow(row); var p=Destination();
            if(c.Body.Contains("{参数}")) { FillRow(c); return; }
            if(!p.IsOpen) { _tabs.SelectedIndex=0; MoveLibrary(true); p.FocusCommandInput(); ShowFeedback(p,"串口未打开，请先点击「打开」",true); return; }
            if(System.Text.RegularExpressions.Regex.IsMatch(c.Body,@"(?i)\b(reboot|reset|shutdown|erase|format|poweroff)\b") &&
               MessageBox.Show(this,p.Description+"\n"+c.Body,"确认发送",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
            p.SendCommand(c.Body,true,c.Hex,c.Label);
        }
        private List<Shortcut> SelectedBatch()
        {
            _rows.EndEdit();
            return Rows.Where(r=>r.Visible && Equals(r.Cells[0].Value,true)).Select(ReadRow).OrderBy(c=>c.Order).ToList();
        }
        private void StartBatch()
        {
            if(_batch!=null) return;
            var items=SelectedBatch();
            if(items.Count==0) { _status.Text="请先勾选左侧「选」列"; return; }
            var p=Destination();
            if(!p.IsOpen) { _status.Text=p.Description+"  未打开，请先打开串口"; return; }
            foreach(var c in items) {
                if(c.Body.Contains("{参数}")) throw new Exception("「"+c.Label+"」需要先填写参数");
                if(c.Hex==null) c.Hex=p.ExportConfig().HexSend;
                if(c.Hex==true) SerialPortPane.ParseHex(c.Body);
            }
            string summary=string.Join(" → ",items.Take(10).Select(c=>c.Label))+(items.Count>10?" …":"");
            if(MessageBox.Show(this,p.Description+"   "+items.Count+" 条   "+(_repeat.Checked?"循环至手动停止":"执行一次")+"\n\n"+summary+"\n\n按 Esc 可停止。","确认批量发送",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
            _output=p; _connection=p.Connection; _batch=items; _cursor=0; _round=1;
            _dest.Enabled=_start.Enabled=_repeat.Enabled=_category.Enabled=_search.Enabled=false;
            _rows.ReadOnly=true; _stop.Enabled=_globalStop.Visible=true;
            UpdateSelectionButtons(0);
            SendStep();
        }
        private void SendStep()
        {
            _timer.Stop();
            if(_batch==null) return;
            if(!_output.IsOpen || _output.Connection!=_connection) { StopBatch("连接已改变，已停止"); return; }
            if(_output.Waking) { _timer.Interval=80; _timer.Start(); return; }
            if(_cursor==_batch.Count && !_repeat.Checked) { StopBatch("已完成 "+_cursor+" 条指令"); return; }
            if(_cursor==_batch.Count) { _cursor=0; _round++; }
            var c=_batch[_cursor++];
            if(!_output.SendCommand(c.Body,false,c.Hex)) { StopBatch("发送失败，已停止  "+c.Label); return; }
            _status.Text=_output.Description+"    第 "+_round+" 轮    "+_cursor+" / "+_batch.Count+"    "+c.Label+"    Esc 停止";
            if(_cursor==_batch.Count && !_repeat.Checked && !_output.Waking) { StopBatch("已完成 "+_cursor+" 条指令"); return; }
            _timer.Interval=Math.Max(1,c.Delay); _timer.Start();
        }
        private void StopBatch(string message)
        {
            if(_batch==null) return;
            _timer.Stop(); _output.CancelWake(); _batch=null; _connection=null; _output=null;
            _dest.Enabled=_start.Enabled=_repeat.Enabled=_category.Enabled=_search.Enabled=true;
            _rows.ReadOnly=false; _rows.Columns[3].ReadOnly=true; _stop.Enabled=_globalStop.Visible=false;
            _status.Text=message; RefreshLibraryTargets(); UpdateSelectionButtons((_multiSelect || _advanced) ? Rows.Count(r=>r.Visible && Equals(r.Cells[0].Value,true)) : 0);
        }
    }
}
