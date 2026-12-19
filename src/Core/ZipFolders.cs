using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace B.Explorer.Core
{
    // Entrar num ZIP como numa pasta: "C:\x\fotos.zip\2026" lista o que há dentro, e copiar dali para o disco é uma
    // cópia comum (com fila, conflitos, desfazer). Só leitura: gravar, renomear e apagar dentro do ZIP são recusados com
    // um aviso. Abrir um arquivo de dentro extrai só ele para uma pasta temporária do programa e abre a cópia.
    public static class ZipFolders
    {
        public const string TextReadOnly = "O ZIP é só para leitura aqui: copie os arquivos para uma pasta para alterá-los.";
        public const string TextNoMove = "Mover para fora de um ZIP não apaga nada dele: use Copiar.";
        public const string TextNoProperties = "Propriedades não existem para um item de dentro do ZIP. Veja as do arquivo .zip.";
        public const string TextOpening = "Extraindo para abrir...";

        // O local é um ZIP (aberto para extrair ou navegado como pasta)?
        public static bool IsZip(ILocation loc) { return loc is ZipLocation || loc is Folder; }

        // O arquivo .zip de que o caminho faz parte ("C:\a.zip" ou "C:\a.zip\pasta\b.txt"), ou null. Só toca o disco
        // quando algum trecho do caminho termina em ".zip" (uma pasta pode ter esse nome: então não é ZIP).
        public static string ZipOf(string path)
        {
            if (string.IsNullOrEmpty(path) || DevicePath.Is(path)) return null;
            string p = path.TrimEnd('\\');
            int from = 0;
            while (true)
            {
                int at = p.IndexOf(".zip", from, StringComparison.OrdinalIgnoreCase);
                if (at < 0) return null;
                int end = at + 4;
                if (end == p.Length || p[end] == '\\')
                {
                    string candidate = p.Substring(0, end);
                    if (IsZipFile(candidate)) return candidate;
                }
                from = end;
            }
        }

        static bool IsZipFile(string path)
        {
            try
            {
                if (path.Length < 5 || path.IndexOf('\\') < 0) return false;
                uint a = GetFileAttributes(PathUtil.Long(path));
                return a != 0xFFFFFFFF && (a & 0x10) == 0;   // existe e não é pasta
            }
            catch (Exception) { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributes(string path);

        public static bool IsInside(string path)
        {
            return ZipOf(path) != null;
        }

        // Um .zip que o duplo clique abre como pasta (não um que já está dentro de outro ZIP).
        public static bool OpensAsFolder(Item it)
        {
            if (it == null || it.IsDir || it.Name == null || !it.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
            string path = it.Path;
            return path != null && !DevicePath.Is(path) && ZipOf(PathUtil.Parent(path)) == null;
        }

        static readonly Dictionary<string, Folder> _cache = new Dictionary<string, Folder>(StringComparer.OrdinalIgnoreCase);

        // O local do ZIP (um só por arquivo enquanto o programa roda; o índice é lido de novo quando o .zip muda).
        public static ILocation For(string zip)
        {
            lock (_cache)
            {
                Folder f;
                if (!_cache.TryGetValue(zip, out f))
                {
                    if (_cache.Count >= Tuning.ZipFoldersKept) _cache.Clear();   // os abertos seguem com quem já os tem
                    _cache[zip] = f = new Folder(zip);
                }
                return f;
            }
        }

        // ZipLocation aberto na primeira vez que alguém pede, fora da thread da interface (ler o índice pode demorar).
        sealed class Folder : ILocation, IPassEnd
        {
            readonly string _zip;
            ZipLocation _open;
            long _size;
            DateTime _modified;

            public Folder(string zip) { _zip = zip; }

            ZipLocation Get()
            {
                var fi = new FileInfo(PathUtil.Long(_zip));
                if (!fi.Exists) throw new FileNotFoundException("O arquivo ZIP não existe mais. (" + _zip + ")", _zip);
                lock (this)
                {
                    if (_open == null || fi.Length != _size || fi.LastWriteTimeUtc != _modified)
                    {
                        if (_open != null) _open.PassEnded();
                        _open = ZipLocation.Open(_zip);   // ZipRefusedException: senha, nome perigoso, grande demais
                        _size = fi.Length;
                        _modified = fi.LastWriteTimeUtc;
                    }
                    return _open;
                }
            }

            public void PassEnded()
            {
                ZipLocation z;
                lock (this) z = _open;
                if (z != null) z.PassEnded();
            }

            public void List(string dir, Action<IList<Item>> onChunk, CancellationToken ct) { Get().List(dir, onChunk, ct); }
            public Item Stat(string path) { return Get().Stat(path); }
            public IReader OpenRead(string path, long sizeHint, bool noCache, bool readAhead = false) { return Get().OpenRead(path, sizeHint, noCache, readAhead); }
            public IWriter OpenWrite(string finalPath, long sizeHint) { throw new IOException(TextReadOnly); }
            public void CreateDir(string path) { throw new IOException(TextReadOnly); }
            public void Rename(string path, string newPath) { throw new IOException(TextReadOnly); }
            public void DeletePermanent(string path) { throw new IOException(TextReadOnly); }
            public void DeletePermanent(string path, Action checkpoint, Action<string> deleted) { throw new IOException(TextReadOnly); }
            public void RemoveEmptyDir(string path) { throw new IOException(TextReadOnly); }
            public string FileId(string path) { return null; }
            public string RealPath(string path) { return Get().RealPath(path); }
            public bool CanRecycle(string path) { return false; }
            public IList<string> Recycle(IList<string> paths) { throw new IOException(TextReadOnly); }
            public void Restore(string token, string originalPath) { throw new IOException(TextReadOnly); }
            public long FreeSpace(string path) { return -1; }
            public bool SameVolume(string a, string b) { return false; }
            public string VolumeOf(string path) { return FsLocation.Instance.VolumeOf(_zip); }
            public string DeviceKey(string path) { return FsLocation.Instance.DeviceKey(_zip); }
            public DeviceKind KindOf(string path) { return FsLocation.Instance.KindOf(_zip); }
            public bool IsOnline(string path) { return FsLocation.Instance.IsOnline(_zip); }
        }

        // ---------------------------------------------------------------- abrir um arquivo de dentro

        // Extrai um arquivo de dentro do ZIP para %TEMP%\B.Explorer\zip\<n>\nome e devolve o caminho da cópia. Fora da
        // thread da interface. A cópia temporária é lida pelo programa que a abrir; mudanças nela não voltam ao ZIP.
        public static string ExtractForOpen(string path, CancellationToken ct)
        {
            string zip = ZipOf(path);
            if (zip == null) throw new FileNotFoundException("O arquivo não está dentro de um ZIP.", path);
            ILocation loc = For(zip);
            Item it = loc.Stat(path);
            if (it == null || it.IsDir) throw new FileNotFoundException("O arquivo não existe no ZIP. (" + path + ")", path);
            string root = Path.Combine(Path.GetTempPath(), "B.Explorer", "zip");
            string dir = Path.Combine(root, ((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(zip)).ToString("x8") + "-" +
                                            ((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(path)).ToString("x8"));
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, it.Name);
            var have = new FileInfo(target);
            if (have.Exists && have.Length == it.Size && have.LastWriteTimeUtc == it.ModifiedUtc) return target;   // já extraído, igual
            string temp = target + ".pg-parcial";
            Block b = BlockPool.Rent();
            try
            {
                using (IReader r = loc.OpenRead(path, it.Size, false))
                using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buf = new byte[b.Capacity];
                    int n;
                    while ((n = r.Read(b)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        Marshal.Copy(b.Ptr, buf, 0, n);
                        fs.Write(buf, 0, n);
                    }
                }
                if (File.Exists(target)) SetAside(target);   // pode ser a cópia que a pessoa editou: nunca some de vez
                File.Move(temp, target);
                try { File.SetLastWriteTimeUtc(target, it.ModifiedUtc); } catch (Exception) { }
            }
            catch
            {
                try { File.Delete(temp); } catch (Exception) { }
                throw;
            }
            finally
            {
                BlockPool.Return(b);
                if (loc is IPassEnd) ((IPassEnd)loc).PassEnded();
            }
            return target;
        }

        // Só para testes: recebe para onde foi a cópia antiga (o $R da Lixeira ou o nome novo ao lado).
        internal static Action<string> SetAsideDone;

        // Tira do caminho a cópia extraída antes, que pode ter sido editada e salva pela pessoa no programa que a abriu.
        // Vai para a Lixeira; onde não houver Lixeira, ou se ela recusar, fica ao lado com outro nome. Nunca é apagada de vez
        // por aqui. Devolve para onde foi (null: o próprio Windows perguntou e a pessoa aceitou apagar de vez).
        internal static string SetAside(string path)
        {
            return SetAside(path, RecycleBin.Supported(path));
        }

        internal static string SetAside(string path, bool useBin)
        {
            string where = null;
            bool moved = false;
            if (useBin)
            {
                try
                {
                    string token = RecycleBin.Send(new List<string> { path })[0];
                    if (token != RecycleBin.NotDeleted) { where = token; moved = true; }
                }
                catch (Exception ex) { Log.Error("ZIP", ex); }   // a Lixeira não aceitou: fica ao lado, logo abaixo
            }
            if (!moved)
            {
                string dir = Path.GetDirectoryName(path);
                string name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
                for (int n = 1; ; n++)
                {
                    where = Path.Combine(dir, name + (n == 1 ? " (editado)" : " (editado " + n + ")") + ext);
                    if (!File.Exists(where) && !Directory.Exists(where)) break;
                }
                File.Move(path, where);   // em uso: lança, e a cópia antiga continua onde estava
            }
            Log.Info("ZIP", "cópia extraída antes guardada em " + (where ?? "(fora do disco; o Windows pediu confirmação ou a Lixeira não devolveu o item)") + ": " + path);
            Action<string> done = SetAsideDone;
            if (done != null) done(where);
            return where;
        }
    }
}
