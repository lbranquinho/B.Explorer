using B.Explorer.Core;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace B.Explorer.Tests
{
    static partial class Cases
    {
        // Os pedaços começam no cluster, só o último é arredondado, e juntos cobrem o arquivo inteiro sem buraco.
        public static void Clone_Plan_CoversTheFileAlignedToClusters()
        {
            const long cluster = 4096, max = 1L << 30;
            foreach (long size in new long[] { 1, 4095, 4096, 4097, max - 1, max, max + 1, 3 * max + 12345 })
            {
                List<KeyValuePair<long, long>> plan = BlockClone.Plan(size, cluster, max);
                long next = 0;
                for (int i = 0; i < plan.Count; i++)
                {
                    T.Eq(next, plan[i].Key, "sem buraco (" + size + ")");
                    T.Eq(0L, plan[i].Key % cluster, "começa no cluster (" + size + ")");
                    T.Eq(0L, plan[i].Value % cluster, "tamanho em clusters (" + size + ")");
                    T.True(plan[i].Value <= max, "nunca maior que o máximo (" + size + ")");
                    if (i < plan.Count - 1) T.Eq(max, plan[i].Value, "só o último é menor (" + size + ")");
                    next += plan[i].Value;
                }
                T.True(next >= size && next - size < cluster, "cobre o arquivo e passa menos de um cluster (" + size + ")");
            }
            T.Eq(0, BlockClone.Plan(0, cluster, max).Count, "arquivo vazio: nada a clonar");
            // um máximo que não é múltiplo do cluster desce até o múltiplo
            List<KeyValuePair<long, long>> odd = BlockClone.Plan(10000, 4096, 9000);
            T.Eq(8192L, odd[0].Value, "máximo alinhado");
        }

        // Num volume sem clonagem (NTFS) a cópia segue pelo caminho normal e fica igual, com e sem conferência.
        public static void Clone_NotSupported_FallsBackToNormalCopy()
        {
            string d = T.TempDir();
            FsLocation fs = FsLocation.Instance;
            foreach (bool verify in new[] { false, true })
            {
                string src = Path.Combine(d, "grande" + verify + ".bin"), dst = Path.Combine(d, "copia" + verify + ".bin");
                byte[] data = IoBytes((int)Tuning.CloneMinBytes * 3 + 777, verify ? 5 : 6);
                File.WriteAllBytes(src, data);
                long reported = 0;
                long total = Transfer.CopyFile(fs, fs.Stat(src), fs, dst, false, verify, false, new PauseGate(),
                    CancellationToken.None, delegate(int n) { reported += n; }, null);
                T.Eq((long)data.Length, total, "bytes copiados");
                T.Eq((long)data.Length, reported, "progresso");
                T.True(IoSame(data, File.ReadAllBytes(dst)), "conteúdo igual");
            }
            T.Eq(4, FsListAll(d).Count, "sem temporário");
        }
    }
}
