using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SerialToolWithBESLog
{
    public partial class MainForm : Form
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int DBT_DEVICEARRIVAL = 0x8000;
        private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

        private readonly string _baseDir = AppDomain.CurrentDomain.BaseDirectory;
        private readonly string _keywordFile;
        private readonly string _quickCmdFile;
        private readonly string _configV2File;
        private readonly string _legacyConfigFile;

        private readonly List<SerialPortPane> _panes = new List<SerialPortPane>();
        private readonly PortConfig[] _savedPortConfigs = new PortConfig[4];
        private List<string> _keywords = new List<string>();
        private SerialPortPane _activePane;

        private ComboBox _cbPortCount;
        private CheckBox _chkShowKey;
        private CheckBox _chkSilentSave;
        private CheckBox _chkShowQuick;
        private Label _lblActiveHint;

        private TabControl _tabs;
        private TableLayoutPanel _grid;
        private Panel _quickBarContainer;
        private FlowLayoutPanel _quickFlow;
        private ComboBox _cbQuickTarget;

        private RichTextBox _rtKeyWordEditor;
        

        public MainForm()
        {
            _keywordFile = Path.Combine(_baseDir, "KeyWord.txt");
            _quickCmdFile = Path.Combine(_baseDir, "QuickCmd.txt");
            _configV2File = Path.Combine(_baseDir, "config_v2.ini");
            _legacyConfigFile = Path.Combine(_baseDir, "config.ini");

            for (int i = 0; i < _savedPortConfigs.Length; i++)
                _savedPortConfigs[i] = new PortConfig();

            Text = "SerialTool   ·   串口工作台";
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(typeof(MainForm).Assembly.Location);
            AutoScaleMode = AutoScaleMode.None;
            Width = Math.Min(1440, Screen.PrimaryScreen.WorkingArea.Width);
            Height = Math.Min(900, Screen.PrimaryScreen.WorkingArea.Height);
            MinimumSize = new Size(860, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            ForeColor = Color.FromArgb(31,49,70);
            BackColor = Color.FromArgb(241, 245, 249);

            BuildUi();
            LoadKeywords();
            LoadQuickCommands();
            LoadAppConfig();
            FormClosed += delegate { _tips.Dispose(); };

            FormClosing += (s, e) =>
            {
                StopBatch("已停止");
                if (!ConfirmLibraryClose()) { e.Cancel = true; return; }
                SaveAppConfig();
                foreach (var p in _panes) p.ClosePort(false);
            };
        }

        private void BuildUi()
        {
            // Top Global Toolbar
            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                BackColor = Color.White,
                Padding = new Padding(10, 7, 10, 6)
            };
            toolbar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(220, 226, 234)))
                    e.Graphics.DrawLine(pen, 0, toolbar.Height - 1, toolbar.Width, toolbar.Height - 1);
            };

            var lblCount = new Label
            {
                Text = "通道",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Margin = new Padding(0, 5, 4, 2)
            };
            _cbPortCount = new ComboBox
            {
                Width = 64,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 2, 10, 2)
            };
            _cbPortCount.Items.AddRange(new object[] { "1 路", "2 路", "3 路", "4 路" });
            _cbPortCount.SelectedIndexChanged += (s, e) => ApplyPortCount(_cbPortCount.SelectedIndex + 1);

            var options = MakeToolButton("更多  ▾",Color.AliceBlue,Color.FromArgb(35,65,101));
            _chkShowKey = new CheckBox
            {
                Text = "关键词",
                Checked = true,
                AutoSize = true,
                Margin = new Padding(10, 5, 6, 2)
            };
            _chkShowKey.CheckedChanged += (s, e) =>
            {
                foreach (var p in _panes) p.SetKeywordPanelVisible(_chkShowKey.Checked);
            };

            _chkShowQuick = new CheckBox
            {
                Text = "指令栏",
                Checked = true,
                AutoSize = true,
                Margin = new Padding(4, 5, 6, 2)
            };
            _chkShowQuick.CheckedChanged += (s, e) =>
            {
                if (_quickBarContainer != null) _quickBarContainer.Visible = _chkShowQuick.Checked && !_side.Visible;
            };

            _chkSilentSave = new CheckBox
            {
                Text = "仅写文件",
                Checked = false,
                AutoSize = true,
                Margin = new Padding(4, 5, 8, 2)
            };

            _lblActiveHint = new Label
            {
                Text = "当前焦点: 串口 1 (A)",
                AutoSize = true,
                ForeColor = Color.FromArgb(100, 116, 139),
                Margin = new Padding(8, 5, 0, 2)
            };

            var sideButton = MakeToolButton("侧边指令库",Color.AliceBlue,Color.FromArgb(21,85,164));
            sideButton.Click += delegate {
                if (_tabs.SelectedIndex==0 && _side.Visible) MoveLibrary(false);
                else { _tabs.SelectedIndex=0; MoveLibrary(true); }
            };
            _globalStop=MakeToolButton("停止序列",Color.Firebrick,Color.White);
            _globalStop.Visible=false;
            _globalStop.Click+=delegate { StopBatch("已停止"); };
            var optionsMenu=new ContextMenuStrip();
            optionsMenu.Items.Add("全部打开",null,delegate { foreach(var p in _panes) if(!p.IsOpen) p.OpenPort(); });
            optionsMenu.Items.Add("全部关闭",null,delegate { foreach(var p in _panes) p.ClosePort(true); });
            optionsMenu.Items.Add("清空全部显示",null,delegate { foreach(var p in _panes) p.ClearAllLogs(); });
            optionsMenu.Items.Add(new ToolStripSeparator());
            optionsMenu.Items.Add("打包日志",null,delegate { ZipCurrentLogs(); });
            optionsMenu.Items.Add("打开日志目录",null,delegate { System.Diagnostics.Process.Start("explorer.exe",_baseDir); });
            var silent=new ToolStripMenuItem("仅写文件") { CheckOnClick=true };
            silent.Click+=delegate { _chkSilentSave.Checked=silent.Checked; };
            optionsMenu.Opening+=delegate { silent.Checked=_chkSilentSave.Checked; };
            optionsMenu.Items.Add(silent);
            optionsMenu.Items.Add("快捷指令栏",null,delegate { _tabs.SelectedIndex=0; MoveLibrary(false); _chkShowQuick.Checked=!_chkShowQuick.Checked; });
            options.Click+=delegate { optionsMenu.Show(options,0,options.Height); };
            FormClosed+=delegate { optionsMenu.Dispose(); };
            toolbar.Controls.AddRange(new Control[]{lblCount,_cbPortCount,sideButton,_chkShowKey,options,_globalStop,_lblActiveHint});
            // Tabs
            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 4)
            };

            // Tab 1: Serial Monitor & Debug
            var tabMain = new TabPage("串口监视") { BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(4) };

            _grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(241, 245, 249),
                Padding = new Padding(2)
            };

            BuildDock(tabMain);

            // Tab 2: KeyWord.txt Editor
            var tabKey = new TabPage("关键词配置") { BackColor = Color.White, Padding = new Padding(10) };
            var keyTop = new Panel { Dock = DockStyle.Top, Height = 36 };
            var lblKeyTip = new Label
            {
                Text = "每行一个关键词（不区分大小写），匹配的日志行会同步显示在关键词区并写入 KeyWordLog 文件：",
                Dock = DockStyle.Left,
                AutoSize = true,
                ForeColor = Color.FromArgb(71, 85, 105),
                Padding = new Padding(0, 8, 0, 0)
            };
            var btnSaveKey = MakeToolButton("保存并应用关键词", Color.FromArgb(0, 122, 204), Color.White);
            btnSaveKey.Dock = DockStyle.Right;
            btnSaveKey.Width = 135;
            btnSaveKey.Click += (s, e) => SaveKeywords();
            keyTop.Controls.Add(lblKeyTip);
            keyTop.Controls.Add(btnSaveKey);

            _rtKeyWordEditor = new RichTextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 10.5f),
                BorderStyle = BorderStyle.FixedSingle
            };
            tabKey.Controls.Add(_rtKeyWordEditor);
            tabKey.Controls.Add(keyTop);

            var tabQuick = BuildLibrary(tabMain);
            _tabs.TabPages.Add(tabMain);
            _tabs.TabPages.Add(tabKey);
            _tabs.TabPages.Add(tabQuick);

            Controls.Add(_tabs);
            Controls.Add(toolbar);
        }

        private Button MakeToolButton(string text, Color bg, Color fg)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                Height = 26,
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = fg,
                Padding = new Padding(6, 0, 6, 0),
                Margin = new Padding(3, 2, 3, 2),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void ApplyPortCount(int count)
        {
            if (count < 1) count = 1;
            if (count > 4) count = 4;

            StopBatch("通道数量已变更");
            // Save existing configs before resizing
            for (int i = 0; i < _panes.Count && i < _savedPortConfigs.Length; i++)
                _savedPortConfigs[i] = _panes[i].ExportConfig();

            // Remove surplus panes
            while (_panes.Count > count)
            {
                var last = _panes[_panes.Count - 1];
                _panes.RemoveAt(_panes.Count - 1);
                if (_activePane == last) _activePane = null;
                last.ClosePort(false);
                last.Dispose();
            }

            // Add needed panes
            while (_panes.Count < count)
            {
                int idx = _panes.Count;
                var pane = new SerialPortPane(
                    idx,
                    () => _keywords,
                    () => _chkSilentSave.Checked,
                    SetActivePane);
                pane.Feedback += ShowFeedback;
                pane.ApplyConfig(_savedPortConfigs[idx]);
                pane.ConnectionChanged += delegate {
                    if (_batch!=null && _output==pane && pane.Connection!=_connection) StopBatch("通道已断开，已停止");
                    RefreshLibraryTargets();
                };
                pane.SetKeywordPanelVisible(_chkShowKey.Checked);
                _panes.Add(pane);
            }

            if (_activePane == null && _panes.Count > 0)
                SetActivePane(_panes[0]);

            ArrangePanes();
            _cbQuickTarget.SelectedIndex = 0;
            while (_cbQuickTarget.Items.Count > 2) _cbQuickTarget.Items.RemoveAt(2);
            foreach (var p in _panes) _cbQuickTarget.Items.Add(p.ChannelLabel);
            SetActivePane(_activePane);
            RefreshLibraryTargets();
        }

        private void ArrangePanes()
        {
            int count=_panes.Count;
            if(count==0) return;
            _grid.SuspendLayout();
            _grid.Controls.Clear();
            _grid.ColumnStyles.Clear();
            _grid.RowStyles.Clear();

            int cols = count == 4 ? 2 : (count==2 && _side.Visible ? 1 : count);
            ((Panel)_grid.Parent).AutoScrollPosition = Point.Empty;
            int rows = count / cols;
            _grid.ColumnCount = cols;
            _grid.RowCount = rows;

            for (int c = 0; c < cols; c++)
                _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
            for (int r = 0; r < rows; r++)
                _grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

            for (int i = 0; i < _panes.Count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                _panes[i].Margin = new Padding(3);
                _grid.Controls.Add(_panes[i], col, row);
            }

            FitGrid();
            _grid.ResumeLayout(true);
        }

        private void SetActivePane(SerialPortPane pane)
        {
            _activePane = pane;
            if (pane != null)
                _lblActiveHint.Text = "当前  " + pane.Description;
            foreach (var p in _panes) p.Highlight(p == pane);
            ShowTarget();
        }

        private void LoadKeywords()
        {
            if (File.Exists(_keywordFile))
            {
                try
                {
                    string text = File.ReadAllText(_keywordFile, Encoding.UTF8);
                    _rtKeyWordEditor.Text = text;
                    ParseKeywordsFromText(text);
                    return;
                }
                catch { }
            }
            _keywords = new List<string>();
        }

        private void SaveKeywords()
        {
            string text = _rtKeyWordEditor.Text;
            try
            {
                File.WriteAllText(_keywordFile, text, Encoding.UTF8);
                ParseKeywordsFromText(text);
                MessageBox.Show("已保存并更新 " + _keywords.Count + " 条关键词。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存 KeyWord.txt 失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ParseKeywordsFromText(string text)
        {
            _keywords = text
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToList();
        }

        private void LoadQuickCommands()
        {
            string content;
            if (File.Exists(_quickCmdFile))
            {
                content = File.ReadAllText(_quickCmdFile, Encoding.UTF8);
            }
            else
            {
                content =
                    "# 格式: 按钮名称|发送指令  或直接写指令\r\n" +
                    "帮助|help\r\n" +
                    "版本|version\r\n" +
                    "重启|reboot\r\n" +
                    "内存|free\r\n" +
                    "任务|ps\r\n";
                try { File.WriteAllText(_quickCmdFile, content, Encoding.UTF8); } catch { }
            }
            if (!File.Exists(Path.Combine(_baseDir,"commands_v3.saved")) && !content.Contains("@group BES 调试"))
                content += "\n\n" + Samples + "\n";
            LoadLibrary(content);
        }

        private void ZipCurrentLogs()
        {
            var files = new List<string>();
            foreach (var p in _panes)
            {
                if (!string.IsNullOrEmpty(p.CurrentLogFile) && File.Exists(p.CurrentLogFile))
                    files.Add(p.CurrentLogFile);
                if (!string.IsNullOrEmpty(p.CurrentKeyLogFile) && File.Exists(p.CurrentKeyLogFile))
                    files.Add(p.CurrentKeyLogFile);
            }
            if (files.Count == 0)
            {
                MessageBox.Show("当前会话还没有生成的日志文件。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string zipPath = Path.Combine(_baseDir, "SerialLogs_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip");
            try
            {
                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    foreach (var f in files.Distinct())
                    {
                        var entry = archive.CreateEntry(Path.GetFileName(f), CompressionLevel.Optimal);
                        using (var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var dst = entry.Open()) src.CopyTo(dst);
                    }
                }
                MessageBox.Show("已打包到:\n" + zipPath, "打包成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打包失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadAppConfig()
        {
            int portCount = 2;
            int target = 0;
            if (File.Exists(_configV2File))
            {
                try
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var line in File.ReadAllLines(_configV2File, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                    int parsed;
                    if (map.ContainsKey("LibraryChannel") && int.TryParse(map["LibraryChannel"], out parsed)) target=parsed;
                    if (map.ContainsKey("PortCount") && int.TryParse(map["PortCount"], out parsed))
                        portCount = Math.Max(1, Math.Min(4, parsed));
                    bool b;
                    if (map.ContainsKey("ShowKeyword") && bool.TryParse(map["ShowKeyword"], out b))
                        _chkShowKey.Checked = b;
                    if (map.ContainsKey("ShowQuick") && bool.TryParse(map["ShowQuick"], out b))
                        _chkShowQuick.Checked = b;
                    if (map.ContainsKey("SilentSave") && bool.TryParse(map["SilentSave"], out b))
                        _chkSilentSave.Checked = b;

                    for (int i = 0; i < 4; i++)
                    {
                        string p = "Port" + i + "_";
                        var cfg = _savedPortConfigs[i];
                        if (map.ContainsKey(p + "Name")) cfg.PortName = map[p + "Name"];
                        if (map.ContainsKey(p + "Baud")) cfg.BaudRate = map[p + "Baud"];
                        if (map.ContainsKey(p + "Ending") && int.TryParse(map[p + "Ending"], out parsed)) cfg.LineEndingIndex = parsed;
                        if (map.ContainsKey(p + "Hex") && bool.TryParse(map[p + "Hex"], out b)) cfg.HexSend = b;
                        if (map.ContainsKey(p + "Time") && bool.TryParse(map[p + "Time"], out b)) cfg.ShowTimestamp = b;
                        if (map.ContainsKey(p + "AutoMs") && int.TryParse(map[p + "AutoMs"], out parsed)) cfg.AutoSendMs = parsed;
                    }
                }
                catch { }
            }
            else if (File.Exists(_legacyConfigFile))
            {
                // Backward-compatible import from original SerialTool config.ini: COM5,COM6,1152000,1152000,False,True,
                try
                {
                    var parts = File.ReadAllText(_legacyConfigFile, Encoding.UTF8).Trim().Split(',');
                    if (parts.Length >= 4)
                    {
                        _savedPortConfigs[0].PortName = parts[0].Trim();
                        _savedPortConfigs[1].PortName = parts[1].Trim();
                        if (parts[2].Trim().Length > 0) _savedPortConfigs[0].BaudRate = parts[2].Trim();
                        if (parts[3].Trim().Length > 0) _savedPortConfigs[1].BaudRate = parts[3].Trim();
                    }
                    bool silent;
                    if (parts.Length >= 5 && bool.TryParse(parts[4].Trim(), out silent))
                        _chkSilentSave.Checked = silent;
                }
                catch { }
            }

            _cbPortCount.SelectedIndex = portCount - 1;
            if(target>=0 && target<_panes.Count) _dest.SelectedIndex=target;
        }

        private void SaveAppConfig()
        {
            for (int i = 0; i < _panes.Count && i < _savedPortConfigs.Length; i++)
                _savedPortConfigs[i] = _panes[i].ExportConfig();

            var sb = new StringBuilder();
            sb.AppendLine("PortCount=" + (_cbPortCount.SelectedIndex + 1));
            sb.AppendLine("LibraryChannel="+_dest.SelectedIndex);
            sb.AppendLine("ShowKeyword=" + _chkShowKey.Checked);
            sb.AppendLine("ShowQuick=" + _chkShowQuick.Checked);
            sb.AppendLine("SilentSave=" + _chkSilentSave.Checked);
            for (int i = 0; i < 4; i++)
            {
                var c = _savedPortConfigs[i];
                string p = "Port" + i + "_";
                sb.AppendLine(p + "Name=" + c.PortName);
                sb.AppendLine(p + "Baud=" + c.BaudRate);
                sb.AppendLine(p + "Ending=" + c.LineEndingIndex);
                sb.AppendLine(p + "Hex=" + c.HexSend);
                sb.AppendLine(p + "Time=" + c.ShowTimestamp);
                sb.AppendLine(p + "AutoMs=" + c.AutoSendMs);
            }
            try { File.WriteAllText(_configV2File, sb.ToString(), Encoding.UTF8); } catch { }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_DEVICECHANGE)
            {
                int evt = m.WParam.ToInt32();
                if (evt == DBT_DEVICEARRIVAL || evt == DBT_DEVICEREMOVECOMPLETE)
                {
                    bool arrival = evt == DBT_DEVICEARRIVAL;
                    foreach (var p in _panes) p.OnDeviceChanged(arrival);
                }
            }
        }
    }
}
