using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace B.Explorer.Core
{
    // Os filtros que a busca aceita junto com o nome, como no Explorer:
    //   tamanho:>10mb   tamanho:<500kb   tamanho:vazio          (size:)
    //   data:hoje  data:ontem  data:semana  data:mes  data:ano  data:2026  data:>01/03/2026  data:<2026-01-31   (date:, modificado:)
    //   tipo:imagem  tipo:video  tipo:musica  tipo:documento  tipo:compactado  tipo:codigo  tipo:pasta  tipo:arquivo
    //   tipo:pdf,docx  ext:jpg                                  (type:, ext:)
    //   conteudo:"texto procurado"                              (content:, texto:)
    // Um termo com valor entre aspas pode ter espaços. O que não é filtro é o nome, com as regras de sempre.
    public sealed class SearchFilter
    {
        public long? SizeMin, SizeMax;         // em bytes, inclusive
        public DateTime? FromUtc, ToUtc;       // data de modificação: FromUtc <= d < ToUtc
        public bool? Folders;                  // true: só pastas; false: só arquivos
        public HashSet<string> Exts;           // extensões sem ponto, minúsculas
        public string Content;                 // como foi digitado
        string _contentFolded;

        public bool Any { get { return SizeMin.HasValue || SizeMax.HasValue || FromUtc.HasValue || ToUtc.HasValue || Folders.HasValue || Exts != null || Content != null; } }

        // Pastas achadas pelo índice do Windows para o conteúdo (documentos que não são texto puro: Word, PDF...).
        // Preenchido por PrepareContent antes de a busca andar; caminhos sem diferenciar maiúsculas.
        internal HashSet<string> IndexHits;

        public const string TextBadFilter = "Filtro que não entendi: ";
        public const string TextFilterHelp = "Filtros: tamanho:>10mb · data:semana · tipo:imagem · conteudo:\"texto\"";

        static readonly string[] SizeKeys = { "tamanho", "size" };
        static readonly string[] DateKeys = { "data", "date", "modificado", "modified" };
        static readonly string[] TypeKeys = { "tipo", "type", "kind", "ext" };
        static readonly string[] ContentKeys = { "conteudo", "content", "texto", "text" };

        static readonly Dictionary<string, string[]> Kinds = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "imagem", new[] { "jpg", "jpeg", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "ico", "svg", "raw", "cr2", "nef", "arw", "dng", "psd", "avif", "jfif" } },
            { "video", new[] { "mp4", "mkv", "avi", "mov", "wmv", "webm", "m4v", "mpg", "mpeg", "flv", "3gp", "ts", "m2ts", "vob" } },
            { "musica", new[] { "mp3", "wav", "flac", "aac", "m4a", "ogg", "wma", "opus", "aiff", "alac", "mid", "midi" } },
            { "documento", new[] { "pdf", "doc", "docx", "odt", "rtf", "txt", "md", "xls", "xlsx", "ods", "csv", "ppt", "pptx", "odp", "epub" } },
            { "compactado", new[] { "zip", "rar", "7z", "tar", "gz", "bz2", "xz", "zst", "cab", "iso", "tgz" } },
            { "codigo", new[] { "cs", "js", "ts", "tsx", "jsx", "py", "java", "c", "cpp", "h", "hpp", "go", "rs", "rb", "php", "html", "css", "json", "xml", "yml", "yaml", "sql", "sh", "ps1", "bat", "cmd", "kt", "swift", "lua" } },
            { "programa", new[] { "exe", "msi", "bat", "cmd", "ps1", "appx", "msix" } },
        };

        static readonly Dictionary<string, string> KindAlias = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "imagem", "imagem" }, { "imagens", "imagem" }, { "foto", "imagem" }, { "fotos", "imagem" }, { "image", "imagem" }, { "picture", "imagem" },
            { "video", "video" }, { "videos", "video" }, { "filme", "video" }, { "movie", "video" },
            { "musica", "musica" }, { "musicas", "musica" }, { "audio", "musica" }, { "music", "musica" },
            { "documento", "documento" }, { "documentos", "documento" }, { "doc", "documento" }, { "document", "documento" },
            { "compactado", "compactado" }, { "compactados", "compactado" }, { "arquivo-compactado", "compactado" }, { "archive", "compactado" },
            { "codigo", "codigo" }, { "code", "codigo" },
            { "programa", "programa" }, { "programas", "programa" }, { "app", "programa" },
        };

        // ---------------------------------------------------------------- leitura do texto

        // Separa do texto os termos de filtro. rest: o que sobra (o nome), sem os filtros. null em filter quando não há
        // nenhum. Devolve false com error quando um filtro conhecido tem valor que não serve.
        public static bool Split(string text, DateTime nowLocal, out string rest, out SearchFilter filter, out string error)
        {
            rest = text ?? "";
            filter = null;
            error = null;
            var keep = new StringBuilder();
            var f = new SearchFilter();
            int i = 0;
            string s = rest;
            while (i < s.Length)
            {
                if (char.IsWhiteSpace(s[i])) { keep.Append(s[i]); i++; continue; }
                int start = i;
                // o termo vai até o próximo espaço fora de aspas
                bool quoted = false;
                while (i < s.Length && (quoted || !char.IsWhiteSpace(s[i])))
                {
                    if (s[i] == '"') quoted = !quoted;
                    i++;
                }
                string token = s.Substring(start, i - start);
                int colon = token.IndexOf(':');
                string key = colon > 0 ? ListModel.Fold(token.Substring(0, colon)) : null;
                if (key == null || !Known(key)) { keep.Append(token); continue; }
                string value = token.Substring(colon + 1).Trim();
                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"') value = value.Substring(1, value.Length - 2);
                else if (value.IndexOf('"') >= 0) value = value.Replace("\"", "");
                if (!f.Take(key, value, nowLocal))
                {
                    error = TextBadFilter + token;
                    return false;
                }
            }
            rest = keep.ToString().Trim();
            if (f.Any) filter = f;
            return true;
        }

        static bool Known(string key)
        {
            return Array.IndexOf(SizeKeys, key) >= 0 || Array.IndexOf(DateKeys, key) >= 0 || Array.IndexOf(TypeKeys, key) >= 0 || Array.IndexOf(ContentKeys, key) >= 0;
        }

        bool Take(string key, string value, DateTime nowLocal)
        {
            if (value.Length == 0) return false;
            if (Array.IndexOf(SizeKeys, key) >= 0) return TakeSize(value);
            if (Array.IndexOf(DateKeys, key) >= 0) return TakeDate(value, nowLocal);
            if (Array.IndexOf(TypeKeys, key) >= 0) return TakeType(value, key == "ext");
            Content = value;
            _contentFolded = ListModel.Fold(value);
            return true;
        }

        bool TakeSize(string v)
        {
            v = v.ToLowerInvariant();
            if (v == "vazio" || v == "empty") { SizeMin = 0; SizeMax = 0; Folders = Folders ?? false; return true; }
            string op = "";
            while (v.Length > 0 && (v[0] == '>' || v[0] == '<' || v[0] == '=')) { op += v[0]; v = v.Substring(1); }
            long bytes;
            if (!ParseBytes(v, out bytes)) return false;
            switch (op)
            {
                case ">": SizeMin = bytes + 1; break;
                case ">=": case "": SizeMin = bytes; break;
                case "<": SizeMax = bytes - 1; break;
                case "<=": SizeMax = bytes; break;
                case "=": SizeMin = bytes; SizeMax = bytes; break;
                default: return false;
            }
            if (Folders == null) Folders = false;   // pasta não tem tamanho conhecido aqui
            return true;
        }

        internal static bool ParseBytes(string v, out long bytes)
        {
            bytes = 0;
            int i = 0;
            while (i < v.Length && (char.IsDigit(v[i]) || v[i] == ',' || v[i] == '.')) i++;
            if (i == 0) return false;
            double n;
            if (!double.TryParse(v.Substring(0, i).Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)) return false;
            string unit = v.Substring(i).Trim();
            double mul;
            switch (unit)
            {
                case "": case "b": mul = 1; break;
                case "k": case "kb": mul = 1024; break;
                case "m": case "mb": mul = 1024.0 * 1024; break;
                case "g": case "gb": mul = 1024.0 * 1024 * 1024; break;
                case "t": case "tb": mul = 1024.0 * 1024 * 1024 * 1024; break;
                default: return false;
            }
            double b = n * mul;
            if (b > long.MaxValue / 2) return false;
            bytes = (long)Math.Round(b);
            return true;
        }

        bool TakeDate(string v, DateTime nowLocal)
        {
            string w = ListModel.Fold(v);
            DateTime today = nowLocal.Date;
            DateTime from, to;
            switch (w)
            {
                case "hoje": case "today": from = today; to = today.AddDays(1); break;
                case "ontem": case "yesterday": from = today.AddDays(-1); to = today; break;
                case "semana": case "week": from = today.AddDays(-6); to = today.AddDays(1); break;
                case "mes": case "month": from = today.AddDays(-29); to = today.AddDays(1); break;
                case "ano": case "year": from = today.AddDays(-364); to = today.AddDays(1); break;
                default:
                    string op = "";
                    while (w.Length > 0 && (w[0] == '>' || w[0] == '<' || w[0] == '=')) { op += w[0]; w = w.Substring(1); }
                    DateTime d0, d1;
                    if (!ParseDay(w, out d0, out d1)) return false;
                    switch (op)
                    {
                        case "": case "=": from = d0; to = d1; break;
                        case ">": FromUtc = d1.ToUniversalTime(); return true;
                        case ">=": FromUtc = d0.ToUniversalTime(); return true;
                        case "<": ToUtc = d0.ToUniversalTime(); return true;
                        case "<=": ToUtc = d1.ToUniversalTime(); return true;
                        default: return false;
                    }
                    break;
            }
            FromUtc = DateTime.SpecifyKind(from, DateTimeKind.Local).ToUniversalTime();
            ToUtc = DateTime.SpecifyKind(to, DateTimeKind.Local).ToUniversalTime();
            return true;
        }

        // Um dia (31/12/2026, 2026-12-31), um mês (12/2026, 2026-12) ou um ano (2026): o começo e o fim (exclusivo), hora local.
        static bool ParseDay(string w, out DateTime from, out DateTime to)
        {
            from = to = DateTime.MinValue;
            var ci = CultureInfo.InvariantCulture;
            DateTime d;
            if (DateTime.TryParseExact(w, new[] { "d/M/yyyy", "dd/MM/yyyy", "yyyy-M-d", "yyyy-MM-dd" }, ci, DateTimeStyles.None, out d))
            {
                from = DateTime.SpecifyKind(d.Date, DateTimeKind.Local); to = from.AddDays(1); return true;
            }
            if (DateTime.TryParseExact(w, new[] { "M/yyyy", "MM/yyyy", "yyyy-M", "yyyy-MM" }, ci, DateTimeStyles.None, out d))
            {
                from = DateTime.SpecifyKind(new DateTime(d.Year, d.Month, 1), DateTimeKind.Local); to = from.AddMonths(1); return true;
            }
            int y;
            if (w.Length == 4 && int.TryParse(w, NumberStyles.None, ci, out y) && y >= 1601 && y <= 9998)
            {
                from = DateTime.SpecifyKind(new DateTime(y, 1, 1), DateTimeKind.Local); to = from.AddYears(1); return true;
            }
            return false;
        }

        bool TakeType(string v, bool extOnly)
        {
            foreach (string part0 in v.Split(','))
            {
                string part = ListModel.Fold(part0.Trim()).TrimStart('*').TrimStart('.');
                if (part.Length == 0) return false;
                if (!extOnly && (part == "pasta" || part == "pastas" || part == "folder"))
                {
                    if (Folders == false) return false;
                    Folders = true; continue;
                }
                if (!extOnly && (part == "arquivo" || part == "arquivos" || part == "file"))
                {
                    if (Folders == true) return false;
                    Folders = false; continue;
                }
                string kind;
                if (Exts == null) Exts = new HashSet<string>(StringComparer.Ordinal);
                if (!extOnly && KindAlias.TryGetValue(part, out kind)) Exts.UnionWith(Kinds[kind]);
                else if (part.IndexOfAny(new[] { '\\', '/', ':', '<', '>', '|', '*', '?' }) >= 0) return false;
                else Exts.Add(part);
            }
            if (Exts != null && Folders == null) Folders = false;
            return true;
        }

        // ---------------------------------------------------------------- conferência

        // Tudo menos o conteúdo (que lê o arquivo): barato, roda antes.
        public bool MatchesCheap(Item it)
        {
            if (Folders.HasValue && it.IsDir != Folders.Value) return false;
            if (!it.IsDir)
            {
                if (SizeMin.HasValue && it.Size < SizeMin.Value) return false;
                if (SizeMax.HasValue && it.Size > SizeMax.Value) return false;
                if (Exts != null)
                {
                    string name = it.Name ?? "";
                    int dot = name.LastIndexOf('.');
                    if (dot < 0 || dot == name.Length - 1) return false;
                    if (!Exts.Contains(ListModel.Fold(name.Substring(dot + 1)))) return false;
                }
            }
            if (FromUtc.HasValue && it.ModifiedUtc < FromUtc.Value) return false;
            if (ToUtc.HasValue && it.ModifiedUtc >= ToUtc.Value) return false;
            return true;
        }

        public bool Matches(Item it, CancellationToken ct)
        {
            if (it == null || !MatchesCheap(it)) return false;
            if (Content == null) return true;
            if (it.IsDir) return false;
            HashSet<string> idx = IndexHits;
            if (idx != null && it.Path != null && idx.Contains(it.Path)) return true;
            return ContentHas(it, ct);
        }

        // O próprio programa lê arquivos de texto (até Tuning.ContentScanMaxBytes) procurando o texto, sem diferenciar
        // maiúsculas nem acentos. Documentos que não são texto puro (Word, PDF) só pelo índice do Windows.
        bool ContentHas(Item it, CancellationToken ct)
        {
            if (it.Size <= 0 || it.Size > Tuning.ContentScanMaxBytes || (it.Flags & ItemFlags.CloudOnly) != 0) return false;
            PreviewRules.Kind? kind = PreviewRules.ByName(it.Name);
            if (kind == PreviewRules.Kind.Picture) return false;
            string path = it.Path;
            if (string.IsNullOrEmpty(path) || DevicePath.Is(path)) return false;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                {
                    int chunk = Tuning.ContentChunkBytes, overlap = Math.Min(chunk / 2, Math.Max(16, _contentFolded.Length * 4));
                    var buf = new byte[chunk + overlap];
                    int have = 0;
                    bool first = true;
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        int n = fs.Read(buf, have, buf.Length - have);
                        int total = have + n;
                        if (total == 0) return false;
                        if (first)
                        {
                            first = false;
                            if (kind == null && !PreviewRules.LooksText(buf, Math.Min(total, PreviewRules.SniffBytes))) return false;
                        }
                        string text = ListModel.Fold(PreviewRules.Decode(buf, total, false));
                        if (text.IndexOf(_contentFolded, StringComparison.Ordinal) >= 0) return true;
                        if (n == 0) return false;
                        // guarda o fim para um texto que atravesse a divisa de dois pedaços
                        int keep = Math.Min(overlap, total);
                        Buffer.BlockCopy(buf, total - keep, buf, 0, keep);
                        have = keep;
                        if (have >= buf.Length) return false;
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return false; }   // sem acesso, em uso exclusivo, sumiu: não casa
        }
    }
}
