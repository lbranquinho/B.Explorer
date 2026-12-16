using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace B.Explorer.Tests
{
    static partial class Cases
    {
        static readonly DateTime FilterNow = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Local);

        static SearchPattern Filtered(string text)
        {
            string error;
            SearchPattern p = SearchPattern.Parse(text, FilterNow, out error);
            T.True(p != null, "aceita " + text + " (" + error + ")");
            return p;
        }

        static Item FileItem(string name, long size, DateTime modifiedLocal)
        {
            return new Item { Name = name, Size = size, ModifiedUtc = modifiedLocal.ToUniversalTime() };
        }

        public static void Filter_Size_BiggerSmallerEmpty()
        {
            SearchPattern p = Filtered("tamanho:>10mb");
            T.True(p.Matches(FileItem("a.iso", 11L * 1024 * 1024, FilterNow), CancellationToken.None), "maior");
            T.True(!p.Matches(FileItem("a.iso", 10L * 1024 * 1024, FilterNow), CancellationToken.None), "igual não é maior");
            T.True(!p.Matches(new Item { Name = "pasta", Flags = ItemFlags.Directory }, CancellationToken.None), "pasta fica fora");
            p = Filtered("relatorio size:<1,5k");
            T.True(p.Matches(FileItem("relatorio.txt", 1000, FilterNow), CancellationToken.None), "nome e menor");
            T.True(!p.Matches(FileItem("outro.txt", 1000, FilterNow), CancellationToken.None), "o nome ainda vale");
            T.True(!p.Matches(FileItem("relatorio.txt", 2000, FilterNow), CancellationToken.None), "grande demais");
            p = Filtered("tamanho:vazio");
            T.True(p.Matches(FileItem("zero", 0, FilterNow), CancellationToken.None), "vazio");
            T.True(!p.Matches(FileItem("um", 1, FilterNow), CancellationToken.None), "não vazio");
            string error;
            T.True(SearchPattern.Parse("tamanho:>muito", FilterNow, out error) == null, "valor ruim");
            T.Eq(SearchFilter.TextBadFilter + "tamanho:>muito", error, "motivo");
        }

        public static void Filter_Date_WordsAndDays()
        {
            SearchPattern p = Filtered("data:hoje");
            T.True(p.Matches(FileItem("a", 1, FilterNow.Date.AddHours(1)), CancellationToken.None), "hoje cedo");
            T.True(!p.Matches(FileItem("a", 1, FilterNow.Date.AddMinutes(-1)), CancellationToken.None), "ontem à noite");
            p = Filtered("data:ontem");
            T.True(p.Matches(FileItem("a", 1, FilterNow.Date.AddMinutes(-1)), CancellationToken.None), "ontem");
            p = Filtered("data:semana");
            T.True(p.Matches(FileItem("a", 1, FilterNow.AddDays(-6)), CancellationToken.None), "6 dias");
            T.True(!p.Matches(FileItem("a", 1, FilterNow.AddDays(-8)), CancellationToken.None), "8 dias");
            p = Filtered("date:2025");
            T.True(p.Matches(FileItem("a", 1, new DateTime(2025, 7, 1)), CancellationToken.None), "no ano");
            T.True(!p.Matches(FileItem("a", 1, new DateTime(2026, 1, 1)), CancellationToken.None), "fora do ano");
            p = Filtered("data:>01/12/2026");
            T.True(p.Matches(FileItem("a", 1, new DateTime(2026, 12, 2)), CancellationToken.None), "depois do dia");
            T.True(!p.Matches(FileItem("a", 1, new DateTime(2026, 12, 1, 23, 0, 0)), CancellationToken.None), "o próprio dia não é depois");
            p = Filtered("data:<2026-03");
            T.True(p.Matches(FileItem("a", 1, new DateTime(2026, 2, 28)), CancellationToken.None), "antes do mês");
            T.True(!p.Matches(FileItem("a", 1, new DateTime(2026, 3, 1)), CancellationToken.None), "o mês não é antes");
            string error;
            T.True(SearchPattern.Parse("data:31/02/2026", FilterNow, out error) == null, "dia que não existe");
        }

        public static void Filter_Type_KindsExtsAndFolders()
        {
            SearchPattern p = Filtered("tipo:imagem");
            T.True(p.Matches(FileItem("Praia.JPG", 1, FilterNow), CancellationToken.None), "jpg é imagem");
            T.True(!p.Matches(FileItem("nota.txt", 1, FilterNow), CancellationToken.None), "txt não");
            T.True(!p.Matches(new Item { Name = "Fotos.jpg", Flags = ItemFlags.Directory }, CancellationToken.None), "pasta não é imagem");
            p = Filtered("ext:pdf,docx");
            T.True(p.Matches(FileItem("a.docx", 1, FilterNow), CancellationToken.None), "docx");
            T.True(!p.Matches(FileItem("pdf", 1, FilterNow), CancellationToken.None), "sem extensão");
            p = Filtered("2026 tipo:pasta");
            T.True(p.Matches(new Item { Name = "Fotos 2026", Flags = ItemFlags.Directory }, CancellationToken.None), "pasta com o nome");
            T.True(!p.Matches(FileItem("2026.txt", 1, FilterNow), CancellationToken.None), "arquivo não");
            p = Filtered("tipo:arquivo");
            T.True(!p.Matches(new Item { Name = "x", Flags = ItemFlags.Directory }, CancellationToken.None), "só arquivos");
            string error;
            T.True(SearchPattern.Parse("tipo:pasta tipo:arquivo", FilterNow, out error) == null, "pasta e arquivo ao mesmo tempo");
            // o que não é filtro conhecido segue a regra de sempre
            T.True(SearchPattern.Parse("c:", FilterNow, out error) == null, "c: não é filtro");
            T.Eq(SearchRules.TextBadChars, error, "motivo de sempre");
            T.True(SearchPattern.Parse("tipo:", FilterNow, out error) == null, "filtro sem valor");
        }

        public static void Filter_Content_TextFilesAndIndex()
        {
            string dir = T.TempDir();
            File.WriteAllText(Path.Combine(dir, "nota.txt"), "Lista de compras:\r\nPÃO e café\r\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "outra.txt"), "nada aqui", Encoding.UTF8);
            File.WriteAllBytes(Path.Combine(dir, "latin.ini"), Encoding.GetEncoding(1252).GetBytes("chave=coração"));
            File.WriteAllBytes(Path.Combine(dir, "bin.dat"), new byte[] { 0, 1, 2, (byte)'p', (byte)'a', (byte)'o' });
            // o texto atravessando a divisa entre dois pedaços lidos
            var big = new StringBuilder();
            big.Append('x', Tuning.ContentChunkBytes - 3);
            big.Append("pão no meio");
            File.WriteAllText(Path.Combine(dir, "grande.log"), big.ToString(), new UTF8Encoding(false));
            File.WriteAllBytes(Path.Combine(dir, "relatorio.docx"), new byte[] { 0x50, 0x4B, 3, 4, 0, 0 });

            var oldLookup = SearchPattern.IndexLookup;
            try
            {
                string asked = null;
                SearchPattern.IndexLookup = delegate(string root, string text, CancellationToken ct)
                {
                    asked = root + "|" + text;
                    return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(dir, "RELATORIO.docx") };
                };
                SearchPattern p = Filtered("conteudo:\"pao e cafe\"");
                var found = new List<string>();
                FolderSearch.Run(FsLocation.Instance, dir, p, false, new SearchProgress(),
                    delegate(IList<Item> hits) { foreach (Item it in hits) found.Add(it.Name); }, null, CancellationToken.None);
                found.Sort(StringComparer.Ordinal);
                T.Eq("nota.txt|relatorio.docx", string.Join("|", found), "texto sem acento nem maiúscula, e o documento do índice");
                T.Eq(dir + "|pao e cafe", asked, "o índice foi perguntado pela pasta da busca");

                SearchPattern.IndexLookup = null;   // sem índice: só a leitura própria
                found.Clear();
                FolderSearch.Run(FsLocation.Instance, dir, Filtered("CONTENT:pão"), false, new SearchProgress(),
                    delegate(IList<Item> hits) { foreach (Item it in hits) found.Add(it.Name); }, null, CancellationToken.None, 4);
                found.Sort(StringComparer.Ordinal);
                T.Eq("grande.log|nota.txt", string.Join("|", found), "binário fica fora; a divisa não esconde o texto");
                found.Clear();
                FolderSearch.Run(FsLocation.Instance, dir, Filtered("*.ini texto:coracao"), false, new SearchProgress(),
                    delegate(IList<Item> hits) { foreach (Item it in hits) found.Add(it.Name); }, null, CancellationToken.None);
                T.Eq("latin.ini", string.Join("|", found), "texto em 1252");
            }
            finally { SearchPattern.IndexLookup = oldLookup; }
        }

        public static void WinSearch_FromUrl()
        {
            T.Eq(@"C:\Pasta\a b.txt", WinSearch.FromUrl("file:C:/Pasta/a b.txt"), "comum");
            T.Eq(@"C:\x.txt", WinSearch.FromUrl("file:///C:/x.txt"), "com barras");
            T.Eq(null, WinSearch.FromUrl("mapi://{abc}/x"), "outro esquema");
            T.Eq(null, WinSearch.FromUrl(null), "nada");
        }
    }
}
