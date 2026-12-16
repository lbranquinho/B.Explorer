using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace B.Explorer.UI
{
    // Base dos controles desenhados à mão.
    public class PControl : Control, IThemed
    {
        public PControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.P.Bg;
        }

        public virtual void ApplyTheme(Color surface) { BackColor = surface; Invalidate(); }
        public virtual Color Surface { get { return BackColor; } }

        protected bool Hover, Down;
        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
    }

    public enum BtnKind { Primary, Secondary, Outline, Danger, Ghost }

    public class PButton : PControl
    {
        public BtnKind Kind = BtnKind.Primary;
        public string Glyph;
        bool _busy;

        public PButton(string text, BtnKind kind, string glyph)
        {
            Text = text;
            Kind = kind;
            Glyph = glyph;
            Cursor = Cursors.Hand;
            Height = Theme.S(Tuning.ButtonHeight + 2 * Tuning.FocusRingPx);
            Width = PreferredWidth;
            TabStop = true;
        }

        public int PreferredWidth
        {
            get
            {
                if (string.IsNullOrEmpty(Text)) return Theme.S(36);
                int w = TextRenderer.MeasureText(Text, Theme.F(9.5f)).Width + Theme.S(28 + 2 * Tuning.FocusRingPx);
                if (!string.IsNullOrEmpty(Glyph)) w += Theme.S(24);
                return Math.Max(w, Theme.S(84));
            }
        }

        string _busyText;

        // Mostra "Aguarde..." (ou BusyText) e bloqueia cliques enquanto uma tarefa roda.
        public bool Busy
        {
            get { return _busy; }
            set { _busy = value; if (!value) _busyText = null; Enabled = !value; Invalidate(); }
        }

        public string BusyText
        {
            get { return _busyText; }
            set { _busyText = value; Invalidate(); }
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // Estilo macOS: o corpo do botão fica recuado da borda do controle pela largura do anel de foco, que é desenhado
        // nessa margem (azul translúcido, por fora do corpo) quando o foco do teclado está nele.
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Hq(g);
            g.Clear(BackColor);
            Palette p = Theme.P;
            float ring = Theme.Sf(Tuning.FocusRingPx);
            var r = new RectangleF(ring + 0.5f, ring + 0.5f, Width - 2 * ring - 1.5f, Height - 2 * ring - 1.5f);
            float rad = Math.Min(Theme.Sf(Tuning.ButtonRadius), r.Height / 2f);
            Color fore = p.Text;
            switch (Kind)
            {
                case BtnKind.Primary:
                case BtnKind.Danger:
                {
                    Color fill = Kind == BtnKind.Primary ? p.Sel : p.Danger;
                    fore = Color.White;
                    if (!Enabled)
                    {
                        // o texto sai pelo GDI, que ignora transparência: apagado é misturar fundo e texto com o que está atrás
                        fill = Theme.Mix(fill, BackColor, 0.55f);
                        fore = Theme.Mix(Color.White, fill, 0.45f);
                    }
                    else if (Down) fill = Theme.Mix(fill, Color.Black, 0.12f);
                    else if (Hover) fill = Theme.Mix(fill, Color.White, 0.08f);
                    Theme.FillRound(g, fill, r, rad);
                    break;
                }
                case BtnKind.Secondary:
                    if (p.Dark)
                        // escuro: cinza translúcido sobre o fundo, sem borda
                        Theme.FillRound(g, Theme.Mix(BackColor, Color.White, Down ? 0.28f : Hover ? 0.22f : 0.16f), r, rad);
                    else
                    {
                        // claro: branco com borda fina e uma sombra de meio pixel embaixo, como o botão comum do macOS
                        Theme.FillRound(g, Theme.Mix(BackColor, p.Text, 0.10f), new RectangleF(r.X, r.Y + 0.75f, r.Width, r.Height), rad);
                        Theme.FillRound(g, Down ? Theme.Mix(p.Input, p.Text, 0.08f) : Hover ? Theme.Mix(p.Input, p.Text, 0.03f) : p.Input, r, rad);
                        Theme.DrawRound(g, Theme.Mix(BackColor, p.Text, 0.16f), r, rad, 1f);
                    }
                    break;
                case BtnKind.Outline:
                    Theme.FillRound(g, Hover ? Theme.Alpha(p.Blue, 30) : Theme.Alpha(p.Blue, 10), r, rad);
                    Theme.DrawRound(g, Theme.Alpha(p.Blue, Hover ? 230 : 150), r, rad, Theme.Sf(1.2f));
                    fore = p.Blue;
                    break;
                case BtnKind.Ghost:
                    if (Hover) Theme.FillRound(g, Theme.Mix(BackColor, p.Text, Down ? 0.14f : 0.08f), r, rad);
                    fore = p.Text2;
                    break;
            }
            if (Focused && ShowFocusCues)
                Theme.DrawRound(g, Theme.Alpha(p.Blue, 128), RectangleF.Inflate(r, ring / 2f, ring / 2f), rad + ring / 2f, ring);
            // o texto sai pelo GDI, que ignora transparência: nos botões sem fundo cheio, apagado é misturar com o fundo
            if (!Enabled && Kind != BtnKind.Primary && Kind != BtnKind.Danger) fore = Theme.Mix(fore, BackColor, 0.6f);
            string text = _busy ? (_busyText ?? "Aguarde...") : Text;
            if (string.IsNullOrEmpty(text))
            {
                if (!string.IsNullOrEmpty(Glyph)) Theme.Glyph(g, Glyph, 12f, fore, new Rectangle(0, 0, Width, Height));
            }
            else
            {
                Font f = Theme.F(9.5f);   // o macOS escreve os botões no peso normal
                Size ts = TextRenderer.MeasureText(text, f);
                int gw = string.IsNullOrEmpty(Glyph) ? 0 : Theme.S(22);
                int x = (Width - ts.Width - gw) / 2;
                if (gw > 0) Theme.Glyph(g, Glyph, 11f, fore, new Rectangle(x, 0, Theme.S(18), Height));
                Theme.Text(g, text, f, fore, new Rectangle(x + gw, 0, ts.Width + 4, Height), TextFormatFlags.VerticalCenter);
            }
        }
    }

    // Caixa de marcar (ou opção de uma escolha, com Radio) desenhada no tema.
    public sealed class PCheck : PControl
    {
        public readonly bool Radio;
        bool _checked;

        public event EventHandler CheckedChanged;

        public PCheck(string text, bool radio)
        {
            Text = text;
            Radio = radio;
            TabStop = true;
            Cursor = Cursors.Hand;
            Height = Theme.S(26);
            Width = PreferredWidth;
        }

        public int PreferredWidth { get { return Theme.S(26) + TextRenderer.MeasureText(Text ?? "", Theme.F(9.5f)).Width + Theme.S(8); } }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Focus();
            Checked = Radio || !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Theme.Hq(g);
            Palette p = Theme.P;
            // Como no macOS: caixa de 14 px com canto de 3,5; marcada, azul cheio com o visto branco; a opção escolhida é um
            // círculo azul com um ponto branco. O foco do teclado é o anel azul translúcido em volta da caixa.
            int box = Theme.S(14);
            var r = new RectangleF(Theme.S(5) + 0.5f, (Height - box) / 2 + 0.5f, box - 1, box - 1);
            Color edge = Hover ? Theme.Mix(p.Outline, p.Text, 0.3f) : p.Outline;
            Color empty = p.Dark ? Theme.Mix(BackColor, Color.White, 0.10f) : p.Input;
            float ring = Theme.Sf(Tuning.FocusRingPx);
            if (Radio)
            {
                if (_checked)
                {
                    using (var b = new SolidBrush(p.Blue)) g.FillEllipse(b, r);
                    float d = box * 0.4f;
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
                }
                else
                {
                    using (var b = new SolidBrush(empty)) g.FillEllipse(b, r);
                    using (var pen = new Pen(edge, 1f)) g.DrawEllipse(pen, r);
                }
                if (Focused && ShowFocusCues)
                    using (var pen = new Pen(Theme.Alpha(p.Blue, 128), ring)) g.DrawEllipse(pen, RectangleF.Inflate(r, ring / 2f, ring / 2f));
            }
            else
            {
                float rad = Theme.Sf(3.5f);
                if (_checked)
                {
                    Theme.FillRound(g, p.Blue, r, rad);
                    Theme.Glyph(g, G.Check, 8f, Color.White, Rectangle.Round(r));
                }
                else
                {
                    Theme.FillRound(g, empty, r, rad);
                    Theme.DrawRound(g, edge, r, rad, 1f);
                }
                if (Focused && ShowFocusCues)
                    Theme.DrawRound(g, Theme.Alpha(p.Blue, 128), RectangleF.Inflate(r, ring / 2f, ring / 2f), rad + ring / 2f, ring);
            }
            var tr = new Rectangle(Theme.S(26), 0, Width - Theme.S(26), Height);
            Theme.Text(g, Text ?? "", Theme.F(9.5f), Enabled ? p.Text : p.Text3, tr, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Abas desenhadas como o controle segmentado do macOS.
    public sealed class TabStrip : PControl
    {
        string[] _titles = new string[0];
        int _selected, _hover = -1;

        public event EventHandler SelectedChanged;

        public TabStrip()
        {
            TabStop = true;
            Height = Theme.S(36);
        }

        public void SetTitles(string[] titles)
        {
            _titles = titles ?? new string[0];
            Invalidate();
        }

        public int Selected
        {
            get { return _selected; }
            set
            {
                if (value < 0 || value >= _titles.Length || value == _selected) return;
                _selected = value;
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        Rectangle TabRect(int i)
        {
            int x = 0;
            for (int k = 0; k < _titles.Length; k++)
            {
                int w = TextRenderer.MeasureText(_titles[k], Theme.F(9.5f)).Width + Theme.S(28);
                if (k == i) return new Rectangle(x, 0, w, Height - 1);
                x += w;
            }
            return Rectangle.Empty;
        }

        int At(Point pt)
        {
            for (int i = 0; i < _titles.Length; i++)
                if (TabRect(i).Contains(pt)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = At(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != _hover) { _hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = At(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0) Selected = i;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Selected = Math.Max(0, _selected - 1);
            else if (e.KeyCode == Keys.Right) Selected = Math.Min(_titles.Length - 1, _selected + 1);
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // Controle segmentado do macOS: um trilho cinza com cantos arredondados e o segmento escolhido numa pílula clara.
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Theme.Hq(g);
            Palette p = Theme.P;
            if (_titles.Length == 0) return;
            Rectangle last = TabRect(_titles.Length - 1);
            int ty = Theme.S(4), th = Height - 2 * Theme.S(4);
            var track = new RectangleF(0.5f, ty + 0.5f, last.Right - 1, th - 1);
            Theme.FillRound(g, Theme.Mix(BackColor, p.Text, p.Dark ? 0.12f : 0.08f), track, Theme.Sf(7));
            for (int i = 0; i < _titles.Length; i++)
            {
                Rectangle r = TabRect(i);
                bool sel = i == _selected;
                var seg = new RectangleF(r.X + Theme.S(2), ty + Theme.S(2), r.Width - Theme.S(4), th - Theme.S(4));
                if (sel)
                {
                    Color pill = p.Dark ? Theme.Mix(BackColor, Color.White, 0.26f) : p.Input;
                    if (!p.Dark) Theme.FillRound(g, Theme.Mix(BackColor, p.Text, 0.18f), new RectangleF(seg.X, seg.Y + 0.75f, seg.Width, seg.Height), Theme.Sf(5));
                    Theme.FillRound(g, pill, seg, Theme.Sf(5));
                    if (Focused && ShowFocusCues)
                        Theme.DrawRound(g, Theme.Alpha(p.Blue, 128), RectangleF.Inflate(seg, 1, 1), Theme.Sf(6), Theme.Sf(2));
                }
                else if (i == _hover)
                    Theme.FillRound(g, Theme.Mix(BackColor, p.Text, p.Dark ? 0.18f : 0.13f), seg, Theme.Sf(5));
                Theme.Text(g, _titles[i], Theme.F(9.5f), sel ? p.Text : p.Text2, r, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    // Uma coluna de GridList. Colunas vizinhas com o mesmo Group ganham um título comum numa linha acima.
    public sealed class GridColumn
    {
        public string Group, Title;
        public int Width;       // 0: ocupa o que sobra (uma só)
        public bool Right;      // alinhada à direita
        public bool Path;       // reticências no meio do caminho, para o nome do arquivo aparecer
        public bool Main;       // texto principal (as outras em Text2)
    }

    // Lista de texto com colunas e seleção múltipla (clique, Ctrl, Shift, setas, Ctrl+A), desenhada no tema. Só desenha
    // as linhas visíveis.
    public sealed class GridList : PControl
    {
        readonly List<GridColumn> _cols = new List<GridColumn>();
        List<string[]> _rows = new List<string[]>();
        readonly HashSet<int> _sel = new HashSet<int>();
        int _anchor = -1, _focus = -1, _scroll, _thumbGrab = -1;
        public string EmptyText = "";
        public bool Selectable = true;

        // A cor de uma célula (linha, coluna) pelo papel de Theme.LabelColor ("danger", "3"...); null: a cor de sempre.
        public Func<int, int, string> CellRole;
        // O texto da dica da linha sob o mouse (null: sem dica). Serve para ler inteiro o que a coluna corta.
        public Func<int, string> RowTip;
        ToolTip _tip;
        int _tipRow = -1;

        public event EventHandler SelectionChanged;

        public GridList()
        {
            TabStop = true;
            BackColor = Theme.P.Input;
        }

        public IList<GridColumn> Columns { get { return _cols; } }
        public int RowCount { get { return _rows.Count; } }

        public override void ApplyTheme(Color surface) { BackColor = Theme.P.Input; Invalidate(); }

        bool Grouped
        {
            get
            {
                foreach (GridColumn c in _cols) if (c.Group != null) return true;
                return false;
            }
        }

        int HeaderH { get { return Grouped ? Theme.S(48) : Theme.S(28); } }
        static int RowH { get { return Theme.S(26); } }
        int ViewH { get { return Math.Max(0, Height - HeaderH - 1); } }
        int ContentH { get { return _rows.Count * RowH; } }
        bool Scrolls { get { return ContentH > ViewH; } }
        int BarW { get { return Theme.S(12); } }

        // Troca as linhas; selected: os índices que ficam selecionados.
        public void SetRows(List<string[]> rows, ICollection<int> selected)
        {
            _rows = rows ?? new List<string[]>();
            _tipRow = -1;   // a próxima passada do mouse lê o texto novo
            _sel.Clear();
            if (Selectable && selected != null)
                foreach (int i in selected)
                    if (i >= 0 && i < _rows.Count) _sel.Add(i);
            if (_focus >= _rows.Count) _focus = _rows.Count - 1;
            if (_anchor >= _rows.Count) _anchor = -1;
            ClampScroll();
            Invalidate();
            Raise();
        }

        public List<int> SelectedIndices
        {
            get
            {
                var l = new List<int>(_sel);
                l.Sort();
                return l;
            }
        }

        public void SelectAll()
        {
            if (!Selectable) return;
            for (int i = 0; i < _rows.Count; i++) _sel.Add(i);
            Invalidate();
            Raise();
        }

        void Raise()
        {
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        void ClampScroll()
        {
            _scroll = Math.Max(0, Math.Min(_scroll, ContentH - ViewH));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();
        }

        void EnsureVisible(int row)
        {
            if (row < 0) return;
            int top = row * RowH;
            if (top < _scroll) _scroll = top;
            else if (top + RowH > _scroll + ViewH) _scroll = top + RowH - ViewH;
            ClampScroll();
        }

        int RowAt(int y)
        {
            if (y < HeaderH) return -1;
            int r = (y - HeaderH + _scroll) / RowH;
            return r >= 0 && r < _rows.Count ? r : -1;
        }

        Rectangle Thumb()
        {
            int track = ViewH - Theme.S(4);
            int thumb = Math.Max(Theme.S(20), track * ViewH / Math.Max(1, ContentH));
            int max = Math.Max(1, ContentH - ViewH);
            int y = HeaderH + Theme.S(2) + (track - thumb) * _scroll / max;
            return new Rectangle(Width - BarW, y, BarW, thumb);
        }

        // Clique: só a linha; Ctrl: soma ou tira; Shift: da âncora até ela.
        void Pick(int row, bool ctrl, bool shift)
        {
            if (row < 0 || !Selectable) return;
            if (shift && _anchor >= 0)
            {
                if (!ctrl) _sel.Clear();
                for (int i = Math.Min(_anchor, row); i <= Math.Max(_anchor, row); i++) _sel.Add(i);
            }
            else if (ctrl)
            {
                if (!_sel.Remove(row)) _sel.Add(row);
                _anchor = row;
            }
            else
            {
                _sel.Clear();
                _sel.Add(row);
                _anchor = row;
            }
            _focus = row;
            EnsureVisible(row);
            Invalidate();
            Raise();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;
            if (Scrolls && e.X >= Width - BarW && e.Y >= HeaderH)
            {
                Rectangle t = Thumb();
                if (t.Contains(e.Location)) _thumbGrab = e.Y - t.Y;
                else
                {
                    _scroll += e.Y < t.Y ? -ViewH : ViewH;
                    ClampScroll();
                    Invalidate();
                }
                return;
            }
            Pick(RowAt(e.Y), (ModifierKeys & Keys.Control) != 0, (ModifierKeys & Keys.Shift) != 0);
        }

        void UpdateTip(int row)
        {
            if (RowTip == null || row == _tipRow) return;
            _tipRow = row;
            if (_tip == null) _tip = new ToolTip { AutoPopDelay = 30000, InitialDelay = 400, ReshowDelay = 100 };
            string text = row >= 0 ? RowTip(row) : null;
            _tip.SetToolTip(this, text ?? "");
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            UpdateTip(-1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _tip != null) _tip.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_thumbGrab < 0)
            {
                UpdateTip(Scrolls && e.X >= Width - BarW ? -1 : RowAt(e.Y));
                return;
            }
            int track = ViewH - Theme.S(4), thumb = Thumb().Height;
            int pos = e.Y - _thumbGrab - HeaderH - Theme.S(2);
            _scroll = track - thumb <= 0 ? 0 : (int)((long)pos * (ContentH - ViewH) / (track - thumb));
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _thumbGrab = -1;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scroll -= e.Delta / 120 * 3 * RowH;
            ClampScroll();
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_rows.Count == 0) return;
            if (e.KeyCode == Keys.A && e.Control) { SelectAll(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Space && _focus >= 0) { Pick(_focus, true, false); e.Handled = true; return; }
            int page = Math.Max(1, ViewH / RowH - 1), to = _focus;
            switch (e.KeyCode)
            {
                case Keys.Up: to = _focus - 1; break;
                case Keys.Down: to = _focus + 1; break;
                case Keys.Home: to = 0; break;
                case Keys.End: to = _rows.Count - 1; break;
                case Keys.PageUp: to = _focus - page; break;
                case Keys.PageDown: to = _focus + page; break;
                default: return;
            }
            to = Math.Max(0, Math.Min(_rows.Count - 1, to));
            if (e.Control) { _focus = to; EnsureVisible(to); Invalidate(); }
            else Pick(to, false, e.Shift);
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // As bordas de cada coluna, da esquerda para a direita.
        int[] Edges(int width)
        {
            int pad = Theme.S(4), fixedW = 0;
            foreach (GridColumn c in _cols) fixedW += Theme.S(c.Width);
            int fill = Math.Max(Theme.S(60), width - 2 * pad - fixedW);
            var x = new int[_cols.Count + 1];
            x[0] = pad;
            for (int i = 0; i < _cols.Count; i++) x[i + 1] = x[i] + (_cols[i].Width == 0 ? fill : Theme.S(_cols[i].Width));
            return x;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            g.Clear(BackColor);
            int usable = Width - (Scrolls ? BarW : 0);
            int[] x = Edges(usable);
            int cellPad = Theme.S(8), hh = HeaderH;

            // cabeçalho
            Color head = p.Dark ? Theme.Mix(p.Input, p.Card, 0.7f) : Theme.Mix(p.Input, p.Bg, 0.7f);
            using (var b = new SolidBrush(head)) g.FillRectangle(b, 0, 0, Width, hh);
            Font hf = Theme.Semi(9f);
            int lineH = Theme.S(24);
            bool grouped = Grouped;
            for (int i = 0; i < _cols.Count; )
            {
                GridColumn c = _cols[i];
                int j = i;
                while (grouped && c.Group != null && j + 1 < _cols.Count && _cols[j + 1].Group == c.Group) j++;
                if (grouped && c.Group != null)
                {
                    var gr = new Rectangle(x[i] + cellPad, Theme.S(2), x[j + 1] - x[i] - 2 * cellPad, lineH - Theme.S(2));
                    Theme.Text(g, c.Group, hf, p.Text, gr, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    using (var pen = new Pen(p.Border)) g.DrawLine(pen, gr.X, lineH, gr.Right, lineH);
                }
                for (int k = i; k <= j; k++)
                {
                    GridColumn col = _cols[k];
                    bool alone = !grouped || col.Group == null;
                    var r = new Rectangle(x[k] + cellPad, alone ? 0 : lineH, x[k + 1] - x[k] - 2 * cellPad, alone ? hh : hh - lineH);
                    Theme.Text(g, col.Title, hf, alone ? p.Text : p.Text2, r,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (col.Right ? TextFormatFlags.Right : 0));
                }
                i = j + 1;
            }
            using (var pen = new Pen(p.Border)) g.DrawLine(pen, 0, hh - 1, Width, hh - 1);

            // linhas
            g.SetClip(new Rectangle(0, hh, Width, Math.Max(0, Height - hh)));
            if (_rows.Count == 0 && !string.IsNullOrEmpty(EmptyText))
                Theme.Text(g, EmptyText, Theme.F(9.5f), p.Text3, new Rectangle(0, hh, Width, Math.Max(0, Height - hh)),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            int first = _scroll / RowH, rh = RowH;
            Font f = Theme.F(9.5f);
            for (int r = first; r < _rows.Count; r++)
            {
                int y = hh + r * rh - _scroll;
                if (y >= Height) break;
                bool sel = _sel.Contains(r);
                if (sel)
                {
                    Theme.Hq(g);
                    // como as tabelas do macOS: azul com texto branco com o foco aqui; cinza sem ele
                    Theme.FillRound(g, Focused ? p.Sel : p.SelDim, new RectangleF(Theme.S(2), y + 1, usable - Theme.S(4), rh - 2), Theme.Sf(5));
                }
                if (r == _focus && Focused && !sel)
                {
                    Theme.Hq(g);
                    Theme.DrawRound(g, Theme.Alpha(p.Blue, 170), new RectangleF(Theme.S(2) + 0.5f, y + 1.5f, usable - Theme.S(4) - 1, rh - 3), Theme.Sf(4), 1f);
                }
                string[] cells = _rows[r];
                for (int k = 0; k < _cols.Count && k < cells.Length; k++)
                {
                    GridColumn col = _cols[k];
                    var cr = new Rectangle(x[k] + cellPad, y, x[k + 1] - x[k] - 2 * cellPad, rh);
                    TextFormatFlags fl = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        (col.Path ? TextFormatFlags.PathEllipsis : TextFormatFlags.EndEllipsis) | (col.Right ? TextFormatFlags.Right : 0);
                    string role = CellRole != null ? CellRole(r, k) : null;
                    Theme.Text(g, cells[k] ?? "", f, sel && Focused ? Color.White : role != null ? Theme.LabelColor(role) : col.Main || sel ? p.Text : p.Text2, cr, fl);
                }
            }
            g.ResetClip();

            if (Scrolls)
            {
                Theme.Hq(g);
                Rectangle t = Thumb();
                Theme.FillRound(g, Theme.Mix(p.Border, p.Text3, _thumbGrab >= 0 ? 0.8f : 0.4f),
                    new RectangleF(t.X + Theme.S(3), t.Y, Theme.S(6), t.Height), Theme.Sf(3));
            }
            using (var pen = new Pen(Focused ? Theme.Mix(p.Border, p.Blue, 0.6f) : p.Border))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        // Para o condutor de teste: as linhas como aparecem.
        internal string Describe()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _rows.Count; i++)
                sb.Append(_sel.Contains(i) ? "* " : "  ").Append(string.Join(" | ", _rows[i])).Append('\n');
            return sb.ToString().TrimEnd('\n');
        }
    }

    // Caixa de texto que não pede a fonte padrão do Windows Forms ao nascer: pedir faz o GDI+ carregar todas as fontes
    // instaladas (ver Theme). A fonte vem no construtor, antes de qualquer outra propriedade.
    public class PTextBox : TextBox
    {
        public PTextBox() { }
        public PTextBox(Font font) { Font = font; }

        // o padrão da TextBox calcula a altura pela fonte, que ainda não chegou
        protected override Size DefaultSize { get { return new Size(100, 20); } }
    }

    // Atalhos para criar rótulos e botões.
    public static class UI
    {
        public static Label L(string text, float size, string role, bool semi)
        {
            var l = new Label
            {
                Text = text,
                AutoSize = false,
                Font = semi ? Theme.Semi(size) : Theme.F(size),
                Tag = role,
                ForeColor = Theme.LabelColor(role),
                UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft
            };
            l.Height = TextRenderer.MeasureText("Ag", l.Font).Height + Theme.S(4);
            return l;
        }

        // Rótulo de várias linhas com altura calculada para a largura dada.
        public static Label Para(string text, float size, string role, int width)
        {
            var l = L(text, size, role, false);
            l.TextAlign = ContentAlignment.TopLeft;
            l.Height = TextRenderer.MeasureText(text, l.Font, new Size(width, 2000), TextFormatFlags.WordBreak).Height + Theme.S(4);
            return l;
        }

        public static PButton Btn(string text, BtnKind kind, string glyph, EventHandler click)
        {
            var b = new PButton(text, kind, glyph);
            if (click != null) b.Click += click;
            return b;
        }

        public static void Spacer(Control parent, int h)
        {
            parent.Controls.Add(new Panel { Height = h });
        }
    }

    // Menus (ContextMenuStrip) no tema.
    public class MenuRenderer : ToolStripRenderer
    {
        // o menu do macOS fica um tom acima da janela no tema escuro; no claro, branco
        static Color MenuBack { get { return Theme.P.Dark ? Theme.Mix(Theme.P.Card, Color.White, 0.10f) : Theme.P.Card; } }

        protected override void Initialize(ToolStrip toolStrip)
        {
            base.Initialize(toolStrip);
            toolStrip.Padding = new Padding(0, Theme.S(5), 0, Theme.S(5));
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(MenuBack)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Theme.P.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            // como no macOS: o item sob o mouse em azul, com texto branco
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Theme.Hq(e.Graphics);
            Theme.FillRound(e.Graphics, Theme.P.Sel, new RectangleF(Theme.S(5), 0, e.Item.Width - Theme.S(10), e.Item.Height), Theme.Sf(5));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var mi = e.Item as ToolStripMenuItem;
            Color c = mi != null && mi.Checked ? Theme.P.Blue : Theme.P.Text;
            if (!e.Item.Enabled) c = Theme.P.Text3;
            else if (e.Item.Selected) c = Color.White;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(Theme.S(12), 0, e.Item.Width - Theme.S(16), e.Item.Height), c,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(Theme.P.Border)) e.Graphics.DrawLine(pen, Theme.S(14), e.Item.Height / 2, e.Item.Width - Theme.S(14), e.Item.Height / 2);
        }
    }
}
