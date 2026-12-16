using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace B.Explorer.UI
{
    // Mapa de espaço: o que mais ocupa na pasta do painel ativo, em barras da maior para a menor, com a porcentagem e o
    // tamanho. Abre medindo as pastas (a coluna Tamanho do painel recebe os mesmos números) e se refaz a cada resultado.
    // Clique duplo numa pasta entra nela no painel, e o mapa mede a pasta nova: dá para descer até achar o que ocupa.
    sealed class SpaceMap : Form
    {
        static SpaceMap _open;

        readonly MainForm _main;
        readonly Pane _pane;
        readonly Label _title, _summary;
        readonly Rows _rows;

        public static bool IsOpen { get { return _open != null && !_open.IsDisposed; } }
#if DEV
        internal static Form Window { get { return IsOpen ? _open : null; } }
        internal static int RowCount { get { return IsOpen ? _open._rows.Count : -1; } }
#endif

        public static void OpenFor(MainForm main)
        {
            if (IsOpen && _open._pane == main.Active) { _open.Activate(); _open.Measure(); return; }
            if (IsOpen) _open.Close();
            _open = new SpaceMap(main, main.Active);
            _open.Show(main);
            _open.Measure();
        }

        SpaceMap(MainForm main, Pane pane)
        {
            _main = main;
            _pane = pane;
            Text = "Mapa de espaço";
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            MinimizeBox = false;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            Rectangle m = main.Bounds;
            Size = new Size(Math.Max(Theme.S(460), m.Width * 40 / 100), Math.Max(Theme.S(360), m.Height * 75 / 100));
            Location = new Point(m.Right - Width - Theme.S(24), m.Top + (m.Height - Height) / 2);
            Rectangle screen = Screen.FromControl(main).WorkingArea;
            Location = new Point(Math.Max(screen.Left, Math.Min(Left, screen.Right - Width)), Math.Max(screen.Top, Math.Min(Top, screen.Bottom - Height)));
            BackColor = Theme.P.Card;

            _title = new Label { Dock = DockStyle.Top, AutoEllipsis = true, Font = Theme.Semi(11f), ForeColor = Theme.P.Text,
                Height = Theme.S(30), Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), 0) };
            _summary = new Label { Dock = DockStyle.Top, AutoEllipsis = true, Font = Theme.F(9f), ForeColor = Theme.P.Text2,
                Height = Theme.S(26), Padding = new Padding(Theme.S(12), Theme.S(2), Theme.S(12), Theme.S(6)) };
            _rows = new Rows { Dock = DockStyle.Fill, BackColor = Theme.P.Bg };
            _rows.Open += OpenRow;
            Controls.Add(_rows);
            Controls.Add(_summary);
            Controls.Add(_title);

            _pane.SizesUpdated += Rebuild;
            _pane.Loaded += OnLoaded;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyWindow(this);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _pane.SizesUpdated -= Rebuild;
            _pane.Loaded -= OnLoaded;
            if (_open == this) _open = null;
            base.OnFormClosed(e);
        }

        // A pasta do painel terminou de listar (outra pasta, ou a mesma relida): mede o que falta.
        void OnLoaded()
        {
            if (IsDisposed) return;
            Measure();
        }

        void Measure()
        {
            if (_pane.IsDisposed) { Close(); return; }
            Rebuild();
            int unmeasured;
            long total;
            FolderSize.MapRows(_pane.List.Model.AllItems(), 1, out total, out unmeasured);
            if (unmeasured > 0) _pane.MeasureFolders();
            Rebuild();
        }

        void Rebuild()
        {
            if (IsDisposed || _pane.IsDisposed) return;
            string path = _pane.CurrentPath;
            _title.Text = path.Length == 0 ? "Este Computador" : PathUtil.Name(path).Length > 0 ? PathUtil.Name(path) : path;
            long total;
            int unmeasured;
            List<FolderSize.Row> rows = FolderSize.MapRows(_pane.List.Model.AllItems(), Tuning.SpaceMapRows, out total, out unmeasured);
            string s = Format.Size(total) + " em " + path;
            if (_pane.MeasuringSizes) s = "Medindo... faltam " + _pane.MeasureLeft + (_pane.MeasureLeft == 1 ? " pasta" : " pastas") + "  ·  " + s;
            else if (unmeasured > 0) s += "  ·  " + unmeasured + (unmeasured == 1 ? " pasta não medida" : " pastas não medidas");
            _summary.Text = s;
            _rows.Set(rows);
        }

        void OpenRow(FolderSize.Row r)
        {
            if (r == null || r.Item == null || !r.Item.IsDir || _pane.IsDisposed) return;
            _pane.Navigate(r.Item.Path);   // ao terminar de listar, OnLoaded mede a pasta nova
        }

        // As linhas: nome, barra proporcional, porcentagem e tamanho.
        sealed class Rows : Control
        {
            List<FolderSize.Row> _rows = new List<FolderSize.Row>();
            int _scroll, _hover = -1;
            public event Action<FolderSize.Row> Open;

            public int Count { get { return _rows.Count; } }

            public Rows()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            }

            int RowH { get { return Theme.S(34); } }

            public void Set(List<FolderSize.Row> rows)
            {
                _rows = rows ?? new List<FolderSize.Row>();
                ClampScroll();
                Invalidate();
            }

            void ClampScroll()
            {
                int max = Math.Max(0, _rows.Count * RowH - ClientSize.Height);
                _scroll = Math.Max(0, Math.Min(_scroll, max));
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                _scroll -= e.Delta / 120 * RowH * 2;
                ClampScroll();
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int i = (e.Y + _scroll) / RowH;
                int h = i >= 0 && i < _rows.Count ? i : -1;
                if (h != _hover) { _hover = h; Invalidate(); }
                Cursor = h >= 0 && _rows[h].Item != null && _rows[h].Item.IsDir ? Cursors.Hand : Cursors.Default;
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                if (_hover != -1) { _hover = -1; Invalidate(); }
            }

            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                int i = (e.Y + _scroll) / RowH;
                if (i < 0 || i >= _rows.Count) return;
                Action<FolderSize.Row> h = Open;
                if (h != null) h(_rows[i]);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                var p = Theme.P;
                g.Clear(BackColor);
                int pad = Theme.S(12), rowH = RowH;
                int sizeW = Theme.S(78), pctW = Theme.S(52), nameW = Math.Max(Theme.S(120), Width * 36 / 100);
                int barX = pad + nameW + Theme.S(8), barW = Math.Max(Theme.S(20), Width - barX - pctW - sizeW - pad - Theme.S(8));
                TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                if (_rows.Count == 0)
                {
                    Theme.Text(g, "Nada medido ainda.", Theme.F(9.5f), p.Text2, new Rectangle(pad, 0, Width - 2 * pad, rowH), flags);
                    return;
                }
                int first = _scroll / rowH;
                for (int i = first; i < _rows.Count; i++)
                {
                    int y = i * rowH - _scroll;
                    if (y > Height) break;
                    FolderSize.Row r = _rows[i];
                    if (i == _hover)
                        using (var b = new SolidBrush(Theme.Mix(p.Bg, p.Text, 0.06f))) g.FillRectangle(b, 0, y, Width, rowH);
                    bool dir = r.Item != null && r.Item.IsDir;
                    Color nameColor = r.Item == null ? p.Text2 : p.Text;
                    Theme.Text(g, (dir ? "▸ " : "") + r.Label, Theme.F(9.5f), nameColor, new Rectangle(pad, y, nameW, rowH), flags);
                    int bh = Theme.S(12), by = y + (rowH - bh) / 2;
                    using (var b = new SolidBrush(Theme.Mix(p.Bg, p.Text, 0.10f))) g.FillRectangle(b, barX, by, barW, bh);
                    int fill = (int)Math.Round(barW * r.Share);
                    if (r.Share > 0 && fill < 2) fill = 2;
                    Color bar = dir ? p.Blue : r.Item == null ? p.Text3 : Theme.Mix(p.Blue, p.Text2, 0.55f);
                    using (var b = new SolidBrush(bar)) g.FillRectangle(b, barX, by, fill, bh);
                    Theme.Text(g, FolderSize.Percent(r.Share), Theme.F(9f), p.Text2, new Rectangle(barX + barW + Theme.S(4), y, pctW, rowH), flags | TextFormatFlags.Right);
                    Theme.Text(g, Format.Size(r.Bytes), Theme.F(9f), p.Text2, new Rectangle(Width - pad - sizeW, y, sizeW, rowH), flags | TextFormatFlags.Right);
                }
            }
        }
    }
}
