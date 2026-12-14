using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SerialToolWithBESLog
{
    internal sealed class Shortcut
    {
        public string Group, Label, Body;
        public bool? Hex;
        public int Order, Delay = 1000;
        public bool Selected;
        public static List<Shortcut> Parse(string text)
        {
            var list = new List<Shortcut>();
            string group = "我的指令";
            int number = 0, order = 0, delay = 1000; bool selected = false;
            foreach (string raw in text.Split('\n'))
            {
                number++;
                string line = raw.Trim();
                if (line.StartsWith("#@row ")) {
                    var fields = line.Split(' ');
                    if (fields.Length != 4 || !int.TryParse(fields[1],out order) || !int.TryParse(fields[2],out delay) || order < 0 || delay < 0 || delay > 3600000) throw new FormatException("行参数无效 " + number);
                    selected = fields[3]=="1"; continue;
                }
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("@group ", StringComparison.OrdinalIgnoreCase))
                {
                    group = line.Substring(7).Trim();
                    continue;
                }
                int split = line.IndexOf('|');
                string label = split < 0 ? line : line.Substring(0, split).Trim();
                string body = split < 0 ? line : line.Substring(split + 1).Trim();
                bool? hex = null;
                if (body.StartsWith("@hex ", StringComparison.OrdinalIgnoreCase)) hex = true;
                if (body.StartsWith("@text ", StringComparison.OrdinalIgnoreCase)) hex = false;
                if (hex.HasValue) body = body.Substring(body.IndexOf(' ') + 1).Trim();
                try
                {
                    if (label.Length == 0 || body.Length == 0) throw new FormatException("名称和内容不能为空");
                    if (hex == true && !body.Contains("{参数}")) SerialPortPane.ParseHex(body);
                }
                catch (Exception ex) { throw new FormatException("第 " + number + " 行  " + ex.Message); }
                list.Add(new Shortcut { Group = group, Label = label, Body = body, Hex = hex, Order = order, Delay = delay, Selected = selected });
                order = 0; delay = 1000; selected = false;
            }
            return list;
        }
    }

    public partial class MainForm
    {
        private readonly ToolTip _tips = new ToolTip { AutoPopDelay = 12000 };
        private readonly ComboBox _groups = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 126 };
        private readonly TextBox _filter = new TextBox { Width = 132 };
        private readonly Label _preview = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(69,89,113) };
        private List<Shortcut> _commands = new List<Shortcut>();
        private const string Samples = @"@group BES 调试
串口回显|@text [test,12,34]
自定义回显|@text [test,{参数}]
蓝牙状态|@text [BLE,ble_dump_status]
过滤表容量|@text [BLE,ble_filter_size]
解析表容量|@text [BLE,ble_resl_size]
@group AT 查询
通信测试|@text AT
设备信息|@text ATI
厂商|@text AT+CGMI
型号|@text AT+CGMM
固件版本|@text AT+CGMR
信号质量|@text AT+CSQ
@group Shell 查询
系统信息|@text uname -a
运行时间|@text uptime
存储空间|@text df -h
当前目录|@text pwd
目录列表|@text ls -l
@group HEX 输入
自定义字节|@hex {参数}";
        private void BuildDock(TabPage page)
        {
            _quickBarContainer = new Panel { Dock = DockStyle.Bottom, Height = 105, BackColor = Color.White, Padding = new Padding(9,5,9,3) };
            var top = new Panel { Dock = DockStyle.Top, Height = 33 };
            var filters = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
            _cbQuickTarget = new ComboBox { Width = 111, DropDownStyle = ComboBoxStyle.DropDownList };
            _cbQuickTarget.Items.AddRange(new object[]{"当前通道","全部已开"});
            _cbQuickTarget.SelectedIndex = 0;
            filters.Controls.AddRange(new Control[]{ Caption("发送至"), _cbQuickTarget, Caption("分组"), _groups, Caption("搜索"), _filter });
            var edit = MakeToolButton("侧边指令库", Color.FromArgb(225,239,255), Color.FromArgb(21,85,164));
            edit.Dock = DockStyle.Right;
            edit.Click += delegate { ToggleLibrary(); };
            top.Controls.Add(_preview);
            top.Controls.Add(filters);
            top.Controls.Add(edit);
            _quickFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, Padding = new Padding(0,1,0,0) };
            _quickBarContainer.Controls.Add(_quickFlow);
            _quickBarContainer.Controls.Add(top);
            var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _grid.Dock = DockStyle.None;
            _grid.Margin = Padding.Empty;
            viewport.Controls.Add(_grid);
            viewport.SizeChanged += delegate { FitGrid(); };
            page.Controls.Add(viewport);
            page.Controls.Add(_quickBarContainer);
            _groups.SelectedIndexChanged += delegate { RenderCommands(); };
            _filter.TextChanged += delegate { RenderCommands(); };
            _cbQuickTarget.SelectedIndexChanged += delegate { ShowTarget(); };
            _filter.KeyDown += (s,e) => { if (e.KeyCode == Keys.Escape) { _filter.Clear(); e.SuppressKeyPress = true; } };
        }
        private void FitGrid()
        {
            var host = _grid.Parent;
            if (host == null) return;
            int width = 395 * _grid.ColumnCount, height = 265 * _grid.RowCount;
            int availableWidth = host.Width, availableHeight = host.Height;
            if (width > availableWidth) availableHeight -= SystemInformation.HorizontalScrollBarHeight;
            if (height > availableHeight) availableWidth -= SystemInformation.VerticalScrollBarWidth;
            if (width > availableWidth) availableHeight = host.Height-SystemInformation.HorizontalScrollBarHeight;
            _grid.Size = new Size(Math.Max(width,availableWidth), Math.Max(height,availableHeight));
            host.PerformLayout();
        }
        private static Label Caption(string s)
        {
            return new Label { Text = s, AutoSize = true, Margin = new Padding(4,6,2,0), ForeColor = Color.FromArgb(54,72,93) };
        }
        private void ShowTarget()
        {
            if (_cbQuickTarget == null) return;
            int i = _cbQuickTarget.SelectedIndex;
            var p = i >= 2 && i-2 < _panes.Count ? _panes[i-2] : _activePane;
            _preview.Text = i == 1 ? "群发 · 仅已打开的串口" : (p == null ? "" : "目标 " + p.Description);
            _preview.ForeColor = i == 1 ? Color.Firebrick : Color.FromArgb(28,88,156);
        }
        private void RebuildQuickButtons(string content)
        {
            _commands = Shortcut.Parse(content);
            string previous = _groups.Text;
            _groups.Items.Clear();
            _groups.Items.Add("全部分组");
            foreach (var g in _commands.Select(c=>c.Group).Distinct()) _groups.Items.Add(g);
            _groups.SelectedIndex = _groups.Items.Contains(previous) ? _groups.Items.IndexOf(previous) : Math.Min(1,_groups.Items.Count-1);
            RenderCommands();
        }
        private void RenderCommands()
        {
            _quickFlow.SuspendLayout();
            _tips.RemoveAll();
            while (_quickFlow.Controls.Count > 0) _quickFlow.Controls[0].Dispose();
            foreach (var c in _commands)
            {
                if (_groups.SelectedIndex > 0 && c.Group != _groups.Text) continue;
                if ((c.Label+" "+c.Body+" "+c.Group).IndexOf(_filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)<0) continue;
                var item = c;
                bool param = c.Body.Contains("{参数}");
                var b = MakeToolButton(c.Label + (param ? "…" : ""), Color.FromArgb(231,241,251), Color.FromArgb(24,71,120));
                b.UseMnemonic = false;
                b.Margin = new Padding(2,1,4,2);
                _tips.SetToolTip(b, c.Body + "\n左键发送 · 右键填入当前通道" + (param ? "\n需要填写参数，回车后发送" : ""));
                b.Click += delegate { RunShortcut(item, param); };
                b.MouseUp += (s,e) => { if (e.Button == MouseButtons.Right) RunShortcut(item,true); };
                _quickFlow.Controls.Add(b);
            }
            if (_quickFlow.Controls.Count == 0) _quickFlow.Controls.Add(Caption("没有匹配的指令，请切换分组或修改搜索内容"));
            _quickFlow.ResumeLayout(true);
        }
        private void RunShortcut(Shortcut c, bool fill)
        {
            int index = _cbQuickTarget.SelectedIndex;
            var target = index >= 2 ? _panes[index-2] : _activePane;
            if (target == null) return;
            if (fill)
            {
                if (index == 1) { _preview.Text = "填入前请先选择单个通道"; return; }
                target.FillCommand(c.Body,c.Hex);
                return;
            }
            var ports = index == 1 ? _panes.Where(p=>p.IsOpen).ToArray() : new[]{target};
            if (ports.Length == 0) { target.AppendSystemMessage("没有已打开的串口"); return; }
            if (index == 1 || System.Text.RegularExpressions.Regex.IsMatch(c.Body, @"(?i)\b(reboot|reset|shutdown|erase|format|poweroff)\b"))
                if (MessageBox.Show(this, string.Join("、",ports.Select(p=>p.Description)) + "\n\n" + c.Body,"确认发送",MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
            foreach (var p in ports) p.SendCommand(c.Body,true,c.Hex);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape && _batch != null) { StopBatch("已停止"); return true; }
            if (key == Keys.Escape && _panes.Any(p=>p.Waking)) { foreach(var pane in _panes) pane.CancelWake(); return true; }
            if (_library.ContainsFocus && key == (Keys.Control|Keys.S)) { SaveLibrary(); return true; }
            if (!_library.ContainsFocus && _tabs.SelectedIndex == 0 && _activePane != null)
            {
                if (key == (Keys.Control|Keys.F)) { _activePane.ShowFind(); return true; }
                if (key == (Keys.Control|Keys.L)) { _activePane.ClearAllLogs(); return true; }
                if (key == (Keys.Control|Keys.K)) { _chkShowQuick.Checked = true; _groups.SelectedIndex = 0; _filter.Focus(); _filter.SelectAll(); return true; }
                if (key == Keys.F3 || key == (Keys.Shift|Keys.F3)) { _activePane.FindNext(key != Keys.F3); return true; }
            }
            return base.ProcessCmdKey(ref msg,key);
        }
    }
}
