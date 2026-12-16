using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Threading;

namespace B.Explorer.Core
{
    // O índice do Windows (Windows Search): acha pelo conteúdo documentos que o programa não lê sozinho (Word, PDF,
    // e-mails...). Só responde pelo que está indexado; fora do índice a busca segue só com a leitura própria dos
    // arquivos de texto. Qualquer falha (serviço parado, pasta de rede) devolve null e a busca continua sem ele.
    public static class WinSearch
    {
        const string Connection = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

        // Os caminhos (sem diferenciar maiúsculas) dos arquivos dentro de root cujo conteúdo tem text, até max.
        public static HashSet<string> Find(string root, string text, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(text) || root.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            string scope = "file:" + root.TrimEnd('\\').Replace('\\', '/') + "/";
            string term = text.Replace("\"", " ").Replace("'", "''").Trim();
            if (term.Length == 0) return null;
            string sql = "SELECT TOP " + Tuning.ContentIndexMax + " System.ItemPathDisplay, System.ItemUrl FROM SYSTEMINDEX WHERE SCOPE='" +
                         scope.Replace("'", "''") + "' AND CONTAINS(*,'\"" + term + "\"')";
            var hits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var con = new OleDbConnection(Connection))
                using (var cmd = new OleDbCommand(sql, con))
                {
                    con.Open();
                    using (ct.Register(delegate { try { cmd.Cancel(); } catch (Exception) { } }))
                    using (OleDbDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            ct.ThrowIfCancellationRequested();
                            string url = r.IsDBNull(1) ? null : r.GetString(1);
                            string path = FromUrl(url);
                            if (path != null) hits.Add(path);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                Log.Info("Busca", "índice do Windows indisponível para o conteúdo: " + ex.Message);
                return null;
            }
            return hits;
        }

        // "file:C:/Pasta/a b.txt" → "C:\Pasta\a b.txt". O ItemUrl não codifica espaços nem acentos; outros esquemas
        // (e-mail, mapi:) ficam de fora.
        public static string FromUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
            string p = url.Substring(5).Replace('/', '\\');
            string bare = p.TrimStart('\\');
            if (bare.Length >= 2 && bare[1] == ':') return bare;   // "file:C:/..." e "file:///C:/..."
            return p.StartsWith(@"\\", StringComparison.Ordinal) ? p : null;   // rede: "file://servidor/..."
        }
    }
}
