using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CaeGlobals;
using CaeMesh;

namespace PrePoMax
{
    internal sealed class FrmReloadParts : Form
    {
        private readonly DataGridView _grid = new();
        private readonly Button _ok = new();
        private readonly Label _summary = new();
        private readonly List<BasePart[]> _rows = new();
        private readonly Dictionary<BasePart, Bitmap> _images = new();
        private readonly FeMesh _old, _incoming;
        private readonly ReloadThumbnail[] _models;
        private readonly PictureBox[] _views = { new(), new() };
        private readonly Label[] _titles = { new(), new() };
        private readonly (BasePart Part, bool DimAll)[] _highlight = new (BasePart, bool)[2];
        private bool _refreshing;
        private readonly Dictionary<string, string> _matches;
        private Rectangle _dragBox;
        private int _row = -1, _side;
        private static string T(string key) => UiText.Get(key);

        internal Tuple<string[], string[]> Selection
        {
            get
            {
                var map = _rows.Where(r => r[1] != null).ToDictionary(r => r[1], r => r[0]?.Name ?? "+");
                var kept = _rows.Select(r => r[0]).ToHashSet();
                return Tuple.Create(_incoming.Parts.Values.Select(p => map.GetValueOrDefault(p, "-")).ToArray(),
                                    _old.Parts.Values.Where(p => !kept.Contains(p)).Select(p => p.Name).ToArray());
            }
        }

        internal FrmReloadParts(FeMesh old, FeMesh incoming, Dictionary<string, string> matches)
        {
            _old = old;
            _incoming = incoming;
            _matches = matches;
            Text = T("Match parts");
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(980, Math.Min(834, Screen.FromPoint(Cursor.Position).WorkingArea.Height - 64));
            MinimumSize = new Size(720, 560);
            _models = ReloadThumbnail.CreatePair(old, incoming);
            var overview = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, RowCount = 2,
                Height = ClientSize.Height / 3, BackColor = Color.White };
            overview.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            overview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int side = 0; side < 2; side++)
            {
                overview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                var title = _titles[side];
                title.Dock = DockStyle.Fill;
                title.TextAlign = ContentAlignment.MiddleCenter;
                title.AutoEllipsis = true;
                title.UseMnemonic = false;
                title.BackColor = Color.FromArgb(236, 242, 248);
                overview.Controls.Add(title, side, 0);
                var view = _views[side];
                view.Dock = DockStyle.Fill;
                view.SizeMode = PictureBoxSizeMode.Zoom;
                view.Click += (_, _) => _grid.ClearSelection();
                overview.Controls.Add(view, side, 1);
            }
            Resize += (_, _) => overview.Height = ClientSize.Height / 3;
            Padding = new Padding(14);
            var hint = new Label { Dock = DockStyle.Top, Height = 52, Text =
                T("Drag a part to another row to swap matches. Drop on the last row to unpair.") + Environment.NewLine +
                T("Unpaired current parts stay. Unpaired incoming parts are added. Delete takes effect on OK.") };

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = _grid.MultiSelect = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.BackgroundColor = Color.White;
            _grid.GridColor = Color.FromArgb(216, 224, 232);
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(211, 231, 252);
            _grid.DefaultCellStyle.SelectionForeColor = Color.Black;
            _grid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            _grid.RowTemplate.Height = 88;
            _grid.ColumnHeadersHeight = 32;
            _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            foreach (string header in new[] { "Current parts", "Incoming parts" })
            {
                _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T(header),
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 160 });
                _grid.Columns.Add(new DataGridViewButtonColumn { Width = 62, HeaderText = "" });
                if (_grid.Columns.Count == 2)
                    _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T("Action"), Width = 84,
                        DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter,
                            WrapMode = DataGridViewTriState.True } });
            }
            foreach (DataGridViewColumn c in _grid.Columns)
            {
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
                c.Resizable = DataGridViewTriState.False;
            }
            _grid.CellPainting += PaintPart;
            _grid.CellContentClick += (_, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex is not (1 or 4)) return;
                _rows[e.RowIndex][e.ColumnIndex == 1 ? 0 : 1] = null;
                RefreshRows();
            };
            _grid.AllowDrop = true;
            _grid.MouseDown += (_, e) =>
            {
                _dragBox = Rectangle.Empty;
                var hit = _grid.HitTest(e.X, e.Y);
                if (e.Button != MouseButtons.Left || hit.RowIndex < 0 || hit.ColumnIndex is not (0 or 3)) return;
                _row = hit.RowIndex;
                _side = hit.ColumnIndex / 3;
                if (_rows[_row][_side] == null) return;
                var size = SystemInformation.DragSize;
                _dragBox = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
            };
            _grid.MouseMove += (_, e) =>
            {
                if (e.Button != MouseButtons.Left || _dragBox.IsEmpty || _dragBox.Contains(e.Location)) return;
                _dragBox = Rectangle.Empty;
                _grid.DoDragDrop(_rows[_row][_side].Name, DragDropEffects.Move);
                _row = -1;
            };
            _grid.DragOver += (_, e) =>
            {
                int row = DropRow(e);
                if (row < 0) return;
                e.Effect = DragDropEffects.Move;
                _grid.CurrentCell = _grid[3 * _side, row];
            };
            _grid.DragDrop += (_, e) =>
            {
                int row = DropRow(e);
                if (row >= 0) Swap(_row, row, _side);
            };
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46,
                FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 9, 0, 0) };
            var cancel = new Button { Text = T("Cancel"), DialogResult = DialogResult.Cancel };
            var reset = new Button { Text = T("Reset") };
            reset.Click += (_, _) => ResetRows();
            _ok.Text = T("OK");
            _ok.DialogResult = DialogResult.OK;
            AcceptButton = _ok;
            CancelButton = cancel;
            foreach (var button in new[] { cancel, _ok, reset })
            {
                button.Size = new Size(88, 29);
                footer.Controls.Add(button);
            }
            _summary.AutoSize = true;
            _summary.Margin = new Padding(3, 10, 18, 0);
            footer.Controls.Add(_summary);
            Controls.AddRange(new Control[] { _grid, overview, hint, footer });
            _grid.SelectionChanged += (_, _) => UpdateOverview();
            Shown += (_, _) => _grid.ClearSelection();
            ResetRows();
        }

        private void UpdateOverview()
        {
            if (_refreshing || Disposing || IsDisposed) return;
            int index = _grid.SelectedRows.Count == 0 ? -1 : _grid.SelectedRows[0].Index;
            for (int side = 0; side < 2; side++)
            {
                var row = index >= 0 && index < _rows.Count ? _rows[index] : null;
                var selected = row?[side];
                bool dimAll = selected == null && row?[1 - side] != null;
                var view = _views[side];
                if (view.Image != null && (selected, dimAll) == _highlight[side]) continue;
                _highlight[side] = (selected, dimAll);
                var previous = view.Image;
                view.Image = _models[side].RenderSelection(selected, dimAll);
                previous?.Dispose();
                _titles[side].Text = T(side == 0 ? "Current model" : "Incoming model") +
                    (selected == null ? "" : "   ·   " + selected.Name);
                _titles[side].ForeColor = selected == null ? SystemColors.ControlText : Color.FromArgb(0, 82, 177);
            }
        }

        private int DropRow(DragEventArgs e)
        {
            if (_row < 0 || _row >= _rows.Count || _rows[_row][_side] == null ||
                e.Data.GetData(typeof(string)) as string != _rows[_row][_side].Name) return -1;
            var pt = _grid.PointToClient(new Point(e.X, e.Y));
            return _grid.HitTest(pt.X, pt.Y).RowIndex;
        }

        private void Swap(int from, int to, int side)
        {
            (_rows[from][side], _rows[to][side]) = (_rows[to][side], _rows[from][side]);
            RefreshRows(_rows[to][side]);
        }

        private void ResetRows()
        {
            _row = -1;
            _rows.Clear();
            var byOld = _matches.ToDictionary(k => k.Value, k => _incoming.Parts[k.Key]);
            foreach (var p in _old.Parts.Values) _rows.Add(new[] { p, byOld.GetValueOrDefault(p.Name) });
            foreach (var p in _incoming.Parts.Values)
                if (!_matches.ContainsKey(p.Name)) _rows.Add(new BasePart[] { null, p });
            RefreshRows();
        }

        private void RefreshRows(BasePart focus = null)
        {
            _refreshing = true;
            int first = Math.Max(0, _grid.FirstDisplayedScrollingRowIndex);
            _rows.RemoveAll(r => r[0] == null && r[1] == null);
            _ok.Enabled = _rows.Count > 0;
            int paired = _rows.Count(r => r[0] != null && r[1] != null);
            int added = _rows.Count(r => r[0] == null);
            int deleted = _old.Parts.Count - (_rows.Count - added);
            _summary.Text = $"{T("Replace")} {paired}    {T("Add")} {added}    {T("Delete")} {deleted}";
            _rows.Add(new BasePart[2]);
            _grid.Rows.Clear();
            foreach (var r in _rows)
            {
                string status = r[0] == null ? (r[1] == null ? "↓" : T("Add")) : r[1] == null ? T("Keep") : T("Substitute") + Environment.NewLine + "→";
                int index = _grid.Rows.Add(r[0]?.Name, null, status, r[1]?.Name, null);
                foreach (int side in new[] { 0, 1 })
                {
                    var cell = _grid[3 * side + 1, index];
                    if (r[side] == null) _grid.Rows[index].Cells[3 * side + 1] = new DataGridViewTextBoxCell();
                    else cell.Value = T("Delete");
                }
                _grid[2, index].Style.ForeColor = r[0] != null && r[1] != null ? Color.Teal : Color.DarkGoldenrod;
            }
            if (_grid.IsHandleCreated) _grid.FirstDisplayedScrollingRowIndex = Math.Min(first, _rows.Count - 1);
            if (focus == null) _grid.ClearSelection();
            else _grid.CurrentCell = _grid[0, _rows.FindIndex(r => r.Contains(focus))];
            _refreshing = false;
            UpdateOverview();
        }

        private void PaintPart(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex is not (0 or 3)) return;
            int side = e.ColumnIndex / 3;
            var part = _rows[e.RowIndex][side];
            if (part == null) return;
            if (!_images.TryGetValue(part, out var image))
                _images[part] = image = ReloadThumbnail.Render(side == 0 ? _old : _incoming, part);
            e.PaintBackground(e.ClipBounds, true);
            var b = e.CellBounds;
            int size = b.Height - 8;
            e.Graphics.DrawImage(image, b.X + 4, b.Y + 4, size, size);
            var text = new Rectangle(b.X + size + 10, b.Y + b.Height / 2 - Font.Height - 3, b.Width - size - 14, Font.Height + 3);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(e.Graphics, part.Name, Font, text, Color.FromArgb(30, 54, 76), flags);
            var box = part.BoundingBox;
            text.Y += text.Height;
            string extent = $"{box.MaxX - box.MinX:G5} × {box.MaxY - box.MinY:G5} × {box.MaxZ - box.MinZ:G5}";
            TextRenderer.DrawText(e.Graphics, extent, Font, text, Color.FromArgb(78, 96, 112), flags);
            e.Handled = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _refreshing = true;
                foreach (var image in _images.Values) image.Dispose();
                foreach (var view in _views) view.Image?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
