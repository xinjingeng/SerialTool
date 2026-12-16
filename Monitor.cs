using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace SerialToolWithBESLog
{
    public partial class SerialPortPane
    {
        private readonly object _readLock = new object();
        private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
        private volatile bool _stamp = true;
        private long _received, _sent;
        private Panel _findBar;
        private TextBox _query;
        private Label _match;
        private bool _resumeAfterFind;
        public string Description { get { return _tag + "  ·  " + (_cbPort.Text.Length == 0 ? "未选择" : _cbPort.Text); } }
        public void Highlight(bool active)
        {
            BackColor = active ? Color.FromArgb(39,130,223) : BorderColor;
            _lblTitle.ForeColor = active ? AccentBlue : Color.SlateGray;
        }
        public void FillCommand(string body, bool? hex)
        {
            _chkAuto.Checked = false;
            if (hex.HasValue) _chkHex.Checked = hex.Value;
            _tbCmd.Text = body;
            _tbCmd.Focus();
            int pos = body.IndexOf("{参数}",StringComparison.Ordinal);
            if (pos >= 0) _tbCmd.Select(pos,4);
            else _tbCmd.SelectionStart = body.Length;
        }
        private static void QueueDisplay(StringBuilder queue,string text,int limit)
        {
            queue.Append(text);
            if (queue.Length > limit) {
                queue.Remove(0,queue.Length-limit*3/4);
                queue.Insert(0,"[SYS] 显示缓存已截断，请查看日志文件。\r\n");
            }
        }
        private static string SizeOf(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1048576) return (n/1024.0).ToString("0.0")+" K";
            return (n/1048576.0).ToString("0.00")+" M";
        }
        private long _lastReportedFileBytes = -1;
        public long LogFileBytes { get { return System.Threading.Interlocked.Read(ref _rawBytesWritten); } }
        public string LogFileSizeText { get { return SizeOf(LogFileBytes); } }
        public event Action<SerialPortPane> LogFileSizeChanged;
        private void UpdateStats()
        {
            string t = "RX "+SizeOf(System.Threading.Interlocked.Read(ref _received))+"   TX "+SizeOf(_sent);
            if (_lblSize.Text != t) _lblSize.Text = t;
            long fb = LogFileBytes;
            if (fb != _lastReportedFileBytes)
            {
                _lastReportedFileBytes = fb;
                if (LogFileSizeChanged != null) LogFileSizeChanged(this);
            }
        }
        private void BuildFind(Panel outer)
        {
            _findBar = new Panel { Dock = DockStyle.Top, Height = 34, Visible = false, BackColor = Color.FromArgb(223,236,249), Padding = new Padding(6,4,6,3) };
            _query = new TextBox { Dock = DockStyle.Fill };
            _match = new Label { Dock = DockStyle.Right, Width = 95, TextAlign = ContentAlignment.MiddleCenter };
            _findBar.Controls.Add(_query);
            _findBar.Controls.Add(_match);
            foreach (string name in new[]{"上一个","下一个","关闭"})
            {
                var b = MakeButton(name,Color.White,AccentBlue,60);
                b.Dock = DockStyle.Right;
                string action = name;
                b.Click += delegate { if (action=="关闭") EndFind(); else FindNext(action=="上一个"); };
                _findBar.Controls.Add(b);
            }
            _query.KeyDown += (s,e) => {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndFind(); }
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FindNext(e.Shift); }
            };
            _query.TextChanged += delegate { _match.Text = "回车查找"; };
            outer.Controls.Add(_findBar);
        }
        public void ShowFind()
        {
            NotifyActivated();
            if (!_findBar.Visible)
            {
                _resumeAfterFind = !_pauseScroll;
                if (!_pauseScroll) _btnPause.PerformClick();
                _findBar.Visible = true;
                if (_rtLog.SelectionLength > 0 && _rtLog.SelectionLength < 100) _query.Text = _rtLog.SelectedText;
            }
            _match.Text = "回车查找";
            _query.Focus();
            _query.SelectAll();
        }
        private void HideFind() { _findBar.Visible = false; _resumeAfterFind = false; }
        private void EndFind()
        {
            bool resume = _resumeAfterFind;
            HideFind();
            if (resume && _pauseScroll) _btnPause.PerformClick();
            _rtLog.Focus();
        }
        public void FindNext(bool reverse)
        {
            if (!_findBar.Visible) ShowFind();
            string q = _query.Text;
            if (q.Length == 0) return;
            string source = _rtLog.Text;
            int start = Math.Min(source.Length,_rtLog.SelectionStart);
            int pos = reverse ? (start == 0 ? -1 : source.LastIndexOf(q,start-1,StringComparison.OrdinalIgnoreCase))
                              : source.IndexOf(q,Math.Min(source.Length,start+_rtLog.SelectionLength),StringComparison.OrdinalIgnoreCase);
            bool wrap = pos < 0;
            if (wrap) pos = reverse ? source.LastIndexOf(q,StringComparison.OrdinalIgnoreCase) : source.IndexOf(q,StringComparison.OrdinalIgnoreCase);
            if (pos < 0) { _match.Text = "未找到"; return; }
            _rtLog.Select(pos,q.Length);
            _rtLog.ScrollToCaret();
            _match.Text = (wrap ? "循环 " : "")+"行 "+(_rtLog.GetLineFromCharIndex(pos)+1);
        }
    }
}
