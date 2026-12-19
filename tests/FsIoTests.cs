using B.Explorer.Core;
using System;
using System.IO;

namespace B.Explorer.Tests
{
    // Testes diretos do FsIo (FsIo, FsWriter), além dos de IoTests que passam pelo FsLocation: as regras pequenas de que o
    // resto depende e os caminhos de limpeza do temporário que IoTests não cobre.
    public static partial class Cases
    {
        public static void FsIo_OpenFlags_SequentialAndNoCacheOnlyWhenAsked()
        {
            T.Eq(Native.FILE_FLAG_SEQUENTIAL_SCAN, FsIo.OpenFlags(false), "com cache: só sequencial");
            T.Eq(Native.FILE_FLAG_SEQUENTIAL_SCAN | Native.FILE_FLAG_NO_BUFFERING, FsIo.OpenFlags(true), "sem cache");
        }

        // "Não encontrado" ao apagar o temporário pelo caminho só vale como apagado se não houve falha pelo handle antes:
        // senão é a unidade que sumiu, e o temporário volta com ela.
        public static void FsIo_NotFoundMeansDeleted_OnlyWithoutHandleFailure()
        {
            T.True(FsWriter.NotFoundMeansDeleted(false, Native.ERROR_FILE_NOT_FOUND), "arquivo não encontrado, sem falha antes");
            T.True(FsWriter.NotFoundMeansDeleted(false, Native.ERROR_PATH_NOT_FOUND), "pasta não encontrada, sem falha antes");
            T.True(!FsWriter.NotFoundMeansDeleted(true, Native.ERROR_FILE_NOT_FOUND), "falhou pelo handle: unidade fora");
            T.True(!FsWriter.NotFoundMeansDeleted(true, Native.ERROR_PATH_NOT_FOUND), "falhou pelo handle: unidade fora (pasta)");
            T.True(!FsWriter.NotFoundMeansDeleted(false, Native.ERROR_ACCESS_DENIED), "acesso negado não é apagado");
            T.True(!FsWriter.NotFoundMeansDeleted(false, Native.ERROR_SHARING_VIOLATION), "em uso não é apagado");
        }

        // O temporário que já recebeu somente leitura da origem (a troca de nome falhou depois) ainda sai no Abort:
        // pelo handle, e também pelo caminho depois de Dispose. O que estava no nome final não é tocado.
        public static void FsIo_Abort_ReadOnlyTemp_StillRemoved()
        {
            string d = T.TempDir();
            string f = Path.Combine(d, "nome");
            Directory.CreateDirectory(f);   // uma pasta no nome final: o Commit falha depois de aplicar os atributos
            File.WriteAllText(Path.Combine(f, "dentro.txt"), "x");
            foreach (bool disposeFirst in new[] { false, true })
            {
                string tag = disposeFirst ? "depois de Dispose" : "pelo handle";
                IWriter w = FsLocation.Instance.OpenWrite(f, 3);
                IoPut(w, new byte[] { 1, 2, 3 });
                T.Throws<IOException>(() => w.Commit(IoSource(ItemFlags.ReadOnly | ItemFlags.Hidden), true), "pasta no nome, " + tag);
                T.True((File.GetAttributes(w.TempPath) & FileAttributes.ReadOnly) != 0, "o temporário ficou somente leitura, " + tag);
                if (disposeFirst) w.Dispose();
                w.Abort();
                T.True(!File.Exists(w.TempPath), "o temporário saiu, " + tag);
                w.Dispose();
                T.Eq("x", File.ReadAllText(Path.Combine(f, "dentro.txt")), "a pasta do nome final intacta, " + tag);
            }
            T.Eq(1, Directory.GetFileSystemEntries(d).Length, "sem temporário na pasta");
        }

        // Abort e Dispose soltam o destino: outro gravador do mesmo arquivo abre em seguida. Antes disso, não abre.
        public static void FsIo_AbortOrDispose_ReleasesTarget()
        {
            string d = T.TempDir();
            string f = Path.Combine(d, "a.bin");
            IWriter w = FsLocation.Instance.OpenWrite(f, 1);
            T.Throws<IOException>(() => FsLocation.Instance.OpenWrite(f, 1), "dois gravadores do mesmo destino");
            w.Abort();
            using (IWriter again = FsLocation.Instance.OpenWrite(f, 1))
            {
                T.Throws<ObjectDisposedException>(() => w.Commit(IoSource(ItemFlags.None), true), "Commit depois de Abort");
                T.True(!File.Exists(f), "o Commit recusado não criou o final");
                again.Dispose();
                using (IWriter third = FsLocation.Instance.OpenWrite(f, 1))
                    third.Abort();
                again.Abort();
            }
            w.Dispose();
            T.Eq(0, Directory.GetFileSystemEntries(d).Length, "nada ficou na pasta");
        }

        // Commit com substituição: o arquivo que estava no nome só é trocado no fim; até lá, quem lê vê o conteúdo antigo
        // inteiro, e o temporário nunca aparece no nome final.
        public static void FsIo_Replace_OldContentWholeUntilCommit()
        {
            string d = T.TempDir();
            string f = Path.Combine(d, "a.bin");
            byte[] old = IoBytes(70000, 31), newer = IoBytes(90000, 32);
            File.WriteAllBytes(f, old);
            using (IWriter w = FsLocation.Instance.OpenWrite(f, newer.Length))
            {
                IoPut(w, newer, 4096);
                T.True(IoSame(old, File.ReadAllBytes(f)), "antes do Close, o antigo inteiro");
                w.Close(true);
                T.True(IoSame(old, File.ReadAllBytes(f)), "depois do Close, ainda o antigo");
                w.Commit(IoSource(ItemFlags.None), true);
            }
            T.True(IoSame(newer, File.ReadAllBytes(f)), "depois do Commit, o novo inteiro");
            T.Eq(1, Directory.GetFileSystemEntries(d).Length, "sem temporário");
        }
    }
}
