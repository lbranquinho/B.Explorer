using System;
using System.Collections.Generic;
using System.Text;

namespace B.Explorer.Core
{
    // O que a espiada (Espaço) mostra de um arquivo: o texto dele, ou a imagem que o Windows faz (foto, vídeo, PDF,
    // documento), ou só o ícone e os dados.
    public static class PreviewRules
    {
        public const int TextHeadBytes = 256 * 1024;   // o texto mostrado é só o começo do arquivo
        public const int SniffBytes = 8 * 1024;        // o que se lê para decidir se um arquivo sem extensão conhecida é texto
        public const long SniffMaxSize = 64L * 1024 * 1024;   // maior que isto e sem extensão de texto: não se lê para decidir

        public const string TextNothing = "Nada selecionado";
        public const string TextFolder = "Pasta";
        public const string TextCut = "\r\n\r\n… (mostrado só o começo do arquivo)";

        public enum Kind { Text, Picture }

        static readonly HashSet<string> TextExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".md", ".log", ".ini", ".cfg", ".conf", ".config", ".json", ".xml", ".yml", ".yaml", ".toml", ".csv", ".tsv",
            ".cs", ".vb", ".fs", ".c", ".h", ".cpp", ".hpp", ".cc", ".java", ".kt", ".go", ".rs", ".py", ".rb", ".php", ".pl", ".lua",
            ".js", ".mjs", ".ts", ".tsx", ".jsx", ".css", ".scss", ".less", ".html", ".htm", ".svg", ".sql", ".sh", ".bat", ".cmd",
            ".ps1", ".psm1", ".reg", ".gitignore", ".gitattributes", ".editorconfig", ".csproj", ".sln", ".props", ".targets",
            ".resx", ".manifest", ".nfo", ".srt", ".vtt", ".tex", ".rst", ".properties", ".gradle", ".dockerfile", ".env"
        };

        static readonly HashSet<string> PictureExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif", ".avif", ".jxr", ".dds",
            ".raw", ".cr2", ".nef", ".arw", ".dng", ".psd", ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg",
            ".pdf", ".docx", ".xlsx", ".pptx", ".doc", ".xls", ".ppt", ".odt", ".ods", ".odp", ".mp3", ".flac", ".m4a", ".exe",
            ".dll", ".lnk", ".url", ".zip", ".7z", ".rar", ".iso", ".msi"
        };

        // Pela extensão: Text, Picture, ou null (só olhando o começo do arquivo dá para saber).
        public static Kind? ByName(string name)
        {
            string ext = Extension(name);
            if (ext.Length == 0) return null;
            if (TextExt.Contains(ext)) return Kind.Text;
            if (PictureExt.Contains(ext)) return Kind.Picture;
            return null;
        }

        static string Extension(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int dot = name.LastIndexOf('.');
            return dot < 0 ? "" : name.Substring(dot);
        }

        // O começo de um arquivo parece texto: sem byte zero (a não ser em UTF-16 com marca) e com poucos caracteres de
        // controle fora de tabulação e quebra de linha.
        public static bool LooksText(byte[] data, int count)
        {
            if (count <= 0) return true;   // vazio: mostra vazio como texto
            if (HasUtf16Bom(data, count)) return true;
            int control = 0;
            for (int i = 0; i < count; i++)
            {
                byte b = data[i];
                if (b == 0) return false;
                if (b < 0x20 && b != 9 && b != 10 && b != 13 && b != 12 && b != 27) control++;
            }
            return control * 100 <= count;   // até 1% de controles (arquivos com um caractere estranho ou outro)
        }

        static bool HasUtf16Bom(byte[] d, int n)
        {
            return n >= 2 && ((d[0] == 0xFF && d[1] == 0xFE) || (d[0] == 0xFE && d[1] == 0xFF));
        }

        static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        // O texto dos bytes: pela marca (UTF-8, UTF-16); sem marca, UTF-8 se for válido, senão a página do Windows
        // (1252). truncated: o arquivo continua depois disto (o último caractere pode ter sido cortado no meio).
        public static string Decode(byte[] data, int count, bool truncated)
        {
            if (count <= 0) return "";
            string s;
            if (count >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) s = Encoding.UTF8.GetString(data, 3, count - 3);
            else if (count >= 2 && data[0] == 0xFF && data[1] == 0xFE) s = Encoding.Unicode.GetString(data, 2, (count - 2) & ~1);
            else if (count >= 2 && data[0] == 0xFE && data[1] == 0xFF) s = Encoding.BigEndianUnicode.GetString(data, 2, (count - 2) & ~1);
            else
            {
                int n = count;
                if (truncated) n = Utf8Boundary(data, count);   // não corta um caractere no meio
                try { s = StrictUtf8.GetString(data, 0, n); }
                catch (DecoderFallbackException) { s = Encoding.GetEncoding(1252).GetString(data, 0, count); }
            }
            s = s.Replace("\0", "");
            // a caixa de texto do Windows só quebra linha em \r\n
            if (s.IndexOf('\n') >= 0 && s.IndexOf("\r\n", StringComparison.Ordinal) < 0) s = s.Replace("\n", "\r\n");
            return truncated ? s + TextCut : s;
        }

        // Onde termina o último caractere UTF-8 inteiro dentro de count bytes.
        static int Utf8Boundary(byte[] d, int count)
        {
            int i = count - 1, back = 0;
            while (i >= 0 && back < 4 && (d[i] & 0xC0) == 0x80) { i--; back++; }
            if (i < 0) return count;
            byte lead = d[i];
            int need = lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : lead >= 0xC0 ? 2 : 1;
            return count - i >= need ? count : i;
        }

        // A linha de dados abaixo do nome.
        public static string Info(Item it)
        {
            if (it == null) return "";
            string when = it.ModifiedUtc == DateTime.MinValue ? "" : it.ModifiedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
            if (it.IsDir) return when.Length == 0 ? TextFolder : TextFolder + "  ·  " + when;
            return Format.Size(it.Size) + (when.Length == 0 ? "" : "  ·  " + when);
        }
    }
}
