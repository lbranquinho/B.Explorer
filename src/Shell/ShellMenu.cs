using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace B.Explorer.Shell
{
    // O menu de botão direito do próprio Windows (com Abrir com, Enviar para, Propriedades e as extensões instaladas),
    // montado pelo shell e mostrado sobre a janela do programa. Cada menu roda numa thread STA própria (montar, mostrar e
    // executar o comando): uma extensão lenta ou travada prende só essa thread, nunca a janela. Se o Windows não mostrar
    // o menu dentro do prazo (Tuning.MenuWaitMs), o pedido é abandonado e quem pediu recebe "não apareceu" para mostrar o
    // menu próprio; o menu atrasado então não aparece mais. Nunca lança exceção.
    // Sem o prefixo \\?\: o shell não aceita a forma longa; um caminho que ele não reconhece não ganha menu.
    public static class ShellMenu
    {
        // Recebe o verbo canônico do comando escolhido e as teclas apertadas na hora; true = o programa cuidou dele e o
        // Windows não é chamado. Chamado na thread da interface.
        public delegate bool VerbRoute(string verb, Keys modifiers);

        // Na thread da interface, uma vez por pedido. shown: o menu do Windows apareceu (escolhendo algo ou não); error: o
        // texto para a barra de estado quando o comando escolhido falhou no Windows, ou null.
        public delegate void MenuDone(bool shown, string error);

        const uint CMF_NORMAL = 0, CMF_CANRENAME = 0x10, CMF_EXTENDEDVERBS = 0x100;
        const uint IdFirst = 1, IdLast = 0x7FFF;
        const uint TPM_RIGHTBUTTON = 0x2, TPM_RETURNCMD = 0x100;
        const uint GCS_VERBW = 4;
        const uint CMIC_MASK_UNICODE = 0x4000, CMIC_MASK_SHIFT_DOWN = 0x10000000, CMIC_MASK_PTINVOKE = 0x20000000,
            CMIC_MASK_CONTROL_DOWN = 0x40000000;
        const int SW_SHOWNORMAL = 1;
        const int E_CANCELLED = unchecked((int)0x800704C7);   // a pessoa desistiu numa janela do comando
        const int VerbChars = 260;

        static readonly Guid IID_IShellFolder = new Guid("000214E6-0000-0000-C000-000000000046");
        static readonly Guid IID_IContextMenu = new Guid("000214E4-0000-0000-C000-000000000046");

        // Menu dos itens (todos da pasta do primeiro). Na thread da interface; volta logo, o resultado vem por done.
        public static void ShowForItems(Control owner, Point screen, IList<string> paths, VerbRoute route, MenuDone done)
        {
            Start(owner, screen, new List<string>(paths), null, route, done);
        }

        // Menu do fundo de uma pasta (Novo, Colar, Propriedades da pasta...).
        public static void ShowForBackground(Control owner, Point screen, string dir, VerbRoute route, MenuDone done)
        {
            Start(owner, screen, null, dir, route, done);
        }

        // true: um pedido ainda espera o Windows montar o menu (um segundo clique não começa outro).
        public static bool Building { get { return _building > 0; } }
        static int _building;

        const int Waiting = 0, Tracking = 1, Over = 2;

        // Um pedido de menu. State vai de Waiting a Tracking (a thread do menu chegou a mostrar) ou a Over (terminou sem
        // mostrar, ou o prazo venceu): quem troca primeiro decide, e done é chamado uma vez só.
        sealed class Request
        {
            public Control Owner;
            public IntPtr Hwnd, Top;
            public Point Screen;
            public IList<string> Paths;
            public string Dir, Choose;
            public bool Extended;
            public VerbRoute Route;
            public MenuDone Done;
            public int State;
            public int Reported;
            public Loop Loop;
        }

        static Loop _loop;   // só a thread da interface troca

        // A thread STA dos menus, com laço de mensagens que nunca para: o shell entrega a janelas e threads dele (como a
        // de Propriedades) objetos que moram neste apartamento, e eles morrem se a thread acabar. Uma travada (Stuck) ou
        // ocupada com um comando lento (Busy) não recebe mais pedidos: o próximo abre outra.
        sealed class Loop
        {
            readonly object _gate = new object();
            readonly Queue<Request> _queue = new Queue<Request>();
            Control _sink;   // null até a thread subir
            bool _draining;
            public volatile bool Stuck;

            public volatile bool Busy;   // executando o comando escolhido (que pode demorar)

            public Loop()
            {
                var t = new Thread(Main);
                t.SetApartmentState(ApartmentState.STA);
                t.IsBackground = true;
                t.Name = "pg-menu";
                Starter.Serial.Run(delegate { t.Start(); });
            }

            void Main()
            {
                try
                {
                    var sink = new Control();
                    IntPtr created = sink.Handle;
                    lock (_gate) _sink = sink;
                    Drain();
                    Application.Run();
                }
                catch (Exception ex) { Stuck = true; Log.Error("Menu do Windows", ex); }
            }

            public void Post(Request r)
            {
                Control sink;
                lock (_gate)
                {
                    _queue.Enqueue(r);
                    sink = _sink;
                }
                if (sink != null) sink.BeginInvoke((Action)Drain);
            }

            // Um pedido de cada vez; dentro do laço do menu aberto um aviso novo não abre outro menu por cima.
            void Drain()
            {
                lock (_gate)
                {
                    if (_draining) return;
                    _draining = true;
                }
                try
                {
                    while (true)
                    {
                        Request r;
                        lock (_gate)
                        {
                            if (_queue.Count == 0) { _draining = false; return; }
                            r = _queue.Dequeue();
                        }
                        Run(r);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Menu do Windows", ex);
                    lock (_gate) _draining = false;
                }
            }
        }

        static void Start(Control owner, Point screen, IList<string> paths, string dir, VerbRoute route, MenuDone done)
        {
            var r = new Request { Owner = owner, Screen = screen, Paths = paths, Dir = dir, Route = route, Done = done };
            try
            {
                r.Hwnd = owner.Handle;
                Control top = owner.TopLevelControl;
                r.Top = top != null ? top.Handle : IntPtr.Zero;
                r.Extended = (Control.ModifierKeys & Keys.Shift) != 0;
#if DEV
                r.Choose = ChooseVerb;
#endif
                Interlocked.Increment(ref _building);
                var deadline = new System.Windows.Forms.Timer { Interval = Tuning.MenuWaitMs };
                deadline.Tick += delegate
                {
                    deadline.Dispose();
                    if (Interlocked.CompareExchange(ref r.State, Over, Waiting) != Waiting) return;
                    Interlocked.Decrement(ref _building);
                    r.Loop.Stuck = true;   // o próximo menu vai para uma thread nova
                    Log.Error("Menu do Windows", new TimeoutException("O Windows não montou o menu em " + Tuning.MenuWaitMs + " ms"));
                    Report(r, false, null);
                };
                deadline.Start();
                Loop loop = _loop;
                if (loop == null || loop.Stuck || loop.Busy) _loop = loop = new Loop();
                r.Loop = loop;
                loop.Post(r);
            }
            catch (Exception ex)
            {
                Log.Error("Menu do Windows", ex);
                if (Interlocked.CompareExchange(ref r.State, Over, Waiting) == Waiting) Interlocked.Decrement(ref _building);
                Report(r, false, null);
            }
        }

        // Na thread do menu.
        static void Run(Request r)
        {
            Built b = null;
            bool shown = false, mine = false;   // mine: este pedido chegou a Tracking e o resultado é desta thread
            string error = null;
            try
            {
#if DEV
                if (DelayMs > 0) Thread.Sleep(DelayMs);   // uma extensão lenta, para o condutor de teste
#endif
                b = r.Paths != null ? ForItems(r.Hwnd, r.Paths, r.Extended) : ForBackground(r.Hwnd, r.Dir, r.Extended);
                if (b == null)
                {
                    string what = r.Paths != null ? (r.Paths.Count > 0 ? r.Paths[0] : "(nada)") : r.Dir;
                    Log.Error("Menu do Windows", new InvalidOperationException("O Windows não montou o menu de " + what));
                }
                else if (Interlocked.CompareExchange(ref r.State, Tracking, Waiting) == Waiting)
                {
                    mine = true;
                    Interlocked.Decrement(ref _building);
                    error = Track(r, b);
                    shown = true;
                }
                else return;   // o prazo venceu e o menu próprio já apareceu: este não aparece mais
            }
            catch (Exception ex)
            {
                Log.Error("Menu do Windows", ex);
                if (b != null && b.Shown) { shown = true; error = CommandRules.TextMenuFailed; }
            }
            finally
            {
                if (b != null) b.Dispose();
            }
            if (!mine)
            {
                if (Interlocked.CompareExchange(ref r.State, Over, Waiting) != Waiting) return;   // o prazo já respondeu
                Interlocked.Decrement(ref _building);
            }
            Post(r, shown, error);
        }

        // Leva o resultado à thread da interface. Janela fechando: ninguém mais espera.
        static void Post(Request r, bool shown, string error)
        {
            try
            {
                if (r.Owner.IsDisposed) return;
                r.Owner.BeginInvoke((Action)delegate { Report(r, shown, error); });
            }
            catch (InvalidOperationException) { }   // também ObjectDisposedException
        }

        // Na thread da interface.
        static void Report(Request r, bool shown, string error)
        {
            if (Interlocked.Exchange(ref r.Reported, 1) != 0 || r.Done == null) return;
            try { r.Done(shown, error); }
            catch (Exception ex) { Log.Error("Menu do Windows", ex); }
        }

        // O primeiro menu de um processo espera o Windows carregar as extensões instaladas (perto de 1 s numa máquina com
        // muitas); os seguintes saem em menos de 0,1 s. Isto monta e descarta um menu do item, sem dono e sem mostrar, para
        // essa carga acontecer antes do primeiro clique. Numa thread STA própria, nunca na da interface. Não lança.
        public static void Warm(string path)
        {
            Built b = null;
            try { b = ForItems(IntPtr.Zero, new[] { path }, false); }
            catch (Exception) { }   // é só um adiantamento: o menu de verdade diz o que houver
            finally
            {
                if (b != null) b.Dispose();
            }
        }

#if DEV
        // Para o condutor de teste: monta o menu pelo mesmo caminho do botão direito (até QueryContextMenu), sem mostrar.
        // count: itens de primeiro nível (sem separadores); verbs: os verbos canônicos que deu para ler, na ordem.
        public static bool Probe(Control owner, IList<string> paths, string dir, out int count, out List<string> verbs)
        {
            count = 0;
            verbs = new List<string>();
            Built b = null;
            try
            {
                IntPtr hwnd = owner.Handle;
                b = paths != null && paths.Count > 0 ? ForItems(hwnd, paths, ShiftDown()) : ForBackground(hwnd, dir, ShiftDown());
                if (b == null) return false;
                count = Walk(b, b.HMenu, verbs);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Menu do Windows", ex);
                return false;
            }
            finally
            {
                if (b != null) b.Dispose();
            }
        }

        // Devolve quantos itens (sem separadores) o menu tem neste nível; os verbos vêm também dos submenus já montados.
        static int Walk(Built b, IntPtr menu, List<string> verbs)
        {
            int n = GetMenuItemCount(menu), shown = 0;
            for (int i = 0; i < n; i++)
            {
                var mii = new MENUITEMINFOW { fMask = MIIM_FTYPE | MIIM_ID | MIIM_SUBMENU };
                mii.cbSize = (uint)Marshal.SizeOf(mii);
                if (!GetMenuItemInfoW(menu, (uint)i, true, ref mii)) continue;
                if ((mii.fType & MFT_SEPARATOR) != 0) continue;
                shown++;
                if (mii.wID >= IdFirst && mii.wID <= IdLast)
                {
                    string verb = Verb(b.Menu, mii.wID - IdFirst);
                    if (verb != null && !verbs.Contains(verb)) verbs.Add(verb);
                }
                if (mii.hSubMenu != IntPtr.Zero) Walk(b, mii.hSubMenu, verbs);
            }
            return shown;
        }

        // Para o condutor de teste: a thread do menu espera isto antes de montar, como diante de uma extensão lenta.
        public static int DelayMs;

        // Para o condutor de teste: o próximo menu não aparece; o comando com este verbo é escolhido como se fosse clicado.
        public static string ChooseVerb;

        static uint FindVerb(Built b, IntPtr menu, string verb)
        {
            int n = GetMenuItemCount(menu);
            for (int i = 0; i < n; i++)
            {
                var mii = new MENUITEMINFOW { fMask = MIIM_FTYPE | MIIM_ID | MIIM_SUBMENU };
                mii.cbSize = (uint)Marshal.SizeOf(mii);
                if (!GetMenuItemInfoW(menu, (uint)i, true, ref mii) || (mii.fType & MFT_SEPARATOR) != 0) continue;
                if (mii.wID >= IdFirst && mii.wID <= IdLast &&
                    string.Equals(Verb(b.Menu, mii.wID - IdFirst), verb, StringComparison.OrdinalIgnoreCase)) return mii.wID;
                if (mii.hSubMenu != IntPtr.Zero)
                {
                    // como ao abrir o submenu: o shell o preenche agora (Novo, Enviar para)
                    var cm2 = b.Menu as IContextMenu2;
                    if (cm2 != null)
                        try { cm2.HandleMenuMsg(WM_INITMENUPOPUP, mii.hSubMenu, new IntPtr(i)); }
                        catch (Exception) { }
                    uint id = FindVerb(b, mii.hSubMenu, verb);
                    if (id != 0) return id;
                }
            }
            return 0;
        }

        const uint MIIM_ID = 0x2, MIIM_SUBMENU = 0x4, MIIM_FTYPE = 0x100, MFT_SEPARATOR = 0x800;

        [StructLayout(LayoutKind.Sequential)]
        struct MENUITEMINFOW
        {
            public uint cbSize, fMask, fType, fState, wID;
            public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked;
            public UIntPtr dwItemData;
            public IntPtr dwTypeData;
            public uint cch;
            public IntPtr hbmpItem;
        }

        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] static extern bool GetMenuItemInfoW(IntPtr menu, uint item, bool byPosition, ref MENUITEMINFOW mii);
#endif

        static bool ShiftDown() { return (Control.ModifierKeys & Keys.Shift) != 0; }

        // As teclas apertadas agora, lidas do teclado (não da fila de uma thread): vale em qualquer thread.
        static Keys AsyncModifiers()
        {
            Keys k = Keys.None;
            if (GetAsyncKeyState(0x10) < 0) k |= Keys.Shift;
            if (GetAsyncKeyState(0x11) < 0) k |= Keys.Control;
            if (GetAsyncKeyState(0x12) < 0) k |= Keys.Alt;
            return k;
        }

        // ------------------------------------------------------------ montar

        // O que foi pedido ao shell para um menu; Dispose devolve tudo.
        sealed class Built : IDisposable
        {
            public readonly List<IntPtr> Pidls = new List<IntPtr>();
            public object Folder;     // IShellFolder
            public object Menu;       // IContextMenu
            public IntPtr HMenu;
            public string Dir;        // pasta de trabalho do comando; null para unidades
            public bool Shown;

            public void Dispose()
            {
                if (HMenu != IntPtr.Zero) { DestroyMenu(HMenu); HMenu = IntPtr.Zero; }
                if (Menu != null) { Marshal.ReleaseComObject(Menu); Menu = null; }
                if (Folder != null) { Marshal.ReleaseComObject(Folder); Folder = null; }
                foreach (IntPtr p in Pidls) Marshal.FreeCoTaskMem(p);
                Pidls.Clear();
            }
        }

        // null: o shell não montou o menu (caminho que ele não reconhece, longo demais ou que sumiu).
        static Built ForItems(IntPtr hwnd, IList<string> paths, bool extended)
        {
            List<string> list = CommandRules.MenuItems(paths);
            if (list.Count == 0) return null;
            var b = new Built();
            bool ok = false;
            try
            {
                foreach (string p in list)
                {
                    IntPtr pidl = Parse(p);
                    if (pidl == IntPtr.Zero) return null;
                    b.Pidls.Add(pidl);
                }
                Guid iidFolder = IID_IShellFolder;
                IntPtr folder, last;
                if (SHBindToParent(b.Pidls[0], ref iidFolder, out folder, out last) != 0 || folder == IntPtr.Zero) return null;
                b.Folder = Take(folder);
                var children = new IntPtr[b.Pidls.Count];
                for (int i = 0; i < children.Length; i++) children[i] = ILFindLastID(b.Pidls[i]);
                Guid iidMenu = IID_IContextMenu;
                IntPtr menu;
                int hr = ((IShellFolder)b.Folder).GetUIObjectOf(hwnd, (uint)children.Length, children, ref iidMenu, IntPtr.Zero, out menu);
                if (hr != 0 || menu == IntPtr.Zero) return null;
                b.Menu = Take(menu);
                string parent = PathUtil.Parent(list[0]);
                b.Dir = parent.Length == 0 ? null : parent;
                if (!Query(b, CMF_NORMAL | CMF_CANRENAME | (extended ? CMF_EXTENDEDVERBS : 0))) return null;
                ok = true;
                return b;
            }
            finally
            {
                if (!ok) b.Dispose();
            }
        }

        static Built ForBackground(IntPtr hwnd, string dir, bool extended)
        {
            if (string.IsNullOrEmpty(dir)) return null;   // "Este Computador" não tem menu de fundo
            var b = new Built();
            bool ok = false;
            try
            {
                IntPtr pidl = Parse(dir);
                if (pidl == IntPtr.Zero) return null;
                b.Pidls.Add(pidl);
                Guid iidFolder = IID_IShellFolder;
                IntPtr folder;
                if (SHBindToObject(IntPtr.Zero, pidl, IntPtr.Zero, ref iidFolder, out folder) != 0 || folder == IntPtr.Zero) return null;
                b.Folder = Take(folder);
                Guid iidMenu = IID_IContextMenu;
                IntPtr menu;
                if (((IShellFolder)b.Folder).CreateViewObject(hwnd, ref iidMenu, out menu) != 0 || menu == IntPtr.Zero) return null;
                b.Menu = Take(menu);
                b.Dir = dir;
                if (!Query(b, CMF_NORMAL | (extended ? CMF_EXTENDEDVERBS : 0))) return null;
                ok = true;
                return b;
            }
            finally
            {
                if (!ok) b.Dispose();
            }
        }

        static IntPtr Parse(string path)
        {
            if (string.IsNullOrEmpty(path) || CommandRules.TooLongToOpen(path)) return IntPtr.Zero;
            IntPtr pidl;
            uint attrs;
            // só monta o caminho em item do shell: não abre o arquivo nem traz da nuvem o que está só lá
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out attrs) != 0) return IntPtr.Zero;
            return pidl;
        }

        static bool Query(Built b, uint flags)
        {
            b.HMenu = CreatePopupMenu();
            if (b.HMenu == IntPtr.Zero) return false;
            return ((IContextMenu)b.Menu).QueryContextMenu(b.HMenu, 0, IdFirst, IdLast, flags) >= 0;
        }

        // A referência do ponteiro passa para o objeto do .NET.
        static object Take(IntPtr unknown)
        {
            try { return Marshal.GetObjectForIUnknown(unknown); }
            finally { Marshal.Release(unknown); }
        }

        // ------------------------------------------------------------ mostrar e executar

        // Na thread do menu. Devolve o texto de erro do comando, ou null.
        static string Track(Request r, Built b)
        {
            // dono do menu: janela de topo invisível desta thread (nunca filha nem dona de janela de outra thread, que
            // ligaria as filas de entrada e travaria a janela junto); repassa ao shell o que ele precisa para montar os
            // submenus e desenhar os ícones
            var host = new MenuHost(b.Menu as IContextMenu2, b.Menu as IContextMenu3);
            try
            {
                host.CreateHandle(new CreateParams { Style = WS_POPUP, ExStyle = WS_EX_TOOLWINDOW, X = r.Screen.X, Y = r.Screen.Y });
                uint cmd;
#if DEV
                if (r.Choose != null) cmd = FindVerb(b, b.HMenu, r.Choose);
                else
#endif
                {
                    _openHost = host.Handle;
                    // o menu só recebe o teclado e fecha ao clicar fora se o dono estiver em primeiro plano
                    SetForegroundWindow(host.Handle);
                    cmd = TrackPopupMenuEx(b.HMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, r.Screen.X, r.Screen.Y, host.Handle, IntPtr.Zero);
                    _openHost = IntPtr.Zero;
                    PostMessageW(host.Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);
                    // antes do comando: o que ele abrir na janela do programa (a caixa do nome, uma confirmação) já a
                    // encontra em primeiro plano
                    GiveBack(r, host.Handle);
                }
                b.Shown = true;
                if (cmd < IdFirst || cmd > IdLast) return null;   // fechado sem escolher
                uint offset = cmd - IdFirst;
                string verb = Verb(b.Menu, offset);
                Keys mods = AsyncModifiers();
                r.Loop.Busy = true;
                try
                {
                    if (verb != null && r.Route != null && Routed(r, verb, mods)) return null;
                    return Invoke(r, b, offset, mods);
                }
                finally { r.Loop.Busy = false; }
            }
            finally
            {
                _openHost = IntPtr.Zero;
                GiveBack(r, host.Handle);
                host.DestroyHandle();
            }
        }

        // Se a janela em primeiro plano ainda é a do menu, ele volta para a do programa (sem isso, ao fechar a do menu o
        // Windows escolhe outra, às vezes de outro programa); uma janela aberta pelo comando fica na frente.
        static void GiveBack(Request r, IntPtr host)
        {
            if (r.Top != IntPtr.Zero && GetForegroundWindow() == host) SetForegroundWindow(r.Top);
        }

        // O verbo vai aos comandos do programa, na thread da interface. Janela fechando: nada é executado.
        static bool Routed(Request r, string verb, Keys mods)
        {
            try
            {
                if (r.Owner.IsDisposed) return true;
                return (bool)r.Owner.Invoke((Func<bool>)delegate { return r.Owner.IsDisposed || r.Route(verb, mods); });
            }
            catch (InvalidOperationException) { return true; }
        }

        static volatile IntPtr _openHost;

#if DEV
        // Para o condutor de teste: fecha sem escolher o menu do Windows aberto agora (ele roda em outra thread, onde
        // EndMenu da thread da interface não alcança).
        public static void CloseOpen()
        {
            IntPtr h = _openHost;
            if (h != IntPtr.Zero) PostMessageW(h, WM_ENDMENU, IntPtr.Zero, IntPtr.Zero);
        }
#endif

        // O verbo canônico do comando ("open", "delete", "properties"...), ou null se o comando não tem.
        static string Verb(object menu, uint offset)
        {
            IntPtr buf = Marshal.AllocCoTaskMem(VerbChars * 2);
            try
            {
                Marshal.Copy(new byte[VerbChars * 2], 0, buf, VerbChars * 2);
                if (((IContextMenu)menu).GetCommandString(new UIntPtr(offset), GCS_VERBW, IntPtr.Zero, buf, VerbChars) != 0) return null;
                string s = Marshal.PtrToStringUni(buf);
                return string.IsNullOrEmpty(s) ? null : s;
            }
            catch (Exception) { return null; }   // extensão que não responde direito: o comando segue sem verbo
            finally { Marshal.FreeCoTaskMem(buf); }
        }

        static string Invoke(Request r, Built b, uint offset, Keys mods)
        {
            string error = null;
            var ci = new CMINVOKECOMMANDINFOEX();
            ci.cbSize = (uint)Marshal.SizeOf(typeof(CMINVOKECOMMANDINFOEX));
            ci.fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE |
                ((mods & Keys.Shift) != 0 ? CMIC_MASK_SHIFT_DOWN : 0) | ((mods & Keys.Control) != 0 ? CMIC_MASK_CONTROL_DOWN : 0);
            ci.hwnd = r.Hwnd;
            ci.lpVerb = new IntPtr(offset);
            ci.lpVerbW = new IntPtr(offset);
            ci.nShow = SW_SHOWNORMAL;
            ci.ptInvoke = new POINT { X = r.Screen.X, Y = r.Screen.Y };
            try
            {
                if (b.Dir != null)
                {
                    ci.lpDirectory = Marshal.StringToHGlobalAnsi(b.Dir);
                    ci.lpDirectoryW = Marshal.StringToHGlobalUni(b.Dir);
                }
                int hr = ((IContextMenu)b.Menu).InvokeCommand(ref ci);
                if (hr < 0 && hr != E_CANCELLED)
                {
                    Log.Error("Menu do Windows", new COMException("InvokeCommand", hr));
                    error = CommandRules.TextMenuFailed;
                }
            }
            finally
            {
                if (ci.lpDirectory != IntPtr.Zero) Marshal.FreeHGlobal(ci.lpDirectory);
                if (ci.lpDirectoryW != IntPtr.Zero) Marshal.FreeHGlobal(ci.lpDirectoryW);
            }
            return error;
        }

        // Janela invisível, de topo, da thread do menu, só enquanto o menu existe.
        sealed class MenuHost : NativeWindow
        {
            readonly IContextMenu2 _cm2;
            readonly IContextMenu3 _cm3;

            public MenuHost(IContextMenu2 cm2, IContextMenu3 cm3) { _cm2 = cm2; _cm3 = cm3; }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_ENDMENU) { EndMenu(); return; }
                if ((m.Msg == WM_INITMENUPOPUP || m.Msg == WM_DRAWITEM || m.Msg == WM_MEASUREITEM || m.Msg == WM_MENUCHAR) && Relay(ref m))
                    return;
                base.WndProc(ref m);
            }

            bool Relay(ref Message m)
            {
                try
                {
                    if (_cm3 != null)
                    {
                        IntPtr r;
                        if (_cm3.HandleMenuMsg2((uint)m.Msg, m.WParam, m.LParam, out r) < 0) return false;
                        m.Result = m.Msg == WM_MENUCHAR ? r : Handled(m.Msg);
                        return true;
                    }
                    if (_cm2 != null && m.Msg != WM_MENUCHAR)
                    {
                        if (_cm2.HandleMenuMsg((uint)m.Msg, m.WParam, m.LParam) < 0) return false;
                        m.Result = Handled(m.Msg);
                        return true;
                    }
                }
                catch (Exception ex) { Log.Error("Menu do Windows", ex); }   // extensão com defeito: o menu segue sem ela
                return false;
            }

            // WM_INITMENUPOPUP tratado devolve 0; WM_DRAWITEM e WM_MEASUREITEM devolvem TRUE.
            static IntPtr Handled(int msg) { return msg == WM_INITMENUPOPUP ? IntPtr.Zero : new IntPtr(1); }
        }

        const int WM_INITMENUPOPUP = 0x117, WM_DRAWITEM = 0x2B, WM_MEASUREITEM = 0x2C, WM_MENUCHAR = 0x120;
        const int WS_POPUP = unchecked((int)0x80000000), WS_EX_TOOLWINDOW = 0x80;
        const int WM_NULL = 0, WM_ENDMENU = 0x8000 + 0x51;   // WM_APP + 0x51: pedido de fechar o menu

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool EndMenu();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        // ------------------------------------------------------------ declarações do shell

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct CMINVOKECOMMANDINFOEX
        {
            public uint cbSize, fMask;
            public IntPtr hwnd, lpVerb, lpParameters, lpDirectory;
            public int nShow;
            public uint dwHotKey;
            public IntPtr hIcon, lpTitle, lpVerbW, lpParametersW, lpDirectoryW, lpTitleW;
            public POINT ptInvoke;
        }

        // A ordem dos métodos é a da tabela nativa.
        [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellFolder
        {
            [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eaten, out IntPtr pidl, IntPtr attrs);
            [PreserveSig] int EnumObjects(IntPtr hwnd, uint flags, out IntPtr list);
            [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
            [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint attrs);
            [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr reserved, out IntPtr ppv);
            [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr name);
            [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr pidlOut);
        }

        [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX ci);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
        }

        [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu2
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX ci);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
            [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        }

        [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu3
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX ci);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
            [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
            [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHParseDisplayName(string name, IntPtr bindCtx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);
        [DllImport("shell32.dll")]
        static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr pidlLast);
        [DllImport("shell32.dll")]
        static extern int SHBindToObject(IntPtr folder, IntPtr pidl, IntPtr bindCtx, ref Guid riid, out IntPtr ppv);
        [DllImport("shell32.dll")]
        static extern IntPtr ILFindLastID(IntPtr pidl);
        [DllImport("user32.dll")]
        static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")]
        static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")]
        static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    }
}
