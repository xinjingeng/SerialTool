using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SerialToolWithBESLog
{
    public class PortConfig
    {
        public string PortName = "";
        public string BaudRate = "1152000";
        public int LineEndingIndex = 0; // 0=\r\n, 1=\n, 2=\r, 3=None
        public bool HexSend = false;
        public bool ShowTimestamp = true;
        public int AutoSendMs = 1000;
        public bool? ShowKeyword;
    }

    public partial class SerialPortPane : UserControl
    {
        private readonly int _index;
        private readonly string _tag;
        private readonly string _keywordFile;
        private readonly string _legacyKeywordFile;
        private readonly Func<bool> _isSilentSave;
        private readonly Action<SerialPortPane> _onActivated;
        private volatile string[] _paneKeywords = new string[0];

        private SerialPort _port;
        private bool _userWantsOpen;
        private bool _pauseScroll;
        private readonly object _rxLock = new object();
        private readonly StringBuilder _pendingUiLog = new StringBuilder(8192);
        private readonly StringBuilder _pendingKeyLog = new StringBuilder(2048);
        private readonly StringBuilder _lineCarry = new StringBuilder(512);
        private readonly object _fileLock = new object();
        private StreamWriter _rawWriter;
        private StreamWriter _keyWriter;
        private long _rawBytesWritten;
        private readonly List<string> _cmdHistory = new List<string>();
        private int _historyPos = -1;

        private Panel _statusDot;
        private Label _lblTitle;
        private ComboBox _cbPort;
        private ComboBox _cbBaud;
        private Button _btnOpen;
        private Button _btnPause;
        private Button _btnClear;
        private Button _btnOpenFile;
        private Button _btnKeyword;
        private Button _btnDeleteLog;
        private Label _lblSize;

        private SplitContainer _split;
        private SplitContainer _keySplit;
        private Label _lblKeyEdit;
        private Button _btnUpdateKeywords;
        private TextBox _tbKeywords;
        private RichTextBox _rtLog;
        private RichTextBox _rtKey;

        private TextBox _tbCmd;
        private Button _btnSend;
        private ComboBox _cbEnding;
        private CheckBox _chkHex;
        private CheckBox _chkTime;
        private CheckBox _chkAuto;
        private NumericUpDown _numAutoMs;

        private Timer _flushTimer;
        private Timer _autoSendTimer;

        public string CurrentLogFile { get; private set; }
        public string CurrentKeyLogFile { get; private set; }
        public bool IsOpen { get { return _port != null && _port.IsOpen; } }
        public bool IsKeywordPanelVisible { get { return _split != null && !_split.Panel2Collapsed; } }
        public event Action<SerialPortPane> KeywordPanelChanged;
        public string ChannelLabel { get { return "串口 " + (_index + 1) + " (" + _tag + ")"; } }

        private static readonly Color BgHeader = Color.FromArgb(245, 247, 250);
        private static readonly Color BgSendBar = Color.FromArgb(248, 250, 252);
        private static readonly Color BorderColor = Color.FromArgb(220, 226, 234);
        private static readonly Color AccentBlue = Color.FromArgb(0, 122, 204);
        private static readonly Color DangerRed = Color.FromArgb(214, 54, 56);
        private static readonly Color SuccessGreen = Color.FromArgb(24, 158, 72);
        private static readonly Color LogBg = Color.FromArgb(22, 27, 34);
        private static readonly Color LogFg = Color.FromArgb(224, 232, 240);
        private static readonly Color KeyBg = Color.FromArgb(28, 33, 40);
        private static readonly Color KeyFg = Color.FromArgb(148, 226, 213);

        public SerialPortPane(
            int index,
            Func<bool> isSilentSave,
            Action<SerialPortPane> onActivated)
        {
            _index = index;
            _tag = ((char)('A' + index)).ToString();
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _keywordFile = Path.Combine(baseDir, "KeyWord_" + _tag + ".txt");
            _legacyKeywordFile = Path.Combine(baseDir, "KeyWord.txt");
            _isSilentSave = isSilentSave;
            _onActivated = onActivated;

            Dock = DockStyle.Fill;
            BackColor = Color.White;
            Padding = new Padding(2);
            AutoScaleMode = AutoScaleMode.None;

            BuildUi();
            LoadPaneKeywords();
            Enter += delegate { NotifyActivated(); };
            _cbPort.SelectedIndexChanged += delegate {
                RefreshCurrentLogMetadata();
                if (ContainsFocus) NotifyActivated();
                if (ConnectionChanged!=null) ConnectionChanged();
            };
            _chkTime.CheckedChanged += delegate { _stamp = _chkTime.Checked; };
            RefreshPortList();
            RefreshCurrentLogMetadata();

            _flushTimer = new Timer { Interval = 60 };
            _flushTimer.Tick += (s, e) => FlushPendingLogs();
            _flushTimer.Start();

            _autoSendTimer = new Timer { Interval = 1000 };
            _autoSendTimer.Tick += (s, e) => SendCurrentCommand(false);
        }

        private void BuildUi()
        {
            var outer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White
            };
            outer.Paint += (s, e) =>
            {
                using (var pen = new Pen(BorderColor))
                    e.Graphics.DrawRectangle(pen, 0, 0, outer.Width - 1, outer.Height - 1);
            };

            // 1. Header bar
            var header = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                BackColor = BgHeader,
                Padding = new Padding(6, 5, 6, 4)
            };

            _statusDot = new Panel
            {
                Width = 10,
                Height = 10,
                BackColor = Color.Gray,
                Margin = new Padding(2, 8, 4, 2)
            };
            _lblTitle = new Label
            {
                Text = _tag,
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Margin = new Padding(0, 5, 6, 2)
            };
            _cbPort = new ComboBox
            {
                Width = 78,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Consolas", 9f),
                Margin = new Padding(2, 2, 4, 2)
            };
            _cbPort.DropDown += (s, e) => RefreshPortList();

            _cbBaud = new ComboBox
            {
                Width = 86,
                DropDownStyle = ComboBoxStyle.DropDown,
                Font = new Font("Consolas", 9f),
                Margin = new Padding(0, 2, 4, 2)
            };
            _cbBaud.Items.AddRange(new object[]
            {
                "1152000", "2000000", "1500000", "921600", "460800", "115200", "57600", "38400", "9600"
            });
            _cbBaud.Text = "1152000";

            _btnOpen = MakeButton("打开", AccentBlue, Color.White, 50);
            _btnOpen.Click += (s, e) => TogglePort();

            _btnPause = MakeButton("暂停", Color.FromArgb(232, 238, 245), Color.FromArgb(30, 41, 59), 44);
            _btnPause.Click += (s, e) =>
            {
                _pauseScroll = !_pauseScroll;
                if (!_pauseScroll) { HideFind(); FlushPendingLogs(); }
                _btnPause.Text = _pauseScroll ? "继续" : "暂停";
                _btnPause.BackColor = _pauseScroll ? Color.FromArgb(254, 243, 199) : Color.FromArgb(232, 238, 245);
            };

            _btnClear = MakeButton("清屏", Color.FromArgb(232, 238, 245), Color.FromArgb(30, 41, 59), 44);
            _btnClear.Click += (s, e) => ClearAllLogs();

            _btnOpenFile = MakeButton("Notepad++", Color.FromArgb(232, 238, 245), Color.FromArgb(30, 41, 59), 88);
            _btnOpenFile.Click += (s, e) => OpenLogFile();

            _lblSize = new Label
            {
                Text = "0 KB",
                AutoSize = true,
                Font = new Font("Consolas", 8.5f),
                ForeColor = Color.FromArgb(100, 116, 139),
                Margin = new Padding(4, 6, 2, 2)
            };

            header.Controls.AddRange(new Control[]
            {
                _statusDot, _lblTitle, _cbPort, _cbBaud, _btnOpen, _btnPause, _btnClear, _btnOpenFile
            });

            var search = MakeButton("查找", Color.FromArgb(225,237,252), AccentBlue, 44);
            search.Click += delegate { ShowFind(); };
            _btnKeyword = MakeButton("关键词", Color.FromArgb(219, 234, 254), AccentBlue, 54);
            _btnKeyword.Click += delegate
            {
                NotifyActivated();
                SetKeywordPanelVisible(!IsKeywordPanelVisible);
                if (KeywordPanelChanged != null) KeywordPanelChanged(this);
            };
            _btnDeleteLog = MakeButton("删除日志", Color.FromArgb(254, 226, 226), Color.FromArgb(185, 28, 28), 66);
            _btnDeleteLog.Click += delegate
            {
                NotifyActivated();
                DeleteLogFiles();
            };
            var logMenu=new ContextMenuStrip();
            logMenu.Items.Add("用 Notepad++ 打开日志",null,delegate {OpenLogFile();});
            logMenu.Items.Add("复制选中内容",null,delegate {_rtLog.Copy();});
            Disposed+=delegate {logMenu.Dispose();};
            header.Controls.Add(search);
            header.Controls.Add(_btnKeyword);
            header.Controls.Add(_btnDeleteLog);
            header.Controls.Add(_lblSize);
            // 2. Command Debug Bar (bottom)
            var sendContainer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 68,
                BackColor = BgSendBar,
                Padding = new Padding(6, 4, 6, 4)
            };
            sendContainer.Paint += (s, e) =>
            {
                using (var pen = new Pen(BorderColor))
                    e.Graphics.DrawLine(pen, 0, 0, sendContainer.Width, 0);
            };

            var cmdRow = new Panel { Dock = DockStyle.Top, Height = 30 };
            _btnSend = MakeButton("发送", AccentBlue, Color.White, 60);
            _btnSend.Dock = DockStyle.Right;
            _btnSend.Height = 25;
            _btnSend.Click += (s, e) => SendCurrentCommand(true);

            _tbCmd = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5f),
                BorderStyle = BorderStyle.FixedSingle
            };
            _tbCmd.KeyDown += TbCmd_KeyDown;
            _tbCmd.Enter += (s, e) => NotifyActivated();

            var spacer = new Panel { Dock = DockStyle.Right, Width = 5 };
            cmdRow.Controls.Add(_tbCmd);
            cmdRow.Controls.Add(spacer);
            cmdRow.Controls.Add(_btnSend);

            var optRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 29,
                WrapContents = false,
                Padding = new Padding(0, 2, 0, 0)
            };

            var lblEnd = new Label
            {
                Text = "行尾",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(71, 85, 105),
                Margin = new Padding(0, 4, 2, 0)
            };
            _cbEnding = new ComboBox
            {
                Width = 66,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Consolas", 8.5f),
                Margin = new Padding(0, 0, 4, 0)
            };
            _cbEnding.Items.AddRange(new object[] { "\\r\\n", "\\n", "\\r", "无" });
            _cbEnding.SelectedIndex = 0;

            _chkHex = new CheckBox
            {
                Text = "HEX",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 2, 4, 0)
            };
            _chkTime = new CheckBox
            {
                Text = "时间戳",
                Checked = true,
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 2, 4, 0)
            };
            _chkAuto = new CheckBox
            {
                Text = "定时(ms)",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 2, 2, 0)
            };
            _numAutoMs = new NumericUpDown
            {
                Width = 70,
                Minimum = 50,
                Maximum = 600000,
                Increment = 100,
                Value = 1000,
                Font = new Font("Consolas", 8.5f),
                Margin = new Padding(0, 0, 0, 0)
            };
            _chkAuto.CheckedChanged += (s, e) =>
            {
                if (_chkAuto.Checked)
                {
                    if (!IsOpen)
                    {
                        _chkAuto.Checked = false;
                        AppendSystemMessage("请先打开串口再开启定时发送");
                        return;
                    }
                    _autoSendTimer.Interval = (int)_numAutoMs.Value;
                    _autoSendTimer.Start();
                }
                else
                {
                    _autoSendTimer.Stop();
                }
            };
            _numAutoMs.ValueChanged += (s, e) => _autoSendTimer.Interval = (int)_numAutoMs.Value;

            optRow.Controls.AddRange(new Control[] { lblEnd, _cbEnding, _chkHex, _chkTime, _chkAuto, _numAutoMs });
            optRow.SizeChanged += delegate {
                var parent = optRow.Width >= 555 ? optRow : header;
                if (_lblSize.Parent != parent) parent.Controls.Add(_lblSize);
            };
            sendContainer.Controls.Add(optRow);
            sendContainer.Controls.Add(cmdRow);

            // 3. Log & Keyword SplitContainer
            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 5,
                BackColor = BorderColor,
                Size = new Size(400,260),
                Panel1MinSize = 44,
                Panel2MinSize = 38
            };

            _rtLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = LogBg,
                ForeColor = LogFg,
                Font = new Font("Consolas", 9.5f),
                WordWrap = false,
                HideSelection = false,
                DetectUrls = false
            };
            _rtLog.ContextMenuStrip=logMenu;
            _rtLog.Enter += (s, e) => NotifyActivated();
            _split.Panel1.Controls.Add(_rtLog);

            _keySplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 4,
                BackColor = Color.FromArgb(52, 62, 74),
                Size = new Size(400, 100),
                Panel1MinSize = 120,
                Panel2MinSize = 120
            };

            var keyEditHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 26,
                BackColor = Color.FromArgb(38, 45, 55),
                Padding = new Padding(6, 2, 4, 2)
            };
            _lblKeyEdit = new Label
            {
                Text = "关键词",
                Dock = DockStyle.Left,
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = Color.FromArgb(180, 198, 214),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _btnUpdateKeywords = new Button
            {
                Text = "更新关键词",
                Dock = DockStyle.Right,
                Width = 72,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 7.5f),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _btnUpdateKeywords.FlatAppearance.BorderSize = 0;
            _btnUpdateKeywords.Click += (s, e) => UpdatePaneKeywords(true);
            keyEditHeader.Controls.Add(_lblKeyEdit);
            keyEditHeader.Controls.Add(_btnUpdateKeywords);

            _tbKeywords = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.None,
                AcceptsReturn = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(24, 29, 36),
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Consolas", 9f)
            };
            _tbKeywords.Enter += (s, e) => NotifyActivated();
            _tbKeywords.KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.S)
                {
                    e.SuppressKeyPress = true;
                    UpdatePaneKeywords(true);
                }
            };
            _keySplit.Panel1.Controls.Add(_tbKeywords);
            _keySplit.Panel1.Controls.Add(keyEditHeader);

            var keyHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 26,
                BackColor = Color.FromArgb(38, 45, 55),
                Padding = new Padding(6, 2, 4, 2)
            };
            var lblKey = new Label
            {
                Text = "关键词命中",
                Dock = DockStyle.Left,
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = Color.FromArgb(180, 198, 214),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var btnClearKey = new Button
            {
                Text = "清空",
                Dock = DockStyle.Right,
                Width = 44,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 7.5f),
                BackColor = Color.FromArgb(52, 62, 74),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            btnClearKey.FlatAppearance.BorderSize = 0;
            btnClearKey.Click += (s, e) => _rtKey.Clear();
            keyHeader.Controls.Add(lblKey);
            keyHeader.Controls.Add(btnClearKey);

            _rtKey = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = KeyBg,
                ForeColor = KeyFg,
                Font = new Font("Consolas", 9f),
                WordWrap = false,
                HideSelection = false,
                DetectUrls = false
            };
            _rtKey.Enter += (s, e) => NotifyActivated();

            _keySplit.Panel2.Controls.Add(_rtKey);
            _keySplit.Panel2.Controls.Add(keyHeader);
            _split.Panel2.Controls.Add(_keySplit);
            _keySplit.SizeChanged += delegate { FitKeywordSplit(); };

            outer.Controls.Add(_split);
            BuildFind(outer);
            outer.Controls.Add(sendContainer);
            outer.Controls.Add(header);
            Controls.Add(outer);

            Resize += (s, e) =>
            {
                if (_split.Height > 100 && !_split.Panel2Collapsed)
                {
                    int target = Math.Min((int)(_split.Height * 0.72),_split.Height-60);
                    if (target > _split.Panel1MinSize && _split.Height - target > _split.Panel2MinSize)
                    {
                        try { _split.SplitterDistance = target; } catch { }
                    }
                }
            };
        }

        private Button MakeButton(string text, Color bg, Color fg, int width)
        {
            var b = new Button
            {
                Text = text,
                Width = width,
                Height = 29,
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = fg,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(1, 2, 2, 2),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void NotifyActivated()
        {
            if (_onActivated != null) _onActivated(this);
        }

        private bool _keySplitInitialized;

        private void FitKeywordSplit()
        {
            if (_keySplit == null || _keySplit.Width <= _keySplit.Panel1MinSize + _keySplit.Panel2MinSize + _keySplit.SplitterWidth)
                return;
            if (!_keySplitInitialized)
            {
                int target = Math.Max(_keySplit.Panel1MinSize, Math.Min(185, (int)(_keySplit.Width * 0.28)));
                int max = _keySplit.Width - _keySplit.Panel2MinSize - _keySplit.SplitterWidth;
                if (target <= max)
                {
                    try { _keySplit.SplitterDistance = target; _keySplitInitialized = true; } catch { }
                }
            }
        }

        private void LoadPaneKeywords()
        {
            string path = File.Exists(_keywordFile) ? _keywordFile
                        : (File.Exists(_legacyKeywordFile) ? _legacyKeywordFile : null);
            if (path != null)
            {
                try
                {
                    _tbKeywords.Text = File.ReadAllText(path, Encoding.UTF8);
                    UpdatePaneKeywords(false);
                    return;
                }
                catch { }
            }
            _paneKeywords = new string[0];
            _lblKeyEdit.Text = "关键词";
        }

        public void UpdatePaneKeywords(bool saveToFile)
        {
            string text = _tbKeywords != null ? _tbKeywords.Text : "";
            var list = text
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();
            _paneKeywords = list;
            if (_lblKeyEdit != null)
                _lblKeyEdit.Text = list.Length > 0 ? "关键词 (" + list.Length + ")" : "关键词";
            if (saveToFile)
            {
                try { File.WriteAllText(_keywordFile, text, Encoding.UTF8); }
                catch (Exception ex) { AppendSystemMessage("保存关键词失败: " + ex.Message); return; }
                AppendSystemMessage("已更新 " + list.Length + " 条关键词");
            }
        }

        public void SetKeywordPanelVisible(bool visible)
        {
            _split.Panel2Collapsed = !visible;
            if (visible && _split.Height > 100)
            {
                int target = Math.Min((int)(_split.Height * 0.72), _split.Height - 60);
                if (target > _split.Panel1MinSize && _split.Height - target > _split.Panel2MinSize)
                {
                    try { _split.SplitterDistance = target; } catch { }
                }
            }
            if (_btnKeyword != null)
            {
                _btnKeyword.BackColor = visible ? Color.FromArgb(219, 234, 254) : Color.FromArgb(232, 238, 245);
                _btnKeyword.ForeColor = visible ? AccentBlue : Color.FromArgb(100, 116, 139);
            }
        }

        public void ApplyConfig(PortConfig cfg)
        {
            if (cfg == null) return;
            RefreshPortList();
            if (!string.IsNullOrEmpty(cfg.PortName))
            {
                if (!_cbPort.Items.Contains(cfg.PortName))
                    _cbPort.Items.Add(cfg.PortName);
                _cbPort.SelectedItem = cfg.PortName;
            }
            if (!string.IsNullOrEmpty(cfg.BaudRate))
                _cbBaud.Text = cfg.BaudRate;
            if (cfg.LineEndingIndex >= 0 && cfg.LineEndingIndex < _cbEnding.Items.Count)
                _cbEnding.SelectedIndex = cfg.LineEndingIndex;
            _chkHex.Checked = cfg.HexSend;
            _chkTime.Checked = cfg.ShowTimestamp;
            if (cfg.AutoSendMs >= _numAutoMs.Minimum && cfg.AutoSendMs <= _numAutoMs.Maximum)
                _numAutoMs.Value = cfg.AutoSendMs;
            if (cfg.ShowKeyword.HasValue)
                SetKeywordPanelVisible(cfg.ShowKeyword.Value);
        }

        public PortConfig ExportConfig()
        {
            return new PortConfig
            {
                PortName = _cbPort.Text,
                BaudRate = _cbBaud.Text.Trim(),
                LineEndingIndex = _cbEnding.SelectedIndex,
                HexSend = _chkHex.Checked,
                ShowTimestamp = _chkTime.Checked,
                AutoSendMs = (int)_numAutoMs.Value,
                ShowKeyword = IsKeywordPanelVisible
            };
        }

        public void RefreshPortList()
        {
            string prev = _cbPort.Text;
            var ports = SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            _cbPort.BeginUpdate();
            _cbPort.Items.Clear();
            foreach (var p in ports) _cbPort.Items.Add(p);
            if (!string.IsNullOrEmpty(prev))
            {
                if (_cbPort.Items.Contains(prev))
                    _cbPort.SelectedItem = prev;
                else if (IsOpen || _userWantsOpen)
                {
                    _cbPort.Items.Add(prev);
                    _cbPort.SelectedItem = prev;
                }
            }
            if (_cbPort.SelectedIndex < 0 && _cbPort.Items.Count > 0)
                _cbPort.SelectedIndex = Math.Min(_index, _cbPort.Items.Count - 1);
            _cbPort.EndUpdate();
        }

        public void TogglePort()
        {
            if (IsOpen) ClosePort(true);
            else OpenPort();
        }

        public bool OpenPort()
        {
            NotifyActivated();
            string portName = _cbPort.Text.Trim();
            if (string.IsNullOrEmpty(portName))
            {
                AppendSystemMessage("未选择串口");
                return false;
            }
            int baud;
            if (!int.TryParse(_cbBaud.Text.Trim(), out baud) || baud <= 0)
            {
                AppendSystemMessage("波特率格式无效: " + _cbBaud.Text);
                return false;
            }

            ClosePort(false);
            try
            {
                var sp = new SerialPort(portName, baud, Parity.None, 8, StopBits.One)
                {
                    ReadBufferSize = 1024 * 1024,
                    WriteBufferSize = 65536,
                    WriteTimeout = 800,
                    Encoding = Encoding.UTF8,
                    DtrEnable = false,
                    RtsEnable = false
                };
                _port = sp;
                _decoder.Reset();
                _received = _sent = 0;
                ResetReply();
                sp.Open();
                _userWantsOpen = true;

                OpenLogWriters(portName);
                sp.DataReceived += SerialPort_DataReceived;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { SerialPort_DataReceived(sp,null); });
                UpdatePortUi(true);
                AppendSystemMessage("已打开 " + portName + " @ " + baud + " bps");
                return true;
            }
            catch (Exception ex)
            {
                ClosePort(false);
                _statusDot.BackColor = DangerRed;
                AppendSystemMessage("打开 " + portName + " 失败: " + ex.Message);
                NotifySend("打开失败  "+ex.Message,true);
                return false;
            }
        }

        public void ClosePort(bool userInitiated)
        {
            ResetReply();
            if (userInitiated) _userWantsOpen = false;
            if (_chkAuto != null && _chkAuto.Checked) _chkAuto.Checked = false;
            _autoSendTimer.Stop();

            if (_port != null)
            {
                try
                {
                    _port.DataReceived -= SerialPort_DataReceived;
                    if (_port.IsOpen) _port.Close();
                    _port.Dispose();
                }
                catch { }
                _port = null;
            }
            lock (_rxLock) { if (_lineCarry.Length > 0) ProcessIncomingText("\n"); }
            CloseLogWriters();
            UpdatePortUi(false);
            if (userInitiated)
                AppendSystemMessage("已关闭串口");
        }

        public void OnDeviceChanged(bool arrival)
        {
            RefreshPortList();
            if (!arrival)
            {
                if (_port != null && (!_port.IsOpen || !SerialPort.GetPortNames().Contains(_port.PortName)))
                {
                    ClosePort(false);
                    _statusDot.BackColor = Color.Orange;
                    AppendSystemMessage("检测到串口断开，等待重新插入自动重连...");
                }
            }
            else
            {
                if (_userWantsOpen && !IsOpen)
                {
                    string target = _cbPort.Text.Trim();
                    if (!string.IsNullOrEmpty(target) && SerialPort.GetPortNames().Contains(target))
                    {
                        AppendSystemMessage("检测到 " + target + " 重新插入，正在重连...");
                        OpenPort();
                    }
                }
            }
        }

        internal event Action ConnectionChanged;
        private void UpdatePortUi(bool open)
        {
            _statusDot.BackColor = open ? SuccessGreen : Color.Gray;
            _btnOpen.Text = open ? "关闭" : "打开";
            _btnOpen.BackColor = open ? DangerRed : AccentBlue;
            _cbPort.Enabled = !open;
            _cbBaud.Enabled = !open;
            if (ConnectionChanged!=null) ConnectionChanged();
        }

        private string LogPath(string portName, bool keywords)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string safePort = (portName ?? "").Replace(":", "");
            string prefix = _index == 0 ? "serialLogA_Left_" : (_index == 1 ? "serialLogB_Right_" : "serialLog" + _tag + "_");
            return Path.Combine(baseDir, prefix + (keywords ? "KeyWordLog_" : "") + safePort + ".txt");
        }
        private void RefreshCurrentLogMetadata()
        {
            if (IsOpen || string.IsNullOrEmpty(_cbPort.Text)) return;
            CurrentLogFile = LogPath(_cbPort.Text, false);
            CurrentKeyLogFile = LogPath(_cbPort.Text, true);
            long len = 0;
            try { if (File.Exists(CurrentLogFile)) len = new FileInfo(CurrentLogFile).Length; } catch { }
            System.Threading.Interlocked.Exchange(ref _rawBytesWritten, len);
        }
        private void OpenLogWriters(string portName)
        {
            CloseLogWriters();
            CurrentLogFile = LogPath(portName, false);
            CurrentKeyLogFile = LogPath(portName, true);
            lock (_fileLock)
            {
                try
                {
                    _rawWriter = OpenSharedWriter(CurrentLogFile, true);
                    _keyWriter = OpenSharedWriter(CurrentKeyLogFile, true);
                    System.Threading.Interlocked.Exchange(ref _rawBytesWritten, new FileInfo(CurrentLogFile).Length);
                }
                catch (Exception ex) { AppendSystemMessage("日志文件打开失败  " + ex.Message); }
            }
        }

        private static StreamWriter OpenSharedWriter(string path, bool append)
        {
            var fs = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            return new StreamWriter(fs, Encoding.UTF8) { AutoFlush = true };
        }

        private static void TruncateOrDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                File.Delete(path);
            }
            catch
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite)) { }
                }
                catch { }
            }
        }

        private void CloseLogWriters()
        {
            lock (_fileLock)
            {
                try { if (_rawWriter != null) _rawWriter.Dispose(); } catch { }
                try { if (_keyWriter != null) _keyWriter.Dispose(); } catch { }
                _rawWriter = null;
                _keyWriter = null;
            }
        }

        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            var sp = sender as SerialPort;
            lock (_readLock)
            {
                if (sp == null || sp != _port || !sp.IsOpen) return;
                try
                {
                    int count = sp.BytesToRead;
                    if (count <= 0) return;
                    byte[] buf = new byte[count];
                    int read = sp.Read(buf,0,count);
                    if (read <= 0 || sp != _port) return;
                    System.Threading.Interlocked.Add(ref _received,read);
                    DecodeIncoming(buf,read);
                }
                catch (Exception ex) {
                    if (sp != _port || !IsHandleCreated || IsDisposed || Disposing) return;
                    try { BeginInvoke(new Action(delegate { if(!IsDisposed && sp==_port) AppendSystemMessage(ex.Message); })); }
                    catch (InvalidOperationException) { Program.Diagnostic("receive during close: "+ex.Message); }
                }
            }
        }

        private void ProcessIncomingText(string text)
        {
            bool addTs = _stamp;
            string ts = addTs ? ("[" + DateTime.Now.ToString("HH:mm:ss:fff") + "]") : "";
            var keywords = _paneKeywords;

            var uiChunk = new StringBuilder(text.Length + 32);
            var keyChunk = new StringBuilder();

            lock (_rxLock)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '\r') continue;
                    if (c == '\n' || _lineCarry.Length >= 65536)
                    {
                        if (c != '\n') _lineCarry.Append(c);
                        string line = _lineCarry.ToString();
                        _lineCarry.Clear();
                        string fullLine = (addTs ? ts : "") + line + "\r\n";
                        uiChunk.Append(fullLine);

                        if (keywords != null && keywords.Length > 0 && line.Length > 0)
                        {
                            for (int k = 0; k < keywords.Length; k++)
                            {
                                if (line.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    keyChunk.Append(fullLine);
                                    break;
                                }
                            }
                        }
                    }
                    else
                    {
                        _lineCarry.Append(c);
                    }
                }

                // Flush partial line if no newline arrives for interactive CLI prompts (e.g. "sh> ")
                if (_lineCarry.Length > 0 && uiChunk.Length == 0 && _lineCarry.Length <= 128)
                {
                    string partial = _lineCarry.ToString();
                    if (partial.EndsWith("> ") || partial.EndsWith("# ") || partial.EndsWith("$ ") || partial.EndsWith(": "))
                    {
                        _lineCarry.Clear();
                        uiChunk.Append(partial);
                    }
                }

                if (uiChunk.Length > 0)
                {
                    string outStr = uiChunk.ToString();
                    lock (_fileLock)
                    {
                        if (_rawWriter != null)
                        {
                            try
                            {
                                _rawWriter.Write(outStr);
                                System.Threading.Interlocked.Add(ref _rawBytesWritten, Encoding.UTF8.GetByteCount(outStr));
                            }
                            catch { }
                        }
                    }
                    if (_isSilentSave == null || !_isSilentSave())
                        QueueDisplay(_pendingUiLog,outStr,1500000);
                }

                if (keyChunk.Length > 0)
                {
                    string keyStr = keyChunk.ToString();
                    lock (_fileLock)
                    {
                        if (_keyWriter != null)
                        {
                            try { _keyWriter.Write(keyStr); } catch { }
                        }
                    }
                    if (_isSilentSave == null || !_isSilentSave())
                        QueueDisplay(_pendingKeyLog,keyStr,500000);
                }
            }
        }

        private void FlushPendingLogs()
        {
            PollReply();
            UpdateStats();
            if (_pauseScroll) return;
            string uiText = null;
            string keyText = null;
            lock (_rxLock)
            {
                if (_pendingUiLog.Length > 0)
                {
                    uiText = _pendingUiLog.ToString();
                    _pendingUiLog.Clear();
                }
                if (_pendingKeyLog.Length > 0)
                {
                    keyText = _pendingKeyLog.ToString();
                    _pendingKeyLog.Clear();
                }
            }

            if (uiText != null)
            {
                if (_rtLog.TextLength > 1500000)
                {
                    _rtLog.ReadOnly = false;
                    _rtLog.Select(0, 500000);
                    _rtLog.SelectedText = "";
                    _rtLog.ReadOnly = true;
                }
                int start = _rtLog.TextLength;
                _rtLog.AppendText(uiText);
                if (!_pauseScroll)
                {
                    _rtLog.SelectionStart = _rtLog.TextLength;
                    _rtLog.ScrollToCaret();
                }
            }

            if (keyText != null)
            {
                if (_rtKey.TextLength > 500000)
                {
                    _rtKey.ReadOnly = false;
                    _rtKey.Select(0, 200000);
                    _rtKey.SelectedText = "";
                    _rtKey.ReadOnly = true;
                }
                _rtKey.AppendText(keyText);
                if (!_pauseScroll)
                {
                    _rtKey.SelectionStart = _rtKey.TextLength;
                    _rtKey.ScrollToCaret();
                }
            }

        }

        private void TbCmd_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SendCurrentCommand(true);
            }
            else if (e.KeyCode == Keys.Up)
            {
                if (_cmdHistory.Count > 0)
                {
                    e.SuppressKeyPress = true;
                    if (_historyPos < 0) _historyPos = _cmdHistory.Count - 1;
                    else if (_historyPos > 0) _historyPos--;
                    _tbCmd.Text = _cmdHistory[_historyPos];
                    _tbCmd.SelectionStart = _tbCmd.Text.Length;
                }
            }
            else if (e.KeyCode == Keys.Down)
            {
                if (_cmdHistory.Count > 0 && _historyPos >= 0)
                {
                    e.SuppressKeyPress = true;
                    if (_historyPos < _cmdHistory.Count - 1)
                    {
                        _historyPos++;
                        _tbCmd.Text = _cmdHistory[_historyPos];
                        _tbCmd.SelectionStart = _tbCmd.Text.Length;
                    }
                    else
                    {
                        _historyPos = -1;
                        _tbCmd.Clear();
                    }
                }
            }
        }

        public void SendCurrentCommand(bool recordHistory)
        {
            string cmd = _tbCmd.Text;
            SendCommand(cmd, recordHistory);
        }

        public bool SendCommand(string cmd, bool recordHistory, bool? hexOverride = null, string label = null)
        {
            if(_wakePending) { NotifySend("正在唤醒设备，按 Esc 可取消",false); return false; }
            if (!IsOpen)
            {
                NotifySend("请先打开串口",true);
                AppendSystemMessage("发送失败：请先打开串口");
                return false;
            }
            try
            {
                byte[] payload;
                string display;
                if (hexOverride ?? _chkHex.Checked)
                {
                    payload = ParseHex(cmd);
                    display = BitConverter.ToString(payload).Replace("-", " ");
                }
                else
                {
                    string ending = GetLineEnding();
                    payload = Encoding.UTF8.GetBytes(cmd + ending);
                    display = cmd;
                }

                if (payload.Length == 0 || cmd.Contains("{参数}")) throw new FormatException("请先填写指令参数");
                if(payload.SequenceEqual(SoftReboot)) return PrepareReboot();
                BeginReply(payload,label ?? display);
                _port.Write(payload, 0, payload.Length);
                NotifySend((label ?? "TX")+"   已写入 "+payload.Length+" 字节"+(_waiting ? "，等待回包" : ""),false);
                _sent += payload.Length;

                if (recordHistory && !string.IsNullOrEmpty(cmd))
                {
                    if (_cmdHistory.Count == 0 || _cmdHistory[_cmdHistory.Count - 1] != cmd)
                        _cmdHistory.Add(cmd);
                    if (_cmdHistory.Count > 100) _cmdHistory.RemoveAt(0);
                    _historyPos = -1;
                }

                WriteTxLog(display);
            }
            catch (Exception ex)
            {
                _chkAuto.Checked = false;
                ResetReply(); NotifySend(ex.Message,true);
                AppendSystemMessage("发送异常: " + ex.Message);
                return false;
            }
            return true;
        }

        internal object Connection { get { return _port; } }

        private void WriteTxLog(string display)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss:fff") + " TX] " + display + "\r\n";
            AppendColoredLine(line, Color.FromArgb(96, 189, 255));
            lock (_fileLock) {
                if (_rawWriter != null) try { _rawWriter.Write(line); }
                catch (IOException ex) { AppendSystemMessage("日志写入失败  "+ex.Message); }
            }
        }

        private string GetLineEnding()
        {
            switch (_cbEnding.SelectedIndex)
            {
                case 0: return "\r\n";
                case 1: return "\n";
                case 2: return "\r";
                default: return "";
            }
        }

        internal static byte[] ParseHex(string input)
        {
            string cleaned = input.Replace("0x", "").Replace("0X", "").Replace(",", " ").Trim();
            if (cleaned.Length == 0) throw new FormatException("HEX 内容为空");
            var parts = cleaned.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var bytes = new List<byte>();
            foreach (var part in parts)
            {
                if (part.Length > 2 && part.Length % 2 != 0) throw new FormatException("HEX 字节不完整");
                if (part.Length > 2)
                {
                    for (int i = 0; i < part.Length; i += 2)
                        bytes.Add(Convert.ToByte(part.Substring(i, 2), 16));
                }
                else
                {
                    bytes.Add(Convert.ToByte(part, 16));
                }
            }
            return bytes.ToArray();
        }

        public void AppendSystemMessage(string msg)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss:fff") + " SYS] " + msg + "\r\n";
            if (InvokeRequired) BeginInvoke(new Action(() => AppendColoredLine(line, Color.FromArgb(251, 191, 36))));
            else AppendColoredLine(line, Color.FromArgb(251, 191, 36));
        }

        private void AppendColoredLine(string line, Color color)
        {
            if (_pauseScroll) { lock (_rxLock) QueueDisplay(_pendingUiLog,line,1500000); return; }
            int start = _rtLog.TextLength;
            _rtLog.AppendText(line);
            _rtLog.Select(start, line.Length);
            _rtLog.SelectionColor = color;
            _rtLog.SelectionStart = _rtLog.TextLength;
            _rtLog.SelectionColor = LogFg;
            if (!_pauseScroll) _rtLog.ScrollToCaret();
        }

        public void ClearAllLogs()
        {
            lock (_rxLock)
            {
                _pendingUiLog.Clear();
                _pendingKeyLog.Clear();
                _lineCarry.Clear();
            }
            _rtLog.Clear();
            _rtKey.Clear();
        }

        public void DeleteLogFiles()
        {
            ClearAllLogs();
            string rawPath = !string.IsNullOrEmpty(CurrentLogFile) ? CurrentLogFile : LogPath(_cbPort.Text, false);
            string keyPath = !string.IsNullOrEmpty(CurrentKeyLogFile) ? CurrentKeyLogFile : LogPath(_cbPort.Text, true);
            lock (_fileLock)
            {
                try { if (_rawWriter != null) _rawWriter.Dispose(); } catch { }
                try { if (_keyWriter != null) _keyWriter.Dispose(); } catch { }
                _rawWriter = null;
                _keyWriter = null;

                if (IsOpen)
                {
                    try
                    {
                        CurrentLogFile = rawPath;
                        CurrentKeyLogFile = keyPath;
                        _rawWriter = OpenSharedWriter(rawPath, false);
                        _keyWriter = OpenSharedWriter(keyPath, false);
                    }
                    catch (Exception ex) { AppendSystemMessage("清空日志文件失败  " + ex.Message); }
                }
                else
                {
                    TruncateOrDeleteFile(rawPath);
                    TruncateOrDeleteFile(keyPath);
                }
                System.Threading.Interlocked.Exchange(ref _rawBytesWritten, 0);
            }
            UpdateStats();
        }

        public void OpenLogFile()
        {
            string path = IsOpen ? CurrentLogFile : LogPath(_cbPort.Text, false);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                AppendSystemMessage("当前还没有生成的日志文件");
                return;
            }
            try
            {
                const string key = @"\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\notepad++.exe";
                string editor = new[] {
                    Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER"+key,"",null) as string,
                    Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE"+key,"",null) as string,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Notepad++\notepad++.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Notepad++\notepad++.exe")
                }.FirstOrDefault(File.Exists);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = editor ?? "notepad++.exe",
                    Arguments = "\"" + path + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                AppendSystemMessage("无法打开日志文件: " + ex.Message);
            }
        }

        public void FocusCommandInput()
        {
            _tbCmd.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_flushTimer != null) { _flushTimer.Stop(); _flushTimer.Dispose(); }
                if (_autoSendTimer != null) { _autoSendTimer.Stop(); _autoSendTimer.Dispose(); }
                ClosePort(false);
            }
            base.Dispose(disposing);
        }
    }
}
