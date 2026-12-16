using System;
using System.Collections.Generic;
using System.Threading;

namespace B.Explorer.Core
{
    // Tamanho de pastas: soma dos arquivos de tudo o que há dentro, sem entrar em junções e links de pasta (que
    // levariam a outro lugar do disco, ou de volta à própria pasta, e contariam duas vezes).
    public static class FolderSize
    {
        public sealed class Result
        {
            public long Bytes, Files, Folders;
            public int Skipped;   // pastas de dentro que não deu para listar (sem permissão, sumiram)
        }

        public const string TextMenuMeasure = "Calcular tamanho das pastas";
        public const string TextMenuMap = "Mapa de espaço...";
        public const string TextMeasuring = "Calculando o tamanho das pastas...";
        public const string TextNoFolders = "Não há pastas para medir aqui.";

        public static string TextDone(int folders, long bytes, int skipped, long ms)
        {
            string s = (folders == 1 ? "1 pasta medida" : folders + " pastas medidas") + ": " + Format.Size(bytes) + " em " + Seconds(ms);
            if (skipped > 0) s += " (" + (skipped == 1 ? "1 pasta sem acesso ficou de fora" : skipped + " pastas sem acesso ficaram de fora") + ")";
            return s;
        }

        static string Seconds(long ms)
        {
            if (ms < 1000) return ms + " ms";
            return (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " s";
        }

        // Ocultos e de sistema entram: o espaço ocupado é o que conta. Cancelada, lança OperationCanceledException.
        public static Result Measure(ILocation loc, string dir, CancellationToken ct)
        {
            if (loc == null) throw new ArgumentNullException("loc");
            var r = new Result();
            var pending = new Stack<string>();
            pending.Push(dir);
            bool top = true;
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string d = pending.Pop();
                try
                {
                    loc.List(d, delegate(IList<Item> chunk)
                    {
                        for (int i = 0; i < chunk.Count; i++)
                        {
                            Item it = chunk[i];
                            if (it == null) continue;
                            if (it.IsDir)
                            {
                                if ((it.Flags & ItemFlags.DirLink) != 0) continue;
                                r.Folders++;
                                pending.Push(it.Path);
                            }
                            else
                            {
                                r.Files++;
                                r.Bytes += Math.Max(0, it.Size);
                            }
                        }
                    }, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception)
                {
                    if (top) throw;   // a própria pasta pedida: o erro é de quem pediu
                    r.Skipped++;
                }
                top = false;
            }
            return r;
        }

        // Põe nos itens de pasta os tamanhos já medidos (por nome, sem diferenciar maiúsculas). Uma recarga da mesma
        // pasta lista itens novos: assim a coluna e a ordem por tamanho continuam valendo.
        public static void Apply(IList<Item> items, IDictionary<string, long> sizes)
        {
            if (items == null || sizes == null || sizes.Count == 0) return;
            for (int i = 0; i < items.Count; i++)
            {
                Item it = items[i];
                long size;
                if (it == null || !it.IsDir || it.Name == null || !sizes.TryGetValue(it.Name, out size)) continue;
                it.Size = size;
                it.Flags |= ItemFlags.Measured;
            }
        }

        public static bool Measured(Item it)
        {
            return it != null && it.IsDir && (it.Flags & ItemFlags.Measured) != 0;
        }

        // ---------------------------------------------------------------- mapa de espaço

        public sealed class Row
        {
            public Item Item;        // null na linha "outros"
            public string Label;
            public long Bytes;
            public double Share;     // 0..1 do total da pasta
            public int Others;       // quantos itens a linha "outros" junta
        }

        // As maiores entradas da pasta, da maior para a menor; as que não cabem em maxRows viram uma linha "outros".
        // Pastas ainda não medidas ficam de fora (não se sabe o tamanho delas).
        public static List<Row> MapRows(IList<Item> items, int maxRows, out long total, out int unmeasured)
        {
            total = 0;
            unmeasured = 0;
            var all = new List<Item>();
            if (items != null)
                foreach (Item it in items)
                {
                    if (it == null) continue;
                    if (it.IsDir && !Measured(it))
                    {
                        if ((it.Flags & ItemFlags.DirLink) == 0) unmeasured++;
                        continue;
                    }
                    long size = Math.Max(0, it.Size);
                    total += size;
                    all.Add(it);
                }
            all.Sort(delegate(Item a, Item b)
            {
                int c = b.Size.CompareTo(a.Size);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            var rows = new List<Row>();
            if (maxRows < 1) maxRows = 1;
            int shown = all.Count > maxRows ? maxRows - 1 : all.Count;
            for (int i = 0; i < shown; i++)
                rows.Add(new Row { Item = all[i], Label = all[i].Name, Bytes = Math.Max(0, all[i].Size), Share = Fraction(all[i].Size, total) });
            if (shown < all.Count)
            {
                long rest = 0;
                for (int i = shown; i < all.Count; i++) rest += Math.Max(0, all[i].Size);
                int n = all.Count - shown;
                rows.Add(new Row { Label = "outros " + n + " itens", Bytes = rest, Share = Fraction(rest, total), Others = n });
            }
            return rows;
        }

        static double Fraction(long part, long total)
        {
            return total <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)Math.Max(0, part) / total));
        }

        public static string Percent(double share)
        {
            return (share * 100).ToString(share >= 0.0995 || share == 0 ? "0" : "0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + "%";
        }
    }
}
