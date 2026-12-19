using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace B.Explorer.Core
{
    // Cópia por clonagem de blocos (ReFS, Dev Drive): o destino passa a apontar para os mesmos blocos da origem, sem ler
    // nem gravar os dados; cada lado ganha a sua cópia só quando um deles for alterado. Só no mesmo volume, e só num que
    // diga ao Windows que sabe fazer isso. Qualquer recusa do sistema devolve false com o destino vazio de novo, e a
    // cópia segue pelo caminho normal: nunca é a clonagem que decide se o arquivo é copiado.
    internal static class BlockClone
    {
        const uint FILE_SUPPORTS_BLOCK_REFCOUNTING = 0x08000000;
        const uint FILE_ATTRIBUTE_SPARSE_FILE = 0x200;
        const uint FSCTL_DUPLICATE_EXTENTS_TO_FILE = 0x00098344;
        const uint FSCTL_GET_INTEGRITY_INFORMATION = 0x0009027C;
        const uint FSCTL_SET_INTEGRITY_INFORMATION = 0x0009C280;
        const long MaxChunk = 1L << 30;   // um pedido clona no máximo isto (o sistema recusa 4 GB ou mais de uma vez)

        // O que conferir depois de clonar: o começo e o fim de cada lado (pega um pedaço que ficou de fora).
        const int SampleBytes = 64 * 1024;

        // Os pedaços a clonar: começam em múltiplo do cluster; o último é arredondado até o cluster (o sistema aceita
        // passar do fim do arquivo, que já tem o tamanho certo). Juntos cobrem [0, size).
        internal static List<KeyValuePair<long, long>> Plan(long size, long cluster, long maxChunk)
        {
            if (cluster <= 0 || maxChunk < cluster) throw new ArgumentException("cluster");
            long chunk = maxChunk - maxChunk % cluster;
            var list = new List<KeyValuePair<long, long>>();
            for (long at = 0; at < size; at += chunk)
            {
                long left = size - at;
                long count = left >= chunk ? chunk : (left + cluster - 1) / cluster * cluster;
                list.Add(new KeyValuePair<long, long>(at, count));
            }
            return list;
        }

        // Os dois handles podem ser clonados um no outro? (mesmo volume, volume que conta referências de blocos, origem
        // não esparsa). cluster: o tamanho do cluster do volume.
        static bool CanClone(SafeFileHandle src, SafeFileHandle dst, out uint cluster)
        {
            cluster = 0;
            uint srcSerial, dstSerial, flags, max;
            if (!GetVolumeInformationByHandleW(src, IntPtr.Zero, 0, out srcSerial, out max, out flags, IntPtr.Zero, 0)) return false;
            if ((flags & FILE_SUPPORTS_BLOCK_REFCOUNTING) == 0) return false;
            if (!GetVolumeInformationByHandleW(dst, IntPtr.Zero, 0, out dstSerial, out max, out flags, IntPtr.Zero, 0)) return false;
            if (srcSerial != dstSerial) return false;
            Native.BY_HANDLE_FILE_INFORMATION info;
            if (!Native.GetFileInformationByHandle(src, out info)) return false;
            if ((info.dwFileAttributes & FILE_ATTRIBUTE_SPARSE_FILE) != 0) return false;   // pediria o destino esparso
            INTEGRITY si, di;
            if (!GetIntegrity(src, out si) || !GetIntegrity(dst, out di) || si.ClusterSizeInBytes == 0) return false;
            // origem e destino precisam da mesma soma de verificação dos dados
            if (si.ChecksumAlgorithm != di.ChecksumAlgorithm && !SetIntegrity(dst, si)) return false;
            cluster = si.ClusterSizeInBytes;
            return true;
        }

        // Clona src (do começo, size bytes) no destino ainda vazio. done recebe os bytes de cada pedaço. true: o destino
        // tem o tamanho e o conteúdo da origem (amostras conferidas). false: nada foi clonado e o destino ficou vazio, sem
        // erro para quem chamou. Cancelar lança OperationCanceledException (o destino é descartado por quem chamou).
        internal static bool Try(SafeFileHandle src, string srcPath, SafeFileHandle dst, string dstPath, long size,
                                 PauseGate gate, CancellationToken ct, Action<long> done)
        {
            if (size <= 0) return false;
            uint cluster;
            try
            {
                if (!CanClone(src, dst, out cluster)) return false;
            }
            catch (Exception) { return false; }
            bool ok = false;
            try
            {
                long length = size;
                if (!Native.SetFileInformationByHandle(dst, Native.FileEndOfFileInfo, ref length, sizeof(long))) return false;
                foreach (KeyValuePair<long, long> part in Plan(size, cluster, MaxChunk))
                {
                    gate.Wait(ct);
                    ct.ThrowIfCancellationRequested();
                    var d = new DUPLICATE_EXTENTS_DATA { FileHandle = src.DangerousGetHandle(), SourceFileOffset = part.Key, TargetFileOffset = part.Key, ByteCount = part.Value };
                    uint r;
                    if (!DeviceIoControl(dst, FSCTL_DUPLICATE_EXTENTS_TO_FILE, ref d, Marshal.SizeOf(d), IntPtr.Zero, 0, out r, IntPtr.Zero)) return false;
                    if (done != null) done(Math.Min(part.Value, size - part.Key));
                }
                if (!SamplesMatch(srcPath, dstPath, size)) return false;
                ok = true;
                return true;
            }
            finally
            {
                if (!ok)
                {
                    long zero = 0;   // devolve o destino vazio: a cópia normal grava do começo
                    if (!Native.SetFileInformationByHandle(dst, Native.FileEndOfFileInfo, ref zero, sizeof(long)))
                        throw Native.LastError(dstPath);
                }
            }
        }

        // O começo e o fim dos dois arquivos são iguais (e o destino tem o tamanho certo). Também usado por ServerCopy.
        internal static bool SamplesMatch(string srcPath, string dstPath, long size)
        {
            try
            {
                using (var s = new FileStream(PathUtil.Long(srcPath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var d = new FileStream(PathUtil.Long(dstPath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (d.Length != size || s.Length != size) return false;
                    int n = (int)Math.Min(SampleBytes, size);
                    if (!Same(s, d, 0, n)) return false;
                    return size <= n || Same(s, d, size - n, n);
                }
            }
            catch (Exception) { return false; }
        }

        static bool Same(FileStream a, FileStream b, long at, int n)
        {
            byte[] x = Read(a, at, n), y = Read(b, at, n);
            if (x == null || y == null) return false;
            for (int i = 0; i < n; i++) if (x[i] != y[i]) return false;
            return true;
        }

        static byte[] Read(FileStream f, long at, int n)
        {
            var buf = new byte[n];
            f.Position = at;
            int got = 0;
            while (got < n)
            {
                int k = f.Read(buf, got, n - got);
                if (k <= 0) return null;
                got += k;
            }
            return buf;
        }

        static bool GetIntegrity(SafeFileHandle h, out INTEGRITY info)
        {
            info = new INTEGRITY();
            uint r;
            return DeviceIoControl(h, FSCTL_GET_INTEGRITY_INFORMATION, IntPtr.Zero, 0, out info, Marshal.SizeOf(info), out r, IntPtr.Zero);
        }

        static bool SetIntegrity(SafeFileHandle h, INTEGRITY from)
        {
            var set = new SET_INTEGRITY { ChecksumAlgorithm = from.ChecksumAlgorithm, Flags = from.Flags };
            uint r;
            return DeviceIoControl(h, FSCTL_SET_INTEGRITY_INFORMATION, ref set, Marshal.SizeOf(set), IntPtr.Zero, 0, out r, IntPtr.Zero);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DUPLICATE_EXTENTS_DATA
        {
            public IntPtr FileHandle;
            public long SourceFileOffset, TargetFileOffset, ByteCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct INTEGRITY
        {
            public ushort ChecksumAlgorithm, Reserved;
            public uint Flags, ChecksumChunkSizeInBytes, ClusterSizeInBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SET_INTEGRITY
        {
            public ushort ChecksumAlgorithm, Reserved;
            public uint Flags;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetVolumeInformationByHandleW(SafeFileHandle h, IntPtr name, uint nameSize, out uint serial,
            out uint maxComponent, out uint flags, IntPtr fsName, uint fsNameSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, ref DUPLICATE_EXTENTS_DATA input, int inSize,
            IntPtr output, int outSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, int inSize,
            out INTEGRITY output, int outSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, ref SET_INTEGRITY input, int inSize,
            IntPtr output, int outSize, out uint returned, IntPtr overlapped);
    }
}
