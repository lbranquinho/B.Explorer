using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace B.Explorer.Core
{
    // Cópia feita pelo próprio servidor (SMB 2 ou mais novo): quando origem e destino estão em pastas de rede do mesmo
    // servidor, o PC só pede "copie estes trechos de lá para cá" e os dados não passam pela rede até o PC. É o mesmo
    // pedido que o CopyFileEx do Windows usa. Só no temporário ainda vazio, e qualquer recusa (pasta local, outro
    // servidor, servidor antigo, Samba sem suporte) devolve false com o temporário vazio de novo: a cópia segue pelo
    // caminho normal, e nunca é esta função que decide se o arquivo é copiado.
    internal static class ServerCopy
    {
        const uint FSCTL_SRV_REQUEST_RESUME_KEY = 0x00140078;
        const uint FSCTL_SRV_COPYCHUNK_WRITE = 0x001480F2;   // a versão que exige só gravação no destino
        const int KeySize = 24;          // a chave que o servidor dá para a origem aberta
        const int KeyReplySize = 32;     // chave + tamanho do contexto (0) + alinhamento
        const int HeaderSize = 32;       // chave + quantos trechos + reservado
        const int ChunkEntrySize = 24;   // origem (8) + destino (8) + tamanho (4) + reservado (4)
        const int ReplySize = 12;        // trechos gravados, bytes do último trecho, total gravado

        static int _used;

        // Quantas cópias terminaram no servidor desde que o programa abriu (para os testes).
        internal static int Used { get { return Volatile.Read(ref _used); } }

        // Os trechos a pedir: [início, tamanho), cada um de no máximo chunk bytes; juntos cobrem [0, size) sem buraco.
        internal static List<KeyValuePair<long, int>> Plan(long size, int chunk)
        {
            if (chunk <= 0) throw new ArgumentException("chunk");
            var list = new List<KeyValuePair<long, int>>();
            for (long at = 0; at < size; at += chunk)
                list.Add(new KeyValuePair<long, int>(at, (int)Math.Min(chunk, size - at)));
            return list;
        }

        // O pedido de um lote: a chave da origem e os trechos [from, from + count) do plano, cada um gravado na mesma
        // posição do destino.
        internal static byte[] Request(byte[] key, List<KeyValuePair<long, int>> plan, int from, int count)
        {
            if (key == null || key.Length != KeySize) throw new ArgumentException("key");
            var buf = new byte[HeaderSize + count * ChunkEntrySize];
            Buffer.BlockCopy(key, 0, buf, 0, KeySize);
            Put(buf, KeySize, BitConverter.GetBytes((uint)count));
            for (int i = 0; i < count; i++)
            {
                int at = HeaderSize + i * ChunkEntrySize;
                KeyValuePair<long, int> part = plan[from + i];
                Put(buf, at, BitConverter.GetBytes(part.Key));        // na origem
                Put(buf, at + 8, BitConverter.GetBytes(part.Key));    // no destino
                Put(buf, at + 16, BitConverter.GetBytes((uint)part.Value));
            }
            return buf;
        }

        // A resposta do servidor a um lote: só vale se ele diz que gravou todos os trechos e todos os bytes pedidos.
        // Menos que isso é recusa (nada de cópia cortada). returned: quantos bytes de resposta vieram.
        internal static bool Accepted(byte[] reply, uint returned, int count, long expected)
        {
            if (reply == null || reply.Length < ReplySize || returned < ReplySize) return false;
            return BitConverter.ToUInt32(reply, 0) == (uint)count && BitConverter.ToUInt32(reply, 8) == (ulong)expected;
        }

        static void Put(byte[] buf, int at, byte[] value)
        {
            Buffer.BlockCopy(value, 0, buf, at, value.Length);
        }

        // Copia src (do começo, size bytes) no destino ainda vazio pelo servidor. done recebe os bytes de cada lote.
        // true: o destino tem o tamanho e o conteúdo da origem (amostras conferidas). false: nada foi copiado e o destino
        // ficou vazio, sem erro para quem chamou. Cancelar lança OperationCanceledException (o destino é descartado por
        // quem chamou). Os dois handles precisam ser síncronos (sem FILE_FLAG_OVERLAPPED).
        internal static bool Try(SafeFileHandle src, string srcPath, SafeFileHandle dst, string dstPath, long size,
                                 PauseGate gate, CancellationToken ct, Action<long> done)
        {
            if (size <= 0) return false;
            byte[] key;
            try { key = ResumeKey(src); }
            catch (Exception) { return false; }
            if (key == null) return false;   // a origem não está numa pasta de rede que saiba fazer isso
            bool ok = false, touched = false;
            try
            {
                List<KeyValuePair<long, int>> plan = Plan(size, Tuning.ServerCopyChunk);
                var reply = new byte[ReplySize];
                for (int from = 0; from < plan.Count; from += Tuning.ServerCopyChunksPerRequest)
                {
                    gate.Wait(ct);
                    ct.ThrowIfCancellationRequested();
                    int count = Math.Min(Tuning.ServerCopyChunksPerRequest, plan.Count - from);
                    long expected = 0;
                    for (int i = 0; i < count; i++) expected += plan[from + i].Value;
                    byte[] request = Request(key, plan, from, count);
                    uint r;
                    touched = true;   // mesmo recusado, o servidor pode ter gravado parte do lote
                    if (!DeviceIoControl(dst, FSCTL_SRV_COPYCHUNK_WRITE, request, request.Length, reply, ReplySize, out r, IntPtr.Zero))
                        return false;
                    if (!Accepted(reply, r, count, expected)) return false;
                    if (done != null) done(expected);
                }
                if (!BlockClone.SamplesMatch(srcPath, dstPath, size)) return false;
                ok = true;
                Interlocked.Increment(ref _used);
                return true;
            }
            finally
            {
                if (!ok && touched)
                {
                    long zero = 0;   // devolve o destino vazio: a cópia normal grava do começo
                    if (!Native.SetFileInformationByHandle(dst, Native.FileEndOfFileInfo, ref zero, sizeof(long)))
                        throw Native.LastError(dstPath);
                }
            }
        }

        // A chave com que o servidor reconhece a origem aberta; null se o sistema de arquivos não souber dar uma
        // (disco local, pasta de rede sem suporte).
        static byte[] ResumeKey(SafeFileHandle src)
        {
            var reply = new byte[KeyReplySize];
            uint r;
            if (!DeviceIoControl(src, FSCTL_SRV_REQUEST_RESUME_KEY, null, 0, reply, KeyReplySize, out r, IntPtr.Zero)) return null;
            if (r < KeySize) return null;
            var key = new byte[KeySize];
            Buffer.BlockCopy(reply, 0, key, 0, KeySize);
            return key;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inSize,
            byte[] output, int outSize, out uint returned, IntPtr overlapped);
    }
}
