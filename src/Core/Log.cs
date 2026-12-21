using System;
using System.IO;
using System.Text;

namespace B.Explorer.Core
{
    // Registro de atividades. Nunca lança: uma cópia não pode falhar porque o registro não pôde ser gravado.
    public static class Log
    {
        static readonly object Sync = new object();

        public static string FilePath
        {
            get { return Path.Combine(Settings.Dir, "logs", "b-explorer.log"); }
        }

        public static void JobDone(Job j)
        {
            try
            {
                if (j == null) return;
                JobProgress p = j.Snapshot();
                Write(Join(j.Title, p.State.ToString(),
                    "copiados " + Format.Count(p.Copied),
                    "iguais " + Format.Count(p.Identical),
                    "conflitos " + Format.Count(p.Conflicts),
                    "erros " + Format.Count(p.Errors),
                    "atalhos pulados " + Format.Count(p.SkippedLinks),
                    Format.Speed(p.SpeedAvg),
                    Format.Eta(p.ElapsedSeconds).TrimStart('~')));
                if (p.NotDelivered > 0) Write(Join(j.Title, "não entregues pelo aparelho " + Format.Count(p.NotDelivered) + " (contados fora dos erros)"));
                foreach (string temp in p.TempsLeft) Write(Join(j.Title, "temporário que não pôde ser apagado: " + temp));
                Errors(j);
            }
            catch (Exception) { }
        }

        // Os erros do trabalho, uma linha por mensagem (na ordem em que apareceram), com quantos itens a tiveram e o
        // primeiro deles. Até ErrorKinds mensagens: o resto vira uma linha só.
        const int ErrorKinds = 30;

        static void Errors(Job j)
        {
            var order = new System.Collections.Generic.List<string>();
            var count = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
            var first = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ItemError e in j.PendingErrors)
            {
                string msg = e.Message ?? "";
                int n;
                if (!count.TryGetValue(msg, out n))
                {
                    order.Add(msg);
                    first[msg] = e.Source != null ? e.Source.Path : e.DestPath;
                }
                count[msg] = n + 1;
            }
            int rest = 0, restItems = 0;
            for (int i = 0; i < order.Count; i++)
            {
                string msg = order[i];
                if (i >= ErrorKinds)
                {
                    rest++;
                    restItems += count[msg];
                    continue;
                }
                Write(Join(j.Title, "erro (" + count[msg] + ")", msg, first[msg]));
            }
            if (rest > 0) Write(Join(j.Title, "erro (" + restItems + ")", "mais " + rest + " mensagens diferentes"));
        }

        public static void Info(string area, string msg)
        {
            Write(Join(area, msg));
        }

        public static void Error(string area, Exception ex)
        {
            string text = Describe(ex);
            Write(Join(area, "ERRO", text));
        }

        static string Describe(Exception ex)
        {
            if (ex == null) return "(sem detalhe)";
            var sb = new StringBuilder(ex.GetType().FullName + ": " + ex.Message);
            for (Exception inner = ex.InnerException; inner != null; inner = inner.InnerException)
                sb.Append(" <- ").Append(inner.GetType().FullName).Append(": ").Append(inner.Message);
            return sb.Append(' ').Append(ex.StackTrace).ToString();
        }

        static string Join(params string[] parts)
        {
            for (int i = 0; i < parts.Length; i++)
                parts[i] = (parts[i] ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            return string.Join(" | ", parts);
        }

        static void Write(string line)
        {
            try
            {
                string file = FilePath;
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | ";
                lock (Sync)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > Tuning.LogMaxBytes)
                    {
                        try
                        {
                            string old = file + ".old";
                            if (File.Exists(old)) File.Delete(old);
                            File.Move(file, old);
                        }
                        catch (Exception) { }   // .old em uso: segue anexando ao arquivo atual
                    }
                    File.AppendAllText(file, stamp + line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }
    }
}
