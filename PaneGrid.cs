using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SerialToolWithBESLog
{
    internal sealed class PaneGrid : TableLayoutPanel
    {
        private const int HitMargin = 5;
        private const int MinCellWidth = 220;
        private const int MinCellHeight = 160;

        private int _hoverCol = -1;
        private int _hoverRow = -1;
        private int _dragCol = -1;
        private int _dragRow = -1;
        private Point _dragStart;
        private float[] _startCols;
        private float[] _startRows;
        private int _startTotalW;
        private int _startTotalH;

        public event EventHandler LayoutProportionsChanged;

        public PaneGrid()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        public float[] GetColumnWeights()
        {
            return NormalizeStyles(ColumnStyles.Cast<ColumnStyle>().Select(s => s.Width).ToArray());
        }

        public float[] GetRowWeights()
        {
            return NormalizeStyles(RowStyles.Cast<RowStyle>().Select(s => s.Height).ToArray());
        }

        public void ApplyWeights(float[] colWeights, float[] rowWeights)
        {
            SuspendLayout();
            if (colWeights != null && colWeights.Length == ColumnStyles.Count && colWeights.Length > 0)
            {
                var norm = NormalizeStyles(colWeights);
                for (int i = 0; i < norm.Length; i++)
                {
                    ColumnStyles[i].SizeType = SizeType.Percent;
                    ColumnStyles[i].Width = norm[i];
                }
            }
            if (rowWeights != null && rowWeights.Length == RowStyles.Count && rowWeights.Length > 0)
            {
                var norm = NormalizeStyles(rowWeights);
                for (int i = 0; i < norm.Length; i++)
                {
                    RowStyles[i].SizeType = SizeType.Percent;
                    RowStyles[i].Height = norm[i];
                }
            }
            ResumeLayout(true);
            Invalidate();
        }

        public void ResetProportions()
        {
            SuspendLayout();
            if (ColumnStyles.Count > 0)
            {
                float w = 100f / ColumnStyles.Count;
                for (int i = 0; i < ColumnStyles.Count; i++)
                {
                    ColumnStyles[i].SizeType = SizeType.Percent;
                    ColumnStyles[i].Width = w;
                }
            }
            if (RowStyles.Count > 0)
            {
                float h = 100f / RowStyles.Count;
                for (int i = 0; i < RowStyles.Count; i++)
                {
                    RowStyles[i].SizeType = SizeType.Percent;
                    RowStyles[i].Height = h;
                }
            }
            ResumeLayout(true);
            Invalidate();
            RaiseChanged();
        }

        public void DragDividerBy(int colIndex, int rowIndex, int deltaX, int deltaY)
        {
            var widths = GetColumnWidths();
            var heights = GetRowHeights();
            int totalW = widths.Sum();
            int totalH = heights.Sum();
            var cols = GetColumnWeights();
            var rows = GetRowWeights();

            SuspendLayout();
            bool changed = false;
            if (colIndex >= 0 && colIndex < cols.Length - 1 && totalW > 0)
            {
                ApplyDelta(cols, colIndex, deltaX, totalW, MinCellWidth);
                for (int i = 0; i < cols.Length; i++) ColumnStyles[i].Width = cols[i];
                changed = true;
            }
            if (rowIndex >= 0 && rowIndex < rows.Length - 1 && totalH > 0)
            {
                ApplyDelta(rows, rowIndex, deltaY, totalH, MinCellHeight);
                for (int i = 0; i < rows.Length; i++) RowStyles[i].Height = rows[i];
                changed = true;
            }
            ResumeLayout(true);
            if (changed)
            {
                Invalidate();
                RaiseChanged();
            }
        }

        private static void ApplyDelta(float[] weights, int index, int deltaPx, int totalPx, int minPx)
        {
            float sum = weights[index] + weights[index + 1];
            float deltaPct = deltaPx * 100f / totalPx;
            float minPct = Math.Min(sum * 0.45f, minPx * 100f / totalPx);
            float first = weights[index] + deltaPct;
            if (first < minPct) first = minPct;
            if (first > sum - minPct) first = sum - minPct;
            weights[index] = first;
            weights[index + 1] = sum - first;
        }

        private static float[] NormalizeStyles(float[] values)
        {
            if (values == null || values.Length == 0) return new float[0];
            float sum = 0f;
            for (int i = 0; i < values.Length; i++)
                sum += values[i] > 0f ? values[i] : 0f;
            var result = new float[values.Length];
            if (sum <= 0.001f)
            {
                float equal = 100f / values.Length;
                for (int i = 0; i < values.Length; i++) result[i] = equal;
            }
            else
            {
                for (int i = 0; i < values.Length; i++)
                    result[i] = (values[i] > 0f ? values[i] : 0f) * 100f / sum;
            }
            return result;
        }

        private void HitTestDivider(Point p, out int col, out int row)
        {
            col = -1;
            row = -1;
            var widths = GetColumnWidths();
            if (widths.Length > 1)
            {
                int x = Padding.Left;
                for (int c = 0; c < widths.Length - 1; c++)
                {
                    x += widths[c];
                    if (Math.Abs(p.X - x) <= HitMargin)
                    {
                        col = c;
                        break;
                    }
                }
            }
            var heights = GetRowHeights();
            if (heights.Length > 1)
            {
                int y = Padding.Top;
                for (int r = 0; r < heights.Length - 1; r++)
                {
                    y += heights[r];
                    if (Math.Abs(p.Y - y) <= HitMargin)
                    {
                        row = r;
                        break;
                    }
                }
            }
        }

        private void UpdateCursor(int col, int row)
        {
            if (col >= 0 && row >= 0) Cursor = Cursors.SizeAll;
            else if (col >= 0) Cursor = Cursors.VSplit;
            else if (row >= 0) Cursor = Cursors.HSplit;
            else Cursor = Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int col, row;
            HitTestDivider(e.Location, out col, out row);
            if (col < 0 && row < 0) return;

            _dragCol = col;
            _dragRow = row;
            _dragStart = e.Location;
            _startCols = GetColumnWeights();
            _startRows = GetRowWeights();
            _startTotalW = GetColumnWidths().Sum();
            _startTotalH = GetRowHeights().Sum();
            Capture = true;
            UpdateCursor(_dragCol, _dragRow);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragCol >= 0 || _dragRow >= 0)
            {
                SuspendLayout();
                if (_dragCol >= 0 && _startCols != null && _dragCol < _startCols.Length - 1 && _startTotalW > 0)
                {
                    var next = (float[])_startCols.Clone();
                    ApplyDelta(next, _dragCol, e.X - _dragStart.X, _startTotalW, MinCellWidth);
                    for (int i = 0; i < next.Length && i < ColumnStyles.Count; i++)
                        ColumnStyles[i].Width = next[i];
                }
                if (_dragRow >= 0 && _startRows != null && _dragRow < _startRows.Length - 1 && _startTotalH > 0)
                {
                    var next = (float[])_startRows.Clone();
                    ApplyDelta(next, _dragRow, e.Y - _dragStart.Y, _startTotalH, MinCellHeight);
                    for (int i = 0; i < next.Length && i < RowStyles.Count; i++)
                        RowStyles[i].Height = next[i];
                }
                ResumeLayout(true);
                Invalidate();
                return;
            }

            int col, row;
            HitTestDivider(e.Location, out col, out row);
            if (col != _hoverCol || row != _hoverRow)
            {
                _hoverCol = col;
                _hoverRow = row;
                UpdateCursor(col, row);
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragCol >= 0 || _dragRow >= 0)
            {
                _dragCol = -1;
                _dragRow = -1;
                _startCols = null;
                _startRows = null;
                Capture = false;
                int col, row;
                HitTestDivider(e.Location, out col, out row);
                _hoverCol = col;
                _hoverRow = row;
                UpdateCursor(col, row);
                Invalidate();
                RaiseChanged();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragCol < 0 && _dragRow < 0 && (_hoverCol >= 0 || _hoverRow >= 0))
            {
                _hoverCol = -1;
                _hoverRow = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int col, row;
            HitTestDivider(e.Location, out col, out row);
            if (col >= 0 || row >= 0)
                ResetProportions();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var widths = GetColumnWidths();
            var heights = GetRowHeights();

            if (widths.Length > 1)
            {
                int x = Padding.Left;
                for (int c = 0; c < widths.Length - 1; c++)
                {
                    x += widths[c];
                    bool dragging = _dragCol == c;
                    bool hovering = _hoverCol == c;
                    if (dragging || hovering)
                    {
                        using (var brush = new SolidBrush(dragging ? Color.FromArgb(37, 99, 235) : Color.FromArgb(96, 165, 250)))
                            e.Graphics.FillRectangle(brush, x - 2, Padding.Top + 4, 4, Math.Max(0, Height - Padding.Vertical - 8));
                    }
                    else
                    {
                        using (var brush = new SolidBrush(Color.FromArgb(203, 213, 225)))
                            e.Graphics.FillRectangle(brush, x - 1, Height / 2 - 18, 2, 36);
                    }
                }
            }

            if (heights.Length > 1)
            {
                int y = Padding.Top;
                for (int r = 0; r < heights.Length - 1; r++)
                {
                    y += heights[r];
                    bool dragging = _dragRow == r;
                    bool hovering = _hoverRow == r;
                    if (dragging || hovering)
                    {
                        using (var brush = new SolidBrush(dragging ? Color.FromArgb(37, 99, 235) : Color.FromArgb(96, 165, 250)))
                            e.Graphics.FillRectangle(brush, Padding.Left + 4, y - 2, Math.Max(0, Width - Padding.Horizontal - 8), 4);
                    }
                    else
                    {
                        using (var brush = new SolidBrush(Color.FromArgb(203, 213, 225)))
                            e.Graphics.FillRectangle(brush, Width / 2 - 18, y - 1, 36, 2);
                    }
                }
            }
        }

        private void RaiseChanged()
        {
            var handler = LayoutProportionsChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
