using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace B.Explorer.Tests
{
    static partial class Cases
    {
        static string MakeBrowseZip(out string root)
        {
            root = T.TempDir();
            string src = Path.Combine(root, "fonte");
            Directory.CreateDirectory(Path.Combine(src, "fotos", "2026"));
            File.WriteAllText(Path.Combine(src, "leia.txt"), "olá do zip");
            File.WriteAllBytes(Path.Combine(src, "fotos", "2026", "a.bin"), IoBytes(70000, 3));
            string zip = Path.Combine(root, "pacote.zip");
            ZipFile.CreateFromDirectory(src, zip);
            return zip;
        }

        public static void ZipFolder_PathRules()
        {
            string root;
            string zip = MakeBrowseZip(out root);
            T.Eq(zip, ZipFolders.ZipOf(zip), "o próprio .zip");
            T.Eq(zip, ZipFolders.ZipOf(zip + @"\fotos\2026"), "dentro");
            T.Eq(null, ZipFolders.ZipOf(root), "pasta comum");
            string folderZip = Path.Combine(root, "pasta.zip");
            Directory.CreateDirectory(Path.Combine(folderZip, "x"));
            T.Eq(null, ZipFolders.ZipOf(Path.Combine(folderZip, "x")), "pasta chamada .zip não é ZIP");
            T.Eq(null, ZipFolders.ZipOf(Path.Combine(root, "nao.zip")), "zip que não existe");
            T.Eq(null, ZipFolders.ZipOf(Path.Combine(root, "a.zipado")), "nome que só começa com .zip");
            T.True(ZipFolders.OpensAsFolder(new Item { Name = "pacote.zip", Path = zip }), "duplo clique entra");
            T.True(!ZipFolders.OpensAsFolder(new Item { Name = "pacote.zip", Flags = ItemFlags.Directory, Path = zip }), "pasta não");
            T.True(!ZipFolders.OpensAsFolder(new Item { Name = "outro.zip", Path = zip + @"\outro.zip" }), "zip dentro de zip abre extraindo");
        }

        public static void ZipFolder_ListStatAndReadOnly()
        {
            string root;
            string zip = MakeBrowseZip(out root);
            ILocation loc = DeviceRules.LocationOf(zip + @"\fotos");
            T.True(ZipFolders.IsZip(loc), "local do zip");
            T.True(ReferenceEquals(loc, DeviceRules.LocationOf(zip)), "um local por arquivo");
            var names = new List<string>();
            loc.List(zip, delegate(IList<Item> chunk) { foreach (Item it in chunk) names.Add(it.Name + (it.IsDir ? "\\" : "")); }, CancellationToken.None);
            names.Sort(StringComparer.Ordinal);
            T.Eq("fotos\\|leia.txt", string.Join("|", names), "raiz do zip");
            Item a = loc.Stat(zip + @"\fotos\2026\a.bin");
            T.True(a != null && a.Size == 70000, "stat de dentro");
            T.Throws<IOException>(delegate { loc.CreateDir(zip + @"\nova"); }, "não cria");
            T.Eq(ZipFolders.TextReadOnly, DeviceRules.CheckTransfer(false, Path.Combine(root, "x.txt"), zip + @"\fotos"), "não cola dentro");
            T.Eq(ZipFolders.TextNoMove, DeviceRules.CheckTransfer(true, zip + @"\leia.txt", root), "não move para fora");
            T.Eq(null, DeviceRules.CheckTransfer(false, zip + @"\leia.txt", root), "copia para fora");
            T.Eq(ZipFolders.TextReadOnly, DeviceRules.CheckDelete(zip + @"\fotos"), "não exclui");
            T.Eq(ZipFolders.TextReadOnly, DeviceRules.CheckNewFolder(zip), "não cria pasta");
            T.Eq(null, DeviceRules.CheckDelete(root), "fora do zip vale");

            // o .zip mudou: o índice é lido de novo
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Update)) z.CreateEntry("novo.txt");
            File.SetLastWriteTimeUtc(zip, DateTime.UtcNow.AddMinutes(1));
            T.True(loc.Stat(zip + @"\novo.txt") != null, "entrada nova vista");
            ((IPassEnd)loc).PassEnded();
        }

        public static void ZipFolder_CopyOutAndExtractForOpen()
        {
            string root;
            string zip = MakeBrowseZip(out root);
            string copy = ZipFolders.ExtractForOpen(zip + @"\fotos\2026\a.bin", CancellationToken.None);
            T.True(IoSame(IoBytes(70000, 3), File.ReadAllBytes(copy)), "conteúdo extraído");
            T.True(copy.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "na pasta temporária");
            T.Eq(copy, ZipFolders.ExtractForOpen(zip + @"\fotos\2026\a.bin", CancellationToken.None), "de novo: a mesma cópia");
            File.Delete(copy);

            // copiar para fora é uma cópia comum
            string dest = Path.Combine(root, "saida");
            Directory.CreateDirectory(dest);
            var spec = new JobSpec
            {
                Kind = JobKind.Copy, Source = DeviceRules.LocationOf(zip), Dest = FsLocation.Instance,
                SourcePaths = new List<string> { zip + @"\fotos" }, DestDir = dest
            };
            var job = new Job(spec);
            job.Run();
            T.Eq(0, job.PendingErrors.Count, "sem erros");
            T.True(IoSame(IoBytes(70000, 3), File.ReadAllBytes(Path.Combine(dest, "fotos", "2026", "a.bin"))), "copiado do zip");
            ((IPassEnd)spec.Source).PassEnded();
            File.Delete(zip);   // nada ficou aberto
        }

        // A cópia extraída para abrir foi editada e salva pela pessoa; abrir o mesmo item do ZIP de novo extrai outra vez,
        // e a editada vai para a Lixeira em vez de sumir de vez.
        public static void ZipFolder_ExtractForOpen_EditedCopyGoesToBin()
        {
            string root;
            string zip = MakeBrowseZip(out root);
            string item = zip + @"\leia.txt";
            string copy = ZipFolders.ExtractForOpen(item, CancellationToken.None);
            if (!RecycleBin.Supported(copy))
            {
                Console.WriteLine("SKIP ZipFolder_ExtractForOpen_EditedCopyGoesToBin: a pasta temporária não tem Lixeira");
                File.Delete(copy);
                return;
            }
            File.WriteAllText(copy, "editado pela pessoa");
            string where = null;
            int calls = 0;
            ZipFolders.SetAsideDone = delegate(string w) { where = w; calls++; };
            try
            {
                T.Eq(copy, ZipFolders.ExtractForOpen(item, CancellationToken.None), "o mesmo caminho");
                T.Eq("olá do zip", File.ReadAllText(copy), "extraído de novo do ZIP");
                T.Eq(1, calls, "a cópia antiga saiu do caminho uma vez");
                T.True(!string.IsNullOrEmpty(where), "foi para algum lugar");
                T.True(Path.GetFileName(where).StartsWith("$R"), "na Lixeira: " + where);
                T.Eq("editado pela pessoa", File.ReadAllText(where), "a edição está na Lixeira");
                T.Eq(copy, ZipFolders.ExtractForOpen(item, CancellationToken.None), "sem mudança: a mesma cópia");
                T.Eq(1, calls, "a cópia igual não sai do lugar");
            }
            finally
            {
                ZipFolders.SetAsideDone = null;
                if (where != null && File.Exists(where))
                {
                    File.Delete(where);
                    File.Delete(RecycleInfoPath(where));
                }
                File.Delete(copy);
            }
        }

        // Onde não há Lixeira, a cópia antiga fica ao lado com outro nome, sem sobrescrever outra guardada antes.
        public static void ZipFolder_SetAside_WithoutBin_KeepsNextToIt()
        {
            string d = T.TempDir();
            string f = Path.Combine(d, "nota.txt");
            File.WriteAllText(f, "um");
            string first = ZipFolders.SetAside(f, false);
            T.Eq(Path.Combine(d, "nota (editado).txt"), first, "primeiro nome");
            File.WriteAllText(f, "dois");
            string second = ZipFolders.SetAside(f, false);
            T.Eq(Path.Combine(d, "nota (editado 2).txt"), second, "segundo nome, sem sobrescrever o primeiro");
            T.Eq("um", File.ReadAllText(first), "o primeiro intacto");
            T.Eq("dois", File.ReadAllText(second), "o segundo intacto");
            T.True(!File.Exists(f), "o caminho ficou livre");
            File.WriteAllText(f, "tres");
            using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read))
                T.Throws<IOException>(() => ZipFolders.SetAside(f, false), "em uso: não sai");
            T.Eq("tres", File.ReadAllText(f), "e continua inteiro");
            if (RecycleBin.Supported(f))
            {
                // com Lixeira: em uso, a Lixeira recusa e o nome ao lado também; lança e nada sai
                using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read))
                    T.Throws<IOException>(() => ZipFolders.SetAside(f, true), "em uso, com Lixeira: não sai");
                T.Eq("tres", File.ReadAllText(f), "continua inteiro depois da Lixeira recusar");
                RecycleCleanup(d);
            }
        }
    }
}
