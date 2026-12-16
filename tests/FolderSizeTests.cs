using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace B.Explorer.Tests
{
    static partial class Cases
    {
        public static void FolderSize_SumsEverythingInside_SkipsJunctions()
        {
            string root = T.TempDir();
            string a = Path.Combine(root, "a"), deep = Path.Combine(a, "b", "c");
            Directory.CreateDirectory(deep);
            File.WriteAllBytes(Path.Combine(a, "um.bin"), new byte[1000]);
            File.WriteAllBytes(Path.Combine(deep, "dois.bin"), new byte[2500]);
            var hidden = Path.Combine(a, "oculto.bin");
            File.WriteAllBytes(hidden, new byte[500]);
            File.SetAttributes(hidden, FileAttributes.Hidden);
            // uma junção para a própria pasta: entrar nela contaria de novo (e para sempre)
            MakeJunction(Path.Combine(a, "volta"), a);

            FolderSize.Result r = FolderSize.Measure(FsLocation.Instance, a, CancellationToken.None);
            T.Eq(4000L, r.Bytes, "soma de tudo, ocultos também, sem a junção");
            T.Eq(3L, r.Files, "arquivos");
            T.Eq(2L, r.Folders, "pastas de dentro (b e c)");
            T.Eq(0, r.Skipped, "nada pulado");

            T.Throws<Exception>(delegate { FolderSize.Measure(FsLocation.Instance, Path.Combine(root, "nao-existe"), CancellationToken.None); },
                "a própria pasta que não existe é erro de quem pediu");
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                T.Throws<OperationCanceledException>(delegate { FolderSize.Measure(FsLocation.Instance, a, cts.Token); }, "cancelada");
            }
        }

        public static void FolderSize_Apply_MarksFoldersByName()
        {
            var dir = new Item { Name = "Fotos", Flags = ItemFlags.Directory };
            var other = new Item { Name = "Docs", Flags = ItemFlags.Directory };
            var file = new Item { Name = "fotos", Size = 7 };
            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { { "fotos", 12345 } };
            FolderSize.Apply(new[] { dir, other, file }, sizes);
            T.Eq(12345L, dir.Size, "tamanho posto");
            T.True(FolderSize.Measured(dir), "marcada");
            T.True(!FolderSize.Measured(other), "a outra não");
            T.Eq(7L, file.Size, "arquivo de mesmo nome fica como está");
            FolderSize.Apply(new[] { other }, null);   // nada a pôr: nada muda
            T.Eq(0L, other.Size, "sem medidas");
        }

        public static void FolderSize_MapRows_BiggestFirstAndOthers()
        {
            var items = new List<Item>
            {
                new Item { Name = "pequeno.txt", Size = 100 },
                new Item { Name = "Grande", Size = 600, Flags = ItemFlags.Directory | ItemFlags.Measured },
                new Item { Name = "medio.iso", Size = 300 },
                new Item { Name = "NaoMedida", Flags = ItemFlags.Directory },
                new Item { Name = "Juncao", Flags = ItemFlags.Directory | ItemFlags.DirLink },
            };
            long total;
            int unmeasured;
            List<FolderSize.Row> rows = FolderSize.MapRows(items, 10, out total, out unmeasured);
            T.Eq(1000L, total, "total só do que se sabe");
            T.Eq(1, unmeasured, "a pasta não medida (a junção não conta)");
            T.Eq(3, rows.Count, "linhas");
            T.Eq("Grande", rows[0].Label, "maior primeiro");
            T.True(Math.Abs(rows[0].Share - 0.6) < 1e-9, "60%");
            T.Eq("60%", FolderSize.Percent(rows[0].Share), "texto da porcentagem");
            T.Eq("pequeno.txt", rows[2].Label, "menor por último");

            rows = FolderSize.MapRows(items, 2, out total, out unmeasured);
            T.Eq(2, rows.Count, "uma linha e os outros");
            T.Eq("outros 2 itens", rows[1].Label, "outros");
            T.Eq(400L, rows[1].Bytes, "soma dos outros");
            T.Eq(2, rows[1].Others, "quantos");
            T.True(rows[1].Item == null, "outros não é item");
            T.Eq("0,5%", FolderSize.Percent(0.005), "abaixo de 10% com uma casa");
        }
    }
}
