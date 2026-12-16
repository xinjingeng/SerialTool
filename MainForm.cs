using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        private readonly string _quickCmdFile;
        private readonly string _configV2File;
        private readonly string _legacyConfigFile;

        private enum PaneLayoutMode
        {
            Auto,
            Horizontal,
            Vertical,
            Grid,
            MasterLeft
        }

        private readonly List<SerialPortPane> _panes = new List<SerialPortPane>();
        private readonly PortConfig[] _savedPortConfigs = new PortConfig[4];
        private SerialPortPane _activePane;
        private PaneLayoutMode _layoutMode = PaneLayoutMode.Auto;

        private ComboBox _cbPortCount;
        private Button _btnLayout;
        private Button _btnSideLibrary;
        private ContextMenuStrip _layoutMenu;
        private CheckBox _chkShowKey;
        private bool _syncingKeyCheck;
        private CheckBox _chkSilentSave;
        private CheckBox _chkShowQuick;
        private Label _lblActiveHint;

        private TabControl _tabs;
        private PaneGrid _grid;
        private readonly Dictionary<string, float[]> _colWeights = new Dictionary<string, float[]>();
        private readonly Dictionary<string, float[]> _rowWeights = new Dictionary<string, float[]>();
        private float[] _pendingColWeights;
        private float[] _pendingRowWeights;
        private Panel _quickBarContainer;
        private FlowLayoutPanel _quickFlow;
        private ComboBox _cbQuickTarget;


        public MainForm()
        {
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

            _btnLayout = MakeToolButton("布局: 自动  ▾", Color.AliceBlue, Color.FromArgb(35, 65, 101));
            _btnLayout.Visible = false;
            _layoutMenu = new ContextMenuStrip();
            _layoutMenu.Opening += (s, e) => RebuildLayoutMenu();
            _btnLayout.Click += delegate { _layoutMenu.Show(_btnLayout, 0, _btnLayout.Height); };
            FormClosed += delegate { _layoutMenu.Dispose(); };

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
                if (_syncingKeyCheck) return;
                foreach (var p in _panes) p.SetKeywordPanelVisible(_chkShowKey.Checked);
            };

            _chkShowQuick = new CheckBox
            {
                Text = "指令栏",
                Checked = false,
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

            _btnSideLibrary = MakeToolButton("扩展指令集 ▸", Color.FromArgb(204, 251, 241), Color.FromArgb(15, 118, 110));
            _btnSideLibrary.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            _btnSideLibrary.FlatAppearance.BorderSize = 1;
            _btnSideLibrary.FlatAppearance.BorderColor = Color.FromArgb(94, 234, 212);
            _btnSideLibrary.Click += delegate {
                if (_tabs.SelectedIndex == 0 && _side.Visible) MoveLibrary(false);
                else { _tabs.SelectedIndex = 0; MoveLibrary(true); }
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
            toolbar.Controls.AddRange(new Control[]{lblCount,_cbPortCount,_btnLayout,_btnSideLibrary,_chkShowKey,options,_globalStop,_lblActiveHint});
            // Tabs
            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 4)
            };

            // Tab 1: Serial Monitor & Debug
            var tabMain = new TabPage("串口监视") { BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(4) };

            _grid = new PaneGrid
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(241, 245, 249),
                Padding = new Padding(2)
            };
            _grid.LayoutProportionsChanged += delegate { SaveCurrentGridWeights(); };

            BuildDock(tabMain);

            var tabQuick = BuildLibrary(tabMain);
            _tabs.TabPages.Add(tabMain);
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
                    () => _chkSilentSave.Checked,
                    SetActivePane);
                pane.Feedback += ShowFeedback;
                pane.SetKeywordPanelVisible(_chkShowKey.CheckState != CheckState.Unchecked);
                pane.ApplyConfig(_savedPortConfigs[idx]);
                pane.KeywordPanelChanged += delegate { SyncGlobalKeywordCheck(); };
                pane.LogFileSizeChanged += p => { if (p == _activePane) UpdateActiveHint(); };
                pane.ConnectionChanged += delegate {
                    if (_batch!=null && _output==pane && pane.Connection!=_connection) StopBatch("通道已断开，已停止");
                    if (pane == _activePane) UpdateActiveHint();
                    RefreshLibraryTargets();
                };
                _panes.Add(pane);
            }

            if (_activePane == null && _panes.Count > 0)
                SetActivePane(_panes[0]);

            SyncGlobalKeywordCheck();
            ArrangePanes();
            _cbQuickTarget.SelectedIndex = 0;
            while (_cbQuickTarget.Items.Count > 2) _cbQuickTarget.Items.RemoveAt(2);
            foreach (var p in _panes) _cbQuickTarget.Items.Add(p.ChannelLabel);
            SetActivePane(_activePane);
            RefreshLibraryTargets();
        }

        private void SyncGlobalKeywordCheck()
        {
            if (_chkShowKey == null || _panes.Count == 0) return;
            int visibleCount = _panes.Count(p => p.IsKeywordPanelVisible);
            CheckState next = visibleCount == 0 ? CheckState.Unchecked
                            : visibleCount == _panes.Count ? CheckState.Checked
                            : CheckState.Indeterminate;
            if (_chkShowKey.CheckState == next) return;
            _syncingKeyCheck = true;
            try { _chkShowKey.CheckState = next; }
            finally { _syncingKeyCheck = false; }
        }

        private PaneLayoutMode EffectiveLayoutMode(int count)
        {
            if (count <= 1) return PaneLayoutMode.Auto;
            if (count == 2 && (_layoutMode == PaneLayoutMode.Grid || _layoutMode == PaneLayoutMode.MasterLeft))
                return PaneLayoutMode.Auto;
            if (count == 4 && _layoutMode == PaneLayoutMode.MasterLeft)
                return PaneLayoutMode.Auto;
            return _layoutMode;
        }

        private void SetLayoutMode(PaneLayoutMode mode)
        {
            _layoutMode = mode;
            ArrangePanes();
        }

        private void RebuildLayoutMenu()
        {
            _layoutMenu.Items.Clear();
            int count = _panes.Count;
            if (count <= 1) return;

            var current = EffectiveLayoutMode(count);
            Action<string, PaneLayoutMode> addItem = (text, mode) =>
            {
                var item = new ToolStripMenuItem(text) { Checked = current == mode };
                item.Click += delegate { SetLayoutMode(mode); };
                _layoutMenu.Items.Add(item);
            };

            if (count == 2)
            {
                addItem("自动（跟随侧边栏）", PaneLayoutMode.Auto);
                addItem("左右并排 (1×2)", PaneLayoutMode.Horizontal);
                addItem("上下堆叠 (2×1)", PaneLayoutMode.Vertical);
            }
            else if (count == 3)
            {
                addItem("自动 (1×3)", PaneLayoutMode.Auto);
                addItem("横向并排 (1×3)", PaneLayoutMode.Horizontal);
                addItem("纵向堆叠 (3×1)", PaneLayoutMode.Vertical);
                addItem("上 2 下 1", PaneLayoutMode.Grid);
                addItem("左 1 右 2", PaneLayoutMode.MasterLeft);
            }
            else
            {
                addItem("自动 (2×2)", PaneLayoutMode.Auto);
                addItem("网格排列 (2×2)", PaneLayoutMode.Grid);
                addItem("横向并排 (1×4)", PaneLayoutMode.Horizontal);
                addItem("纵向堆叠 (4×1)", PaneLayoutMode.Vertical);
            }

            _layoutMenu.Items.Add(new ToolStripSeparator());
            _layoutMenu.Items.Add("重置窗体比例（也可双击分隔线）", null, delegate { ResetCurrentGridWeights(); });
        }

        private static string GridWeightKey(int count, int cols, int rows)
        {
            return count + "_" + cols + "x" + rows;
        }

        private void SaveCurrentGridWeights()
        {
            int count = _panes.Count;
            if (count <= 1 || _grid == null) return;
            string key = GridWeightKey(count, _grid.ColumnCount, _grid.RowCount);
            if (_grid.ColumnCount > 1) _colWeights[key] = _grid.GetColumnWeights();
            if (_grid.RowCount > 1) _rowWeights[key] = _grid.GetRowWeights();
        }

        private void ResetCurrentGridWeights()
        {
            int count = _panes.Count;
            if (count <= 1 || _grid == null) return;
            string key = GridWeightKey(count, _grid.ColumnCount, _grid.RowCount);
            _colWeights.Remove(key);
            _rowWeights.Remove(key);
            _grid.ResetProportions();
        }

        private static float[] ParseWeights(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var parts = text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            var list = new List<float>(parts.Length);
            foreach (var part in parts)
            {
                float v;
                if (!float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v <= 0f)
                    return null;
                list.Add(v);
            }
            return list.ToArray();
        }

        private static string FormatWeights(float[] weights)
        {
            if (weights == null || weights.Length == 0) return "";
            return string.Join(",", weights.Select(w => w.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        private void UpdateLayoutButton()
        {
            if (_btnLayout == null) return;
            int count = _panes.Count;
            _btnLayout.Visible = count > 1;
            if (count <= 1) return;

            var mode = EffectiveLayoutMode(count);
            string label;
            switch (mode)
            {
                case PaneLayoutMode.Horizontal:
                    label = count == 2 ? "左右" : "横向";
                    break;
                case PaneLayoutMode.Vertical:
                    label = count == 2 ? "上下" : "纵向";
                    break;
                case PaneLayoutMode.Grid:
                    label = count == 3 ? "上2下1" : "2×2";
                    break;
                case PaneLayoutMode.MasterLeft:
                    label = "左1右2";
                    break;
                default:
                    label = "自动";
                    break;
            }
            _btnLayout.Text = "布局: " + label + "  ▾";
        }

        private void ArrangePanes()
        {
            int count = _panes.Count;
            UpdateLayoutButton();
            if (count == 0) return;

            _grid.SuspendLayout();
            _grid.Controls.Clear();
            _grid.ColumnStyles.Clear();
            _grid.RowStyles.Clear();

            var mode = EffectiveLayoutMode(count);
            int cols, rows;
            if (count == 1)
            {
                cols = 1;
                rows = 1;
            }
            else if (mode == PaneLayoutMode.Horizontal)
            {
                cols = count;
                rows = 1;
            }
            else if (mode == PaneLayoutMode.Vertical)
            {
                cols = 1;
                rows = count;
            }
            else if (count == 3 && (mode == PaneLayoutMode.Grid || mode == PaneLayoutMode.MasterLeft))
            {
                cols = 2;
                rows = 2;
            }
            else if (count == 4)
            {
                cols = 2;
                rows = 2;
            }
            else
            {
                cols = count == 2 && _side.Visible ? 1 : count;
                rows = count / cols;
            }

            ((Panel)_grid.Parent).AutoScrollPosition = Point.Empty;
            _grid.ColumnCount = cols;
            _grid.RowCount = rows;

            string weightKey = GridWeightKey(count, cols, rows);
            float[] cw = null, rw = null;
            if (_pendingColWeights != null && _pendingColWeights.Length == cols)
            {
                cw = _pendingColWeights;
                _colWeights[weightKey] = cw;
                _pendingColWeights = null;
            }
            else if (cols > 1 && _colWeights.ContainsKey(weightKey) && _colWeights[weightKey].Length == cols)
            {
                cw = _colWeights[weightKey];
            }
            if (_pendingRowWeights != null && _pendingRowWeights.Length == rows)
            {
                rw = _pendingRowWeights;
                _rowWeights[weightKey] = rw;
                _pendingRowWeights = null;
            }
            else if (rows > 1 && _rowWeights.ContainsKey(weightKey) && _rowWeights[weightKey].Length == rows)
            {
                rw = _rowWeights[weightKey];
            }

            for (int c = 0; c < cols; c++)
                _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, cw != null ? cw[c] : 100f / cols));
            for (int r = 0; r < rows; r++)
                _grid.RowStyles.Add(new RowStyle(SizeType.Percent, rw != null ? rw[r] : 100f / rows));

            for (int i = 0; i < count; i++)
            {
                int col, row, colSpan = 1, rowSpan = 1;
                if (count == 3 && mode == PaneLayoutMode.Grid)
                {
                    if (i < 2) { col = i; row = 0; }
                    else { col = 0; row = 1; colSpan = 2; }
                }
                else if (count == 3 && mode == PaneLayoutMode.MasterLeft)
                {
                    if (i == 0) { col = 0; row = 0; rowSpan = 2; }
                    else { col = 1; row = i - 1; }
                }
                else
                {
                    col = i % cols;
                    row = i / cols;
                }

                _panes[i].Margin = new Padding(count > 1 ? 4 : 3);
                _grid.Controls.Add(_panes[i], col, row);
                _grid.SetColumnSpan(_panes[i], colSpan);
                _grid.SetRowSpan(_panes[i], rowSpan);
            }

            FitGrid();
            _grid.ResumeLayout(true);
            _grid.Invalidate();
        }

        private void SetActivePane(SerialPortPane pane)
        {
            _activePane = pane;
            UpdateActiveHint();
            foreach (var p in _panes) p.Highlight(p == pane);
            ShowTarget();
        }

        private void UpdateActiveHint()
        {
            if (_activePane == null || _lblActiveHint == null) return;
            _lblActiveHint.Text = "当前  " + _activePane.Description + "   ·   日志大小 " + _activePane.LogFileSizeText;
            if (_tips != null)
            {
                string tip = string.IsNullOrEmpty(_activePane.CurrentLogFile)
                    ? "当前通道尚未生成日志文件"
                    : ("当前日志文件: " + _activePane.CurrentLogFile);
                _tips.SetToolTip(_lblActiveHint, tip);
            }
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
                    PaneLayoutMode parsedLayout;
                    if (map.ContainsKey("PaneLayout") && Enum.TryParse(map["PaneLayout"], true, out parsedLayout))
                        _layoutMode = parsedLayout;
                    if (map.ContainsKey("PaneColWeights"))
                        _pendingColWeights = ParseWeights(map["PaneColWeights"]);
                    if (map.ContainsKey("PaneRowWeights"))
                        _pendingRowWeights = ParseWeights(map["PaneRowWeights"]);
                    bool b;
                    if (map.ContainsKey("ShowKeyword") && bool.TryParse(map["ShowKeyword"], out b))
                        _chkShowKey.Checked = b;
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
                        if (map.ContainsKey(p + "Key") && bool.TryParse(map[p + "Key"], out b)) cfg.ShowKeyword = b;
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
            sb.AppendLine("PaneLayout=" + _layoutMode);
            if (_grid.ColumnCount > 1) sb.AppendLine("PaneColWeights=" + FormatWeights(_grid.GetColumnWeights()));
            if (_grid.RowCount > 1) sb.AppendLine("PaneRowWeights=" + FormatWeights(_grid.GetRowWeights()));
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
                if (c.ShowKeyword.HasValue) sb.AppendLine(p + "Key=" + c.ShowKeyword.Value);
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
