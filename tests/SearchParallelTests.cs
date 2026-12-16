using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.Threading;

namespace B.Explorer.Tests
{
    public static partial class Cases
    {
        static MemLocation SpTree(int dirs, int files)
        {
            var m = new MemLocation();
            m.AddDir(@"C:\r");
            for (int d = 0; d < dirs; d++)
            {
                string dir = @"C:\r\d" + d;
                m.AddDir(dir);
                for (int f = 0; f < files; f++) m.AddFile(dir + @"\f" + f + ".txt", new byte[1], DateTime.UtcNow);
            }
            return m;
        }

        public static void Search_Parallel_FoundErrorFailsTheSearch()
        {
            MemLocation m = SpTree(20, 5);
            bool threw = false;
            try
            {
                FolderSearch.Run(m, @"C:\r", SrPattern("f1"), false, new SearchProgress(),
                    delegate(IList<Item> hits) { throw new InvalidOperationException("quebrou"); }, null, CancellationToken.None, 4);
            }
            catch (InvalidOperationException ex) { threw = ex.Message == "quebrou"; }
            T.True(threw, "o erro de quem recebe sai da busca");
        }

        public static void Search_Parallel_CancelStops()
        {
            MemLocation m = SpTree(50, 5);
            m.ListDelayMs = 20;
            var cts = new CancellationTokenSource();
            bool cancelled = false;
            int calls = 0;
            try
            {
                FolderSearch.Run(m, @"C:\r", SrPattern("f"), false, new SearchProgress(),
                    delegate(IList<Item> hits) { if (++calls == 2) cts.Cancel(); }, null, cts.Token, 4);
            }
            catch (OperationCanceledException) { cancelled = true; }
            T.True(cancelled, "cancelada sai como cancelada");
        }

        public static void Search_Parallel_CallbacksNeverOverlap()
        {
            MemLocation m = SpTree(40, 3);
            int inside = 0, overlap = 0, total = 0;
            FolderSearch.Run(m, @"C:\r", SrPattern("f"), false, new SearchProgress(),
                delegate(IList<Item> hits)
                {
                    if (Interlocked.Increment(ref inside) > 1) overlap++;
                    total += hits.Count;
                    Thread.Sleep(1);
                    Interlocked.Decrement(ref inside);
                },
                delegate { if (Interlocked.Increment(ref inside) > 1) overlap++; Interlocked.Decrement(ref inside); },
                CancellationToken.None, 6);
            T.Eq(0, overlap, "found e tick um de cada vez");
            T.Eq(120, total, "todos achados");
        }
    }
}

