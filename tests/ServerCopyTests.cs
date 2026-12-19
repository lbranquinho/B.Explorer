using B.Explorer.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace B.Explorer.Tests
{
    static partial class Cases
    {
        // Os trechos cobrem o arquivo inteiro sem buraco, cada um com no máximo o tamanho pedido.
        public static void ServerCopy_Plan_CoversTheFile()
        {
            const int chunk = 1024 * 1024;
            foreach (long size in new long[] { 1, chunk - 1, chunk, chunk + 1, 16L * chunk, 16L * chunk + 5, 5L * 1024 * chunk + 3 })
            {
                List<KeyValuePair<long, int>> plan = ServerCopy.Plan(size, chunk);
                long next = 0;
                for (int i = 0; i < plan.Count; i++)
                {
                    T.Eq(next, plan[i].Key, "sem buraco (" + size + ")");
                    T.True(plan[i].Value > 0 && plan[i].Value <= chunk, "tamanho do trecho (" + size + ")");
                    if (i < plan.Count - 1) T.Eq(chunk, plan[i].Value, "só o último é menor (" + size + ")");
                    next += plan[i].Value;
                }
                T.Eq(size, next, "cobre exatamente o arquivo (" + size + ")");
            }
            T.Eq(0, ServerCopy.Plan(0, chunk).Count, "arquivo vazio: nada a pedir");
            T.Throws<ArgumentException>(() => ServerCopy.Plan(10, 0), "trecho zero");
        }

        // O pedido segue o formato do SMB: chave (24), quantos trechos (4), reservado (4) e, por trecho, origem (8),
        // destino (8), tamanho (4) e reservado (4); cada trecho vai para a mesma posição no destino.
        public static void ServerCopy_Request_Layout()
        {
            var key = new byte[24];
            for (int i = 0; i < key.Length; i++) key[i] = (byte)(i + 1);
            List<KeyValuePair<long, int>> plan = ServerCopy.Plan(3L * 1024 * 1024 + 10, 1024 * 1024);
            byte[] req = ServerCopy.Request(key, plan, 1, 3);
            T.Eq(32 + 3 * 24, req.Length, "tamanho");
            for (int i = 0; i < 24; i++) T.Eq(key[i], req[i], "chave " + i);
            T.Eq(3u, BitConverter.ToUInt32(req, 24), "quantos trechos");
            T.Eq(0u, BitConverter.ToUInt32(req, 28), "reservado");
            for (int i = 0; i < 3; i++)
            {
                int at = 32 + i * 24;
                KeyValuePair<long, int> part = plan[1 + i];
                T.Eq(part.Key, BitConverter.ToInt64(req, at), "origem " + i);
                T.Eq(part.Key, BitConverter.ToInt64(req, at + 8), "destino " + i);
                T.Eq((uint)part.Value, BitConverter.ToUInt32(req, at + 16), "tamanho " + i);
                T.Eq(0u, BitConverter.ToUInt32(req, at + 20), "reservado " + i);
            }
            T.Eq(10u, BitConverter.ToUInt32(req, 32 + 2 * 24 + 16), "o último trecho é o resto");
            T.Throws<ArgumentException>(() => ServerCopy.Request(new byte[10], plan, 0, 1), "chave de tamanho errado");
        }

        // A resposta do servidor só é aceita com todos os trechos e todos os bytes; qualquer coisa a menos é recusa.
        public static void ServerCopy_Reply_OnlyCompleteIsAccepted()
        {
            Func<uint, uint, uint, byte[]> reply = (chunks, last, total) =>
            {
                var b = new byte[12];
                Buffer.BlockCopy(BitConverter.GetBytes(chunks), 0, b, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(last), 0, b, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(total), 0, b, 8, 4);
                return b;
            };
            long expected = 16L * 1024 * 1024;
            T.True(ServerCopy.Accepted(reply(16, 1024 * 1024, (uint)expected), 12, 16, expected), "completo");
            T.True(!ServerCopy.Accepted(reply(15, 1024 * 1024, (uint)expected), 12, 16, expected), "um trecho a menos");
            T.True(!ServerCopy.Accepted(reply(16, 1024 * 1024, (uint)expected - 1), 12, 16, expected), "um byte a menos");
            T.True(!ServerCopy.Accepted(reply(16, 1024 * 1024, (uint)expected), 11, 16, expected), "resposta curta");
            T.True(!ServerCopy.Accepted(reply(16, 1024 * 1024, (uint)expected), 0, 16, expected), "sem resposta");
            T.True(!ServerCopy.Accepted(new byte[4], 12, 16, expected), "buffer curto");
            T.True(!ServerCopy.Accepted(null, 12, 16, expected), "sem buffer");
        }

        // Disco local: o servidor não entra, e a cópia sai igual pelo caminho normal.
        public static void ServerCopy_LocalDisk_NotUsed()
        {
            string d = T.TempDir();
            FsLocation fs = FsLocation.Instance;
            string src = Path.Combine(d, "grande.bin"), dst = Path.Combine(d, "copia.bin");
            byte[] data = IoBytes((int)Tuning.ServerCopyMinBytes * 2 + 99, 8);
            File.WriteAllBytes(src, data);
            int before = ServerCopy.Used;
            Transfer.CopyFile(fs, fs.Stat(src), fs, dst, false, true, false, new PauseGate(), CancellationToken.None, null, null);
            T.Eq(before, ServerCopy.Used, "não houve cópia no servidor");
            T.True(IoSame(data, File.ReadAllBytes(dst)), "conteúdo igual");
            T.Eq(2, FsListAll(d).Count, "sem temporário");
        }

        // A pasta temporária vista pela rede do próprio PC (\\localhost\C$\...). null se o compartilhamento
        // administrativo não estiver acessível.
        static string ServerCopyLoopback(string local)
        {
            string root = Path.GetPathRoot(local);
            if (root == null || root.Length < 2 || root[1] != ':') return null;
            string unc = @"\\localhost\" + root[0] + "$" + local.Substring(2);
            try { return Directory.Exists(unc) ? unc : null; }
            catch (Exception) { return null; }
        }

        // Pela rede, de uma pasta para outra do mesmo servidor: quem copia é o servidor, e o resultado é o mesmo da
        // cópia normal, com e sem conferência, com progresso completo e sem temporário.
        public static void ServerCopy_Loopback_CopiesOnServer()
        {
            string d = T.TempDir();
            string net = ServerCopyLoopback(d);
            if (net == null)
            {
                Console.WriteLine("SKIP ServerCopy_Loopback_CopiesOnServer: \\\\localhost\\<unidade>$ inacessivel");
                return;
            }
            FsLocation fs = FsLocation.Instance;
            foreach (bool verify in new[] { false, true })
            {
                // tamanho com resto: o último trecho é menor que os outros, e há mais de um pedido ao servidor
                byte[] data = IoBytes(Tuning.ServerCopyChunk * Tuning.ServerCopyChunksPerRequest + Tuning.ServerCopyChunk * 3 + 4321, verify ? 11 : 12);
                string name = "grande" + verify + ".bin";
                File.WriteAllBytes(Path.Combine(d, name), data);
                string src = Path.Combine(net, name), dst = Path.Combine(net, "copia" + verify + ".bin");
                int before = ServerCopy.Used;
                long reported = 0;
                long total = Transfer.CopyFile(fs, fs.Stat(src), fs, dst, false, verify, false, new PauseGate(),
                    CancellationToken.None, delegate(int n) { reported += n; }, null);
                if (ServerCopy.Used == before)
                {
                    // o servidor recusou (SMB sem suporte, política): a cópia normal tem de ter dado certo mesmo assim
                    T.True(IoSame(data, File.ReadAllBytes(Path.Combine(d, "copia" + verify + ".bin"))), "recusado: conteúdo igual");
                    Console.WriteLine("SKIP ServerCopy_Loopback_CopiesOnServer: o servidor local recusou a copia no servidor");
                    return;
                }
                T.Eq(before + 1, ServerCopy.Used, "copiado no servidor (" + verify + ")");
                T.Eq((long)data.Length, total, "bytes copiados (" + verify + ")");
                T.Eq((long)data.Length, reported, "progresso (" + verify + ")");
                T.True(IoSame(data, File.ReadAllBytes(Path.Combine(d, "copia" + verify + ".bin"))), "conteúdo igual (" + verify + ")");
            }
            T.Eq(4, FsListAll(d).Count, "sem temporário");
        }

        // Da rede para o disco local: o servidor aceita dar a chave da origem, mas o destino recusa o pedido. O temporário
        // volta vazio e a cópia normal grava o arquivo inteiro, igual.
        public static void ServerCopy_Loopback_ToLocalDisk_FallsBack()
        {
            string d = T.TempDir();
            string net = ServerCopyLoopback(d);
            if (net == null)
            {
                Console.WriteLine("SKIP ServerCopy_Loopback_ToLocalDisk_FallsBack: \\\\localhost\\<unidade>$ inacessivel");
                return;
            }
            FsLocation fs = FsLocation.Instance;
            foreach (bool verify in new[] { false, true })
            {
                byte[] data = IoBytes(Tuning.ServerCopyChunk * 3 + 55, verify ? 21 : 22);
                string name = "grande" + verify + ".bin";
                File.WriteAllBytes(Path.Combine(d, name), data);
                string dst = Path.Combine(d, "copia" + verify + ".bin");
                int before = ServerCopy.Used;
                long total = Transfer.CopyFile(fs, fs.Stat(Path.Combine(net, name)), fs, dst, false, verify, false, new PauseGate(),
                    CancellationToken.None, null, null);
                T.Eq(before, ServerCopy.Used, "não houve cópia no servidor (" + verify + ")");
                T.Eq((long)data.Length, total, "bytes (" + verify + ")");
                T.True(IoSame(data, File.ReadAllBytes(dst)), "conteúdo igual (" + verify + ")");
            }
            T.Eq(4, FsListAll(d).Count, "sem temporário");
        }

        // Pela fila, copiar de uma pasta de rede para outra do mesmo servidor: o arquivo chega igual, vai para o diário
        // (o desfazer o encontra) e a origem fica intacta.
        public static void ServerCopy_Loopback_JobCopy()
        {
            string d = T.TempDir();
            string net = ServerCopyLoopback(d);
            if (net == null)
            {
                Console.WriteLine("SKIP ServerCopy_Loopback_JobCopy: \\\\localhost\\<unidade>$ inacessivel");
                return;
            }
            Directory.CreateDirectory(Path.Combine(d, "origem"));
            Directory.CreateDirectory(Path.Combine(d, "destino"));
            byte[] data = IoBytes(Tuning.ServerCopyChunk * 5 + 17, 13);
            File.WriteAllBytes(Path.Combine(d, @"origem\a.bin"), data);
            FsLocation fs = FsLocation.Instance;
            Job job = JobRunToEnd(JobCopy(fs, fs, Path.Combine(net, "destino"), Path.Combine(net, @"origem\a.bin")));
            T.Eq(0, job.PendingErrors.Count, "sem erros: " + JobErrorsText(job));
            T.True(IoSame(data, File.ReadAllBytes(Path.Combine(d, @"destino\a.bin"))), "chegou igual");
            T.True(IoSame(data, File.ReadAllBytes(Path.Combine(d, @"origem\a.bin"))), "origem intacta");
            T.Eq(1, job.Journal.Count, "no diário");
            T.Eq(4, Directory.GetFileSystemEntries(d, "*", SearchOption.AllDirectories).Length, "nada a mais");
        }
    }
}
