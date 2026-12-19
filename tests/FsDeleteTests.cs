using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.IO;

namespace B.Explorer.Tests
{
    // Testes diretos do FsDelete (excluir de vez por handles), sem passar pelo FsLocation nem pela fila.
    // Os casos de junção trocada no meio, pasta em uso e árvore funda ficam em FsTests; aqui ficam os contratos que o
    // resto do programa usa: o que "deleted" informa, o que sobra quando o trabalho para no meio, o lugar guardado no
    // começo (Place) e o apagar conferindo a identidade (DeleteIfSame).
    public static partial class Cases
    {
        // Todos os caminhos (arquivos e pastas) dentro de dir, sem dir.
        static List<string> FdAll(string dir)
        {
            var all = new List<string>(Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories));
            all.Sort(StringComparer.OrdinalIgnoreCase);
            return all;
        }

        static bool FdExists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        // top\a.txt, top\b.txt, top\c.txt, top\sub\d.txt, top\sub\fundo\e.txt
        static string FdTree(string d)
        {
            string top = Path.Combine(d, "top");
            Directory.CreateDirectory(Path.Combine(top, "sub", "fundo"));
            foreach (string n in new[] { "a.txt", "b.txt", "c.txt" }) File.WriteAllText(Path.Combine(top, n), n);
            File.WriteAllText(Path.Combine(top, "sub", "d.txt"), "d");
            File.WriteAllText(Path.Combine(top, "sub", "fundo", "e.txt"), "e");
            return top;
        }

        // "deleted" informa cada item que saiu, uma vez, e nunca uma pasta antes do que havia dentro dela.
        public static void FsDelete_Deleted_EveryItemOnce_ChildrenBeforeParent()
        {
            string d = T.TempDir();
            string top = FdTree(d);
            string vizinho = Path.Combine(d, "vizinho.txt");
            File.WriteAllText(vizinho, "v");
            var expected = FdAll(top);
            expected.Add(top);
            var gone = new List<string>();
            FsDelete.Delete(top, null, null, gone.Add);
            T.True(!FdExists(top), "a árvore saiu");
            T.Eq(expected.Count, gone.Count, "um aviso por item: " + string.Join("|", gone));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string g in gone) T.True(seen.Add(g), "avisado uma vez só: " + g);
            foreach (string e in expected) T.True(seen.Contains(e), "avisado: " + e);
            for (int i = 0; i < gone.Count; i++)
                for (int j = i + 1; j < gone.Count; j++)
                    T.True(!gone[j].StartsWith(gone[i] + "\\", StringComparison.OrdinalIgnoreCase),
                        "a pasta " + gone[i] + " foi avisada antes de " + gone[j]);
            T.Eq(top, gone[gone.Count - 1], "a raiz por último");
            T.Eq("v", File.ReadAllText(vizinho), "o vizinho fora da árvore ficou");
        }

        // O trabalho cancelado entre um item e outro: só sai o que foi avisado, o resto fica inteiro, e nenhuma pasta fica
        // presa (a árvore pode ser renomeada e apagada depois).
        public static void FsDelete_StoppedMidway_OnlyReportedItemsGone_NothingHeld()
        {
            string d = T.TempDir();
            string top = FdTree(d);
            string vizinho = Path.Combine(d, "vizinho.txt");
            File.WriteAllText(vizinho, "v");
            var before = FdAll(top);
            var gone = new List<string>();
            int calls = 0;
            T.Throws<OperationCanceledException>(() => FsDelete.Delete(top, null, delegate
            {
                if (++calls == 3) throw new OperationCanceledException();
            }, gone.Add), "o cancelamento sobe");
            T.True(gone.Count > 0, "algo saiu antes de parar");
            T.True(Directory.Exists(top), "a raiz ficou");
            foreach (string p in before)
            {
                bool reported = gone.Exists(g => string.Equals(g, p, StringComparison.OrdinalIgnoreCase));
                T.Eq(!reported, FdExists(p), (reported ? "avisado e saiu: " : "não avisado e ficou: ") + p);
            }
            foreach (string p in FdAll(top))
                if (File.Exists(p)) T.Eq(Path.GetFileName(p).Substring(0, 1), File.ReadAllText(p).Substring(0, 1), "conteúdo intacto: " + p);

            string moved = Path.Combine(d, "renomeada");
            Directory.Move(top, moved);   // nenhum handle ficou preso na árvore
            FsDelete.Delete(moved, null, null, null);
            T.True(!FdExists(moved), "a sobra sai na segunda vez");
            T.Eq("v", File.ReadAllText(vizinho), "o vizinho fora da árvore ficou");
        }

        // A pasta de cima não existe mais, ou o item já saiu: nada acontece e nada é avisado.
        public static void FsDelete_Missing_NothingHappensNothingReported()
        {
            string d = T.TempDir();
            var gone = new List<string>();
            FsDelete.Delete(Path.Combine(d, "sem-pai", "item.txt"), null, null, gone.Add);
            FsDelete.Delete(Path.Combine(d, "sumiu.txt"), null, null, gone.Add);
            T.Eq(0, gone.Count, "nada avisado");
            T.True(FsDelete.DeleteIfSame(Path.Combine(d, "sem-pai", "item.txt"), "qualquer", 1), "sem a pasta de cima conta como saído");
        }

        // Arquivo oculto, de sistema e somente leitura sai; pasta somente leitura também.
        public static void FsDelete_HiddenSystemReadOnly_Deleted()
        {
            string d = T.TempDir();
            string dir = Path.Combine(d, "pasta");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, "protegido.txt");
            File.WriteAllText(f, "x");
            File.SetAttributes(f, FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly);
            File.SetAttributes(dir, FileAttributes.Directory | FileAttributes.ReadOnly);
            FsDelete.Delete(dir, null, null, null);
            T.True(!FdExists(dir), "saiu tudo");
        }

        // Outro programa com um arquivo aberto sem compartilhar a exclusão: o trabalho para com erro, esse arquivo fica
        // com o conteúdo, a pasta fica, e nada fica preso.
        public static void FsDelete_LockedFileInTree_StaysWithContent()
        {
            string d = T.TempDir();
            string top = Path.Combine(d, "arvore");
            Directory.CreateDirectory(top);
            File.WriteAllText(Path.Combine(top, "a.txt"), "a");
            string locked = Path.Combine(top, "preso.txt");
            File.WriteAllText(locked, "conteudo");
            File.WriteAllText(Path.Combine(top, "z.txt"), "z");
            var before = FdAll(top);
            var gone = new List<string>();
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
                T.Throws<IOException>(() => FsDelete.Delete(top, null, null, gone.Add), "arquivo em uso");
            T.Eq("conteudo", File.ReadAllText(locked), "o arquivo em uso ficou inteiro");
            T.True(Directory.Exists(top), "a pasta ficou");
            T.True(!gone.Exists(g => string.Equals(g, locked, StringComparison.OrdinalIgnoreCase)), "o preso não foi avisado");
            T.True(!gone.Exists(g => string.Equals(g, top, StringComparison.OrdinalIgnoreCase)), "a pasta não foi avisada");
            foreach (string p in before)
            {
                bool reported = gone.Exists(g => string.Equals(g, p, StringComparison.OrdinalIgnoreCase));
                T.Eq(!reported, FdExists(p), (reported ? "avisado e saiu: " : "não avisado e ficou: ") + p);
            }
            string moved = Path.Combine(d, "solta");
            Directory.Move(top, moved);   // nada ficou preso
            FsDelete.Delete(moved, null, null, null);
            T.True(!FdExists(moved), "solto, sai");
        }

        // Place é o lugar de verdade: o mesmo pela junção e pelo caminho real, outro para outra pasta, null se não existe.
        public static void FsDelete_Place_FollowsJunction_NullWhenMissing()
        {
            string d = T.TempDir();
            string real = Path.Combine(d, "real"), other = Path.Combine(d, "outra"), elo = Path.Combine(d, "elo");
            Directory.CreateDirectory(real);
            Directory.CreateDirectory(other);
            MakeJunction(elo, real);
            try
            {
                string a = FsDelete.Place(real);
                T.True(a != null, "o disco informa o lugar");
                T.Eq(a, FsDelete.Place(elo), "pela junção, o mesmo lugar");
                T.True(!string.Equals(a, FsDelete.Place(other), StringComparison.Ordinal), "outra pasta, outro lugar");
                T.True(FsDelete.Place(Path.Combine(d, "nao-existe")) == null, "sem a pasta, null");
            }
            finally { if (Directory.Exists(elo)) Directory.Delete(elo); }
        }

        // A pasta trocada por outra de mesmo nome entre o começo do trabalho e a exclusão (sem junção nenhuma): com o lugar
        // guardado no começo, nada sai da pasta nova, e a mensagem diz por quê.
        public static void FsDelete_FolderReplacedBySameName_NothingGoes()
        {
            string d = T.TempDir();
            string pai = Path.Combine(d, "pai");
            Directory.CreateDirectory(pai);
            File.WriteAllText(Path.Combine(pai, "x.txt"), "velho");
            string place = FsDelete.Place(pai);
            Directory.Move(pai, pai + ".velho");
            Directory.CreateDirectory(pai);
            File.WriteAllText(Path.Combine(pai, "x.txt"), "novo");
            var gone = new List<string>();
            try
            {
                FsDelete.Delete(Path.Combine(pai, "x.txt"), place, null, gone.Add);
                T.True(false, "devia recusar");
            }
            catch (IOException e)
            {
                T.True(e.Message.StartsWith(FsDelete.TextPlaceChanged), "a mensagem: " + e.Message);
            }
            T.Eq("novo", File.ReadAllText(Path.Combine(pai, "x.txt")), "o da pasta nova ficou");
            T.Eq("velho", File.ReadAllText(Path.Combine(pai + ".velho", "x.txt")), "o da pasta velha também");
            T.Eq(0, gone.Count, "nada avisado");

            // O lugar certo continua valendo: a pasta velha, pelo nome novo dela.
            FsDelete.Delete(Path.Combine(pai + ".velho", "x.txt"), place, null, gone.Add);
            T.True(!File.Exists(Path.Combine(pai + ".velho", "x.txt")), "no lugar guardado, sai");
        }

        // DeleteIfSame num link reconhece o alvo pela identidade, e sai só o link; com outra identidade, nada sai.
        public static void FsDelete_DeleteIfSame_Junction_OnlyLinkGoes()
        {
            string d = T.TempDir();
            string alvo = Path.Combine(d, "alvo"), elo = Path.Combine(d, "elo");
            Directory.CreateDirectory(alvo);
            File.WriteAllText(Path.Combine(alvo, "fica.txt"), "x");
            MakeJunction(elo, alvo);
            try
            {
                string id = FsLocation.Instance.FileId(alvo);
                T.True(id != null, "o disco informa a identidade");
                T.Eq(id, FsLocation.Instance.FileId(elo), "pela junção, a identidade é a do alvo");
                T.True(!FsDelete.DeleteIfSame(elo, id + "0", -1), "outra identidade: fica");
                T.True(Directory.Exists(elo), "o link ficou");
                T.True(FsDelete.DeleteIfSame(elo, id, -1), "a identidade do alvo: sai");
                T.True(!Directory.Exists(elo), "o link saiu");
                T.Eq("x", File.ReadAllText(Path.Combine(alvo, "fica.txt")), "o alvo ficou inteiro");
            }
            finally { if (Directory.Exists(elo)) Directory.Delete(elo); }
        }

        // O desfazer de uma cópia apaga o arquivo pela identidade que o gravador leu do temporário. Ela tem de ser a do
        // arquivo final depois da troca de nome; e se o usuário pôs outro arquivo no lugar, o dele fica.
        public static void FsDelete_DeleteIfSame_WriterIdentity_SurvivesCommit()
        {
            string d = T.TempDir();
            string f = Path.Combine(d, "copia.bin");
            byte[] data = IoBytes(5000, 21);
            string id;
            using (IWriter w = FsLocation.Instance.OpenWrite(f, data.Length))
            {
                IoPut(w, data);
                id = ((IIdentified)w).Id;
                T.True(id != null, "o gravador conhece a identidade");
                w.Commit(IoSource(ItemFlags.None), false);
            }
            T.Eq(id, FsLocation.Instance.FileId(f), "a mesma identidade depois do Commit");

            File.Move(f, f + ".guardado");
            File.WriteAllBytes(f, data);   // o usuário pôs outro arquivo, igual, no mesmo nome
            T.True(!FsDelete.DeleteIfSame(f, id, data.Length), "outro arquivo: fica");
            T.True(IoSame(data, File.ReadAllBytes(f)), "o do usuário intacto");
            File.Delete(f);
            File.Move(f + ".guardado", f);
            T.True(FsDelete.DeleteIfSame(f, id, data.Length), "a cópia: sai");
            T.True(!File.Exists(f), "saiu");
        }
    }
}
