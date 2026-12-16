using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace B.Explorer.UI
{
    // Tamanho das pastas do painel: mede as pastas da pasta aberta fora da interface, várias ao mesmo tempo num disco
    // local, e põe cada resultado na coluna Tamanho assim que sai (a ordem por tamanho se refaz). Os tamanhos valem
    // enquanto o painel fica na mesma pasta, também numa recarga.
    public sealed partial class Pane
    {
        Dictionary<string, long> _dirSizes;   // nome da pasta → bytes, da pasta aberta
        CancellationTokenSource _measureCts;
        internal event Action SizesUpdated;   // um resultado entrou ou a medição acabou (na thread da interface)
        internal bool MeasuringSizes { get { return _measureCts != null; } }
        internal int MeasureLeft { get; private set; }

        Dictionary<string, long> SizesSnapshot()
        {
            return _dirSizes == null || _dirSizes.Count == 0 ? null : new Dictionary<string, long>(_dirSizes, StringComparer.OrdinalIgnoreCase);
        }

        // Saiu da pasta (ou fechou): a medição em andamento para e os tamanhos medidos não valem mais.
        void ForgetSizes()
        {
            if (_measureCts != null) _measureCts.Cancel();
            _measureCts = null;
            _dirSizes = null;
            MeasureLeft = 0;
        }

        // Mede as pastas da pasta aberta. Uma segunda chamada no meio da medição não começa outra.
        internal void MeasureFolders()
        {
            if (IsDisposed || _measureCts != null) return;
            string path = _path;
            if (path.Length == 0 || InSearch) { Say(FolderSize.TextNoFolders); return; }
            var dirs = new List<Item>();
            foreach (Item it in _list.Model.AllItems())
                if (it != null && it.IsDir && (it.Flags & ItemFlags.DirLink) == 0) dirs.Add(it);
            if (dirs.Count == 0) { Say(FolderSize.TextNoFolders); return; }
            var cts = new CancellationTokenSource();
            _measureCts = cts;
            if (_dirSizes == null) _dirSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            MeasureLeft = dirs.Count;
            Say(FolderSize.TextMeasuring);
            ILocation loc = DeviceRules.LocationOf(path);
            CancellationToken ct = cts.Token;
            int workers = Math.Min(dirs.Count, loc is FsLocation ? Tuning.SearchThreads : 1);
            int next = -1, running = workers, skipped = 0;
            long total = 0;
            Stopwatch sw = Stopwatch.StartNew();
            for (int w = 0; w < workers; w++)
            {
                Starter.Shared.Run(delegate
                {
                    try
                    {
                        int i;
                        while ((i = Interlocked.Increment(ref next)) < dirs.Count && !ct.IsCancellationRequested)
                        {
                            Item d = dirs[i];
                            FolderSize.Result r;
                            try { r = FolderSize.Measure(loc, PathUtil.Combine(path, d.Name), ct); }
                            catch (OperationCanceledException) { return; }
                            catch (Exception) { r = null; }   // a pasta sumiu ou nega a listagem: fica sem tamanho
                            if (r == null) Interlocked.Increment(ref skipped);
                            else
                            {
                                Interlocked.Add(ref total, r.Bytes);
                                Interlocked.Add(ref skipped, r.Skipped);
                            }
                            FolderSize.Result got = r;
                            string name = d.Name;
                            MeasureUi(cts, delegate { SizeArrived(name, got); });
                        }
                    }
                    finally
                    {
                        if (Interlocked.Decrement(ref running) == 0)
                            MeasureUi(cts, delegate
                            {
                                _measureCts = null;
                                MeasureLeft = 0;
                                Say(FolderSize.TextDone(dirs.Count, Interlocked.Read(ref total), skipped, sw.ElapsedMilliseconds));
                                Action h = SizesUpdated;
                                if (h != null) h();
                            });
                    }
                });
            }
        }

        void MeasureUi(CancellationTokenSource cts, Action a)
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed || _measureCts != cts || cts.IsCancellationRequested) return;
                    a();
                });
            }
            catch (InvalidOperationException) { }   // a janela fechou
        }

        void SizeArrived(string name, FolderSize.Result r)
        {
            MeasureLeft = Math.Max(0, MeasureLeft - 1);
            if (r == null) return;
            _dirSizes[name] = r.Bytes;
            // o item da lista agora (uma recarga pode ter trocado os objetos)
            ListModel m = _list.Model;
            int at = m.IndexOf(name);
            Item it = at >= 0 ? m[at] : null;
            if (it == null || !it.IsDir)
            {
                foreach (Item x in m.AllItems())
                    if (x != null && x.IsDir && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) { it = x; break; }
            }
            if (it != null && it.IsDir)
            {
                it.Size = r.Bytes;
                it.Flags |= ItemFlags.Measured;
                if (m.Key == SortKey.Size && !m.KeepOrder) ResortKeepingFocus();
                else _list.Invalidate();
            }
            Action h = SizesUpdated;
            if (h != null) h();
        }

        // Muitos resultados seguidos: uma reordenação por vez, na próxima volta da interface.
        bool _resortSoon;
        void ResortKeepingFocus()
        {
            if (_resortSoon) return;
            _resortSoon = true;
            BeginInvoke((Action)delegate
            {
                _resortSoon = false;
                if (IsDisposed) return;
                _list.SizesChanged();
            });
        }
    }
}
