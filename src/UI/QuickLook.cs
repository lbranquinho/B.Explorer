using B.Explorer.Core;
using B.Explorer.Shell;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace B.Explorer.UI
{
    // A espiada (Espaço na lista): uma janela ao lado que mostra o item em foco do painel ativo sem abrir programa
    // nenhum: o texto de um arquivo de texto, a imagem que o Windows faz de fotos, vídeos, PDFs e documentos, ou o ícone.
    // Segue a seleção enquanto está aberta (as setas continuam na lista: a janela aparece sem tomar o foco). Espaço ou
    // Esc fecha. Ler e montar a imagem acontece fora da thread da interface; cada pedido novo descarta o anterior.
    sealed class QuickLook : Form
    {
        static QuickLook _open;

        readonly MainForm _main;
        readonly Label _name, _info;
        readonly Picture _picture;
        readonly TextBox _text;
        readonly Timer _soon;
        int _gen;
        string _shown;   // o caminho (e a data) do que está na tela: a mesma coisa não é lida de novo

        public static bool IsOpen { get { return _open != null && !_open.IsDisposed; } }

#if DEV
        // Para o condutor de teste: o que a janela mostra agora ("texto", "imagem", "ícone", "nada", "lendo") e ela.
        internal static string Showing { get { return IsOpen ? _open._state : null; } }
        internal static Form Window { get { return IsOpen ? _open : null; } }
#endif
        string _state = "lendo";

        public static void Toggle(MainForm main)
        {
            if (IsOpen) { _open.Close(); return; }
            _open = new QuickLook(main);
            _open.Show(main);
            _open.Refresh(true);
        }

        public static void CloseIfOpen()
        {
            if (IsOpen) _open.Close();
        }

        // O painel mudou de seleção ou ficou ativo: a janela acompanha, se estiver aberta e o painel for o ativo.
        public static void Follow(Pane p)
        {
            if (!IsOpen || p == null || _open._main.Active != p) return;
            _open._soon.Stop();
            _open._soon.Start();   // as setas repetindo não leem um arquivo por linha
        }

        QuickLook(MainForm main)
        {
            _main = main;
            Text = "Espiar";
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            MinimizeBox = false;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            Rectangle m = main.Bounds;
            Size = new Size(Math.Max(Theme.S(420), m.Width * 45 / 100), Math.Max(Theme.S(320), m.Height * 70 / 100));
            Location = new Point(m.Right - Width - Theme.S(24), m.Top + (m.Height - Height) / 2);
            Rectangle screen = Screen.FromControl(main).WorkingArea;
            Location = new Point(Math.Max(screen.Left, Math.Min(Left, screen.Right - Width)), Math.Max(screen.Top, Math.Min(Top, screen.Bottom - Height)));
            BackColor = Theme.P.Card;

            _name = new Label { Dock = DockStyle.Top, AutoEllipsis = true, Font = Theme.Semi(11f), ForeColor = Theme.P.Text,
                Height = Theme.S(28), Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), 0) };
            _info = new Label { Dock = DockStyle.Top, AutoEllipsis = true, Font = Theme.F(9f), ForeColor = Theme.P.Text2,
                Height = Theme.S(24), Padding = new Padding(Theme.S(12), Theme.S(2), Theme.S(12), Theme.S(6)) };
            _picture = new Picture { Dock = DockStyle.Fill, BackColor = Theme.P.Bg };
            _text = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = Theme.Mono(9.5f), BackColor = Theme.P.Bg, ForeColor = Theme.P.Text, BorderStyle = BorderStyle.None, Visible = false,
                MaxLength = 0 };
            Controls.Add(_picture);
            Controls.Add(_text);
            Controls.Add(_info);
            Controls.Add(_name);

            _soon = new Timer { Interval = 90 };
            _soon.Tick += delegate { _soon.Stop(); Refresh(false); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyWindow(this);   // a barra de título no tema do programa
        }

        // Aparece sem tirar o foco da lista.
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.Space && !_text.Focused) || e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _gen++;
            _soon.Dispose();
            _picture.SetImage(null);
            if (_open == this) _open = null;
            base.OnFormClosed(e);
        }

        // Mostra o item em foco do painel ativo (o selecionado, se for um só).
        void Refresh(bool force)
        {
            if (IsDisposed) return;
            Pane p = _main.Active;
            Item it = p == null ? null : p.PreviewItem;
            string key = it == null ? "" : it.Path + "|" + it.ModifiedUtc.Ticks + "|" + it.Size;
            if (!force && key == _shown) return;
            _shown = key;
            int gen = ++_gen;
            if (it == null)
            {
                _name.Text = PreviewRules.TextNothing;
                _info.Text = "";
                ShowPicture(null, "nada");
                return;
            }
            _name.Text = it.Name;
            _info.Text = PreviewRules.Info(it);
            _state = "lendo";
            string path = it.Path;
            if (it.IsDir || DevicePath.Is(path)) { LoadPicture(gen, it, true); return; }
            PreviewRules.Kind? kind = PreviewRules.ByName(it.Name);
            if (kind == PreviewRules.Kind.Picture) { LoadPicture(gen, it, false); return; }
            bool sniff = kind == null;
            if (sniff && it.Size > PreviewRules.SniffMaxSize) { LoadPicture(gen, it, false); return; }
            Starter.Shared.Run(delegate
            {
                string text = null;
                try { text = ReadText(path, sniff); }
                catch (Exception) { }   // sem acesso, sumiu, em uso exclusivo: fica a imagem ou o ícone
                Post(gen, delegate(bool current)
                {
                    if (!current) return;
                    if (text != null) ShowText(text);
                    else LoadPicture(gen, it, false);
                });
            });
        }

        // O começo do arquivo como texto; null se (olhando o começo) não é texto.
        static string ReadText(string path, bool sniff)
        {
            using (var f = new FileStream(PathUtil.Long(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
            {
                var buf = new byte[PreviewRules.TextHeadBytes];
                int got = 0, n;
                while (got < buf.Length && (n = f.Read(buf, got, buf.Length - got)) > 0) got += n;
                if (sniff && !PreviewRules.LooksText(buf, Math.Min(got, PreviewRules.SniffBytes))) return null;
                return PreviewRules.Decode(buf, got, f.Length > got);
            }
        }

        // A imagem do Windows (a miniatura grande; sem ela, o ícone), nas threads STA das miniaturas.
        void LoadPicture(int gen, Item it, bool iconOnly)
        {
            ShowPicture(null, "lendo");
            int px = Math.Min(Theme.S(1600), Math.Max(Theme.S(256), Math.Max(_picture.Width, _picture.Height)));
            string path = it.Path;
            Action work = delegate
            {
                Bitmap bmp = null;
                try
                {
                    if (!iconOnly) bmp = ThumbShell.Extract(path, px, false);
                    bool icon = bmp == null;
                    if (icon) bmp = ThumbShell.Extract(path, Theme.S(256), true);
                    Bitmap shown = bmp;
                    if (!Post(gen, delegate(bool current)
                    {
                        if (current) ShowPicture(shown, shown == null ? "nada" : icon ? "ícone" : "imagem");
                        else if (shown != null) shown.Dispose();   // outro item já foi pedido
                    }) && bmp != null)
                        bmp.Dispose();
                }
                catch (Exception)
                {
                    if (bmp != null) bmp.Dispose();
                }
            };
            var key = new ThumbKey(path + "|espiar", it.Size, it.ModifiedUtc.Ticks, px);
            if (!ThumbShell.Pool.TryPost(key, work)) ShowPicture(null, "nada");   // presas demais: fica só o nome
        }

        // Leva à thread da interface; a recebe true se este pedido ainda é o atual. false: não foi entregue (quem chamou
        // solta o que levava).
        bool Post(int gen, Action<bool> a)
        {
            try
            {
                if (IsDisposed) return false;
                BeginInvoke((Action)delegate { a(!IsDisposed && gen == _gen); });
                return true;
            }
            catch (InvalidOperationException) { return false; }
        }

        void ShowText(string text)
        {
            _picture.SetImage(null);
            _picture.Visible = false;
            _text.Text = text;
            _text.Visible = true;
            _text.Select(0, 0);
            _state = "texto";
        }

        void ShowPicture(Bitmap bmp, string state)
        {
            _text.Visible = false;
            _text.Text = "";
            _picture.Visible = true;
            _picture.SetImage(bmp);
            _state = state;
        }

        // A imagem inteira, centralizada, reduzida para caber (nunca ampliada mais que o dobro).
        sealed class Picture : Control
        {
            Bitmap _bmp;

            public Picture()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            public void SetImage(Bitmap bmp)
            {
                if (_bmp != null && _bmp != bmp) _bmp.Dispose();
                _bmp = bmp;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                if (_bmp == null) return;
                int pad = Theme.S(12);
                Rectangle area = new Rectangle(pad, pad, Math.Max(1, Width - 2 * pad), Math.Max(1, Height - 2 * pad));
                float scale = Math.Min(2f, Math.Min((float)area.Width / _bmp.Width, (float)area.Height / _bmp.Height));
                int w = Math.Max(1, (int)(_bmp.Width * scale)), h = Math.Max(1, (int)(_bmp.Height * scale));
                var r = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                e.Graphics.InterpolationMode = scale < 1f ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                e.Graphics.DrawImage(_bmp, r);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _bmp != null) { _bmp.Dispose(); _bmp = null; }
                base.Dispose(disposing);
            }
        }
    }
}
