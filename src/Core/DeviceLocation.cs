using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace B.Explorer.Core
{
    // Um celular (ou câmera) ligado por cabo, visto como um local: lista, lê, cria pasta e grava quando o aparelho deixa.
    // O aparelho só conhece identificadores de objeto; os caminhos daqui são pelos nomes, e cada pasta listada guarda o
    // nome → identificador. Dois objetos com o mesmo nome na mesma pasta (o aparelho permite) aparecem como "nome" e
    // "nome (2)", sempre na mesma ordem (a dos identificadores).
    // O que o aparelho não tem: identidade de arquivo, Lixeira, renomear e data exata na gravação. Por isso mover fica
    // desligado para aparelhos (DeviceRules.TextNoMove).
    // O aparelho atende uma coisa de cada vez: enquanto um arquivo está aberto (leitura ou gravação), nenhum outro
    // pedido vai para ele (ver Turn). Um aparelho que sai é esperado de volta, como um disco (IsOnline).
    public sealed class DeviceLocation : ILocation, IWaitReason
    {
        static readonly object InstanceSync = new object();
        static DeviceLocation _instance;

        // O dos aparelhos de verdade (WPD).
        public static DeviceLocation Instance
        {
            get
            {
                lock (InstanceSync)
                {
                    if (_instance == null)
                    {
                        _instance = new DeviceLocation(new WpdBackend());
                        _instance.ErrorLog = delegate(string text) { Log.Info("aparelho", "ERRO | " + text); };
                    }
                    return _instance;
                }
            }
        }

#if DEV
        // O condutor de teste troca os aparelhos de verdade por um de mentira, antes de a janela abrir.
        internal static void Use(IDeviceBackend backend)
        {
            lock (InstanceSync) _instance = new DeviceLocation(backend);
        }
#endif

        sealed class Entry
        {
            public string Id;
            public Item Item;   // o molde; quem pede recebe uma cópia
        }

        sealed class Dir
        {
            public readonly Dictionary<string, Entry> ByName = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            public readonly List<Entry> Order = new List<Entry>();
            public int Tick;
            public IOException Incomplete;   // algum item não pôde ser consultado: a pasta tem mais do que está aqui
        }

        // A vez de falar com um aparelho. Ele faz uma transferência de cada vez: do momento em que um arquivo é aberto
        // até ser fechado, responde "ocupado" a qualquer outro pedido (a lista de outra pasta, a consulta de um item),
        // e insistir quebra a transferência. Então quem abre um arquivo fica com a vez até fechá-lo, e os outros pedidos
        // esperam, na ordem em que chegaram: a lista das próximas pastas anda entre um arquivo e outro, nunca no meio
        // de um. A thread que tem a vez passa direto (o gravador consulta a pasta dele antes de concluir).
        sealed class Turn
        {
            readonly object _sync = new object();
            readonly LinkedList<object> _waiting = new LinkedList<object>();
            Thread _owner;
            int _depth;
            bool _quiet;
            int _quietUntil;
            int _burns;   // pedidos seguintes que ainda vão falhar (ver DeviceLocation.Undelivered)
            // Um pedido falhou como "o aparelho saiu": estar na lista do Windows não basta, ele tem de voltar a responder.
            public volatile bool Away;

            public int Burns
            {
                get { lock (_sync) return _burns; }
                set { lock (_sync) _burns = Math.Max(0, value); }
            }

            // Um pedido falhou: era um dos que tinham de falhar?
            public bool TakeBurn()
            {
                lock (_sync)
                {
                    if (_burns == 0) return false;
                    _burns--;
                    return true;
                }
            }

            // Com _sync tomado.
            bool Quiet()
            {
                if (_quiet && unchecked(Environment.TickCount - _quietUntil) >= 0) _quiet = false;
                return _quiet;
            }

            public bool IsQuiet { get { lock (_sync) return Quiet(); } }

            // Por que está em silêncio, com os segundos que faltam; null fora do silêncio ou sem motivo dito.
            public string Why
            {
                get
                {
                    lock (_sync)
                    {
                        if (!Quiet() || _why == null) return null;
                        int left = Math.Max(1, (unchecked(_quietUntil - Environment.TickCount) + 999) / 1000);
                        return _why + " (" + left + " s).";
                    }
                }
            }

            string _why;

            // Nenhum pedido novo por este tempo (quem já tem a vez termina o que está fazendo). why: o motivo, para
            // quem espera mostrar (sem ponto final; os segundos vão depois).
            public void Hush(int ms, string why)
            {
                lock (_sync)
                {
                    _quiet = true;
                    _quietUntil = unchecked(Environment.TickCount + ms);
                    _why = why;
                }
            }

            public void Enter(CancellationToken ct)
            {
                lock (_sync)
                {
                    if (_owner == Thread.CurrentThread)
                    {
                        _depth++;
                        return;
                    }
                    var me = new object();
                    _waiting.AddLast(me);
                    try
                    {
                        while (_owner != null || _waiting.First.Value != me || Quiet())
                        {
                            ct.ThrowIfCancellationRequested();
                            Monitor.Wait(_sync, Tuning.DeviceWaitSliceMs);
                        }
                    }
                    finally
                    {
                        _waiting.Remove(me);
                        Monitor.PulseAll(_sync);
                    }
                    _owner = Thread.CurrentThread;
                    _depth = 1;
                }
            }

            // De qualquer thread: quem fecha um arquivo pode não ser quem abriu.
            public void Exit()
            {
                lock (_sync)
                {
                    if (_depth > 0 && --_depth == 0) _owner = null;
                    Monitor.PulseAll(_sync);
                }
            }
        }

        sealed class Target
        {
            public DeviceInfo Device;
            public string Id;     // null: o próprio aparelho
            public Item Item;
        }

        readonly IDeviceBackend _backend;
        readonly object _sync = new object();
        readonly Dictionary<string, Dir> _dirs = new Dictionary<string, Dir>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Turn> _turns = new Dictionary<string, Turn>(StringComparer.OrdinalIgnoreCase);
        // Quantas vezes cada caminho já fez o aparelho ganhar um tempo de silêncio: passou do limite, é erro do item.
        readonly Dictionary<string, int> _hushed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // Arquivos que o aparelho anunciou e não entregou, e quando: pedir de novo o tira de ordem outra vez.
        readonly Dictionary<string, int> _undelivered = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // Por aparelho, o último objeto lido inteiro: é com ele que os pedidos que têm de falhar são gastos.
        readonly Dictionary<string, string> _lastGood = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, DeviceInfo> _devices;   // pelo trecho do caminho; null: ainda não lidos
        string _deviceIds = "";

        // Cada erro do aparelho, numa linha: operação | resultado | caminho | mensagem. null: não registra.
        public Action<string> ErrorLog;
        // Quanto o aparelho fica sem receber pedidos depois de responder fora de ordem.
        internal int SettleMs = Tuning.DeviceSettleMs;

        public DeviceLocation(IDeviceBackend backend)
        {
            if (backend == null) throw new ArgumentNullException("backend");
            _backend = backend;
        }

        // ---- aparelhos ----

        // Os aparelhos ligados agora: o trecho do caminho de cada um e o nome. Dois com o mesmo nome viram "nome" e
        // "nome (2)". Lê de novo a cada chamada.
        public IList<KeyValuePair<string, DeviceInfo>> Devices()
        {
            var list = new List<DeviceInfo>(_backend.Devices() ?? new DeviceInfo[0]);
            list.Sort(delegate(DeviceInfo a, DeviceInfo b) { return string.CompareOrdinal(a.Id, b.Id); });
            var map = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
            var order = new List<KeyValuePair<string, DeviceInfo>>();
            var ids = new System.Text.StringBuilder();
            foreach (DeviceInfo d in list)
            {
                string name = string.IsNullOrEmpty(d.Name) ? "Aparelho" : d.Name;
                string segment = PathUtil.KeepBothName(DevicePath.SafeName(name), map.ContainsKey);
                map[segment] = d;
                order.Add(new KeyValuePair<string, DeviceInfo>(segment, d));
                ids.Append(d.Id).Append('\n');
            }
            lock (_sync)
            {
                // Mudou o conjunto (um aparelho saiu, ou saiu e voltou): os identificadores guardados não valem mais.
                if (ids.ToString() != _deviceIds)
                {
                    _dirs.Clear();
                    _lastGood.Clear();
                }
                _deviceIds = ids.ToString();
                _devices = map;
            }
            return order;
        }

        DeviceInfo FindDevice(string segment)
        {
            DeviceInfo d;
            lock (_sync)
                if (_devices != null && _devices.TryGetValue(segment, out d)) return d;
            Devices();
            lock (_sync) return _devices != null && _devices.TryGetValue(segment, out d) ? d : null;
        }

        // O aparelho saiu: nada guardado vale mais.
        void Forget()
        {
            lock (_sync)
            {
                _dirs.Clear();
                _lastGood.Clear();
                _devices = null;
                _deviceIds = "";
            }
        }

        // Uma falha de quem fala com o aparelho. Se pela regra única (DeviceRules.IsGone) o aparelho sumiu, nada
        // guardado vale mais e o erro que segue é sempre DeviceGoneException; qualquer outra falha segue como veio.
        void Lost(IOException ex)
        {
            if (!DeviceRules.IsGone(ex)) return;
            Forget();
            if (!(ex is DeviceGoneException)) throw new DeviceGoneException();
        }

        T Ask<T>(Func<T> call)
        {
            try { return call(); }
            catch (IOException ex)
            {
                Lost(ex);
                throw;
            }
        }

        Turn TurnOf(string device)
        {
            lock (_sync)
            {
                Turn t;
                if (!_turns.TryGetValue(device, out t)) _turns[device] = t = new Turn();
                return t;
            }
        }

        // Um pedido ao aparelho, na vez dele: espera quem está com um arquivo aberto.
        T Ask<T>(string device, string op, string path, CancellationToken ct, Func<T> call)
        {
            Turn turn = TurnOf(device);
            turn.Enter(ct);
            try { return Told(device, op, path, call); }
            finally { turn.Exit(); }
        }

        T Ask<T>(string device, string op, string path, Func<T> call)
        {
            return Ask(device, op, path, CancellationToken.None, call);
        }

        // O pedido de quem já tem a vez. A falha vai para o registro e segue pela regra do aparelho que sumiu.
        T Told<T>(string device, string op, string path, Func<T> call)
        {
            try { return call(); }
            catch (IOException ex)
            {
                Failed(device, op, path, ex);
                Lost(ex);
                throw;
            }
        }

        void Failed(string device, string op, string path, IOException ex)
        {
            Say(op, path, ex);
            Turn turn = TurnOf(device);
            if (DeviceRules.IsGone(ex)) turn.Away = true;
            bool expected = turn.TakeBurn();
            if (expected || DeviceRules.IsOutOfStep(ex)) Unsettled(device, path, turn.Burns > 0);
        }

        void Say(string op, string path, IOException ex)
        {
            Action<string> log = ErrorLog;
            if (log != null)
                try { log(op + " | 0x" + DeviceRules.HrOf(ex).ToString("X8") + " | " + path + " | " + ex.Message); }
                catch (Exception) { }
        }

        // O motivo da espera, enquanto o aparelho se acerta (ver WaitReason).
        internal const string TextSettling = "O aparelho respondeu fora de ordem. Esperando ele se acertar";
        internal const string TextSettlingAfter = "O aparelho não entregou {0}. Esperando ele se acertar";

        // O aparelho respondeu fora de ordem (a resposta de um pedido anterior no lugar da deste). O que acerta é ele
        // ficar um tempo sem receber pedido nenhum: por esse tempo IsOnline diz que ele está fora, e o trabalho espera
        // e repete o item, como faz com um disco que caiu. Até Tuning.DeviceSettleTries vezes por caminho: depois disso
        // a falha é erro do item. soon: os pedidos seguintes ainda vão falhar (ver Undelivered), então a pausa é curta,
        // só para o item ser repetido.
        void Unsettled(string device, string path, bool soon)
        {
            bool again;
            lock (_sync)
            {
                if (_hushed.Count > 1024) _hushed.Clear();
                string key = DevicePath.Clean(path);
                int tries;
                _hushed.TryGetValue(key, out tries);
                again = tries < Tuning.DeviceSettleTries;
                _hushed[key] = tries + 1;
                _dirs.Clear();   // o que foi lido nesse estado pode ser de outro objeto
            }
            if (again) TurnOf(device).Hush(soon ? Tuning.DeviceBurnPauseMs : SettleMs, TextSettling);
        }

        // O aparelho anunciou o arquivo e não mandou byte nenhum (visto no iPhone, numa foto editada). O arquivo é erro
        // dele, e não é pedido de novo tão cedo. Só que fechar essa transferência deixa o aparelho fora de ordem: os dois
        // pedidos seguintes falham (0x8007001E e 0x80042007), e depois deles ele precisa do tempo de silêncio. Esses
        // dois pedidos são gastos aqui, com o último arquivo que foi lido inteiro, para não custarem os arquivos
        // seguintes; sem um arquivo desses, quem falhar a seguir é repetido (Failed). Chamado por quem tem a vez.
        void Undelivered(string device, string path, IDeviceStream stream)
        {
            string good;
            lock (_sync)
            {
                if (_undelivered.Count > 1024) _undelivered.Clear();
                _undelivered[DevicePath.Clean(path)] = Environment.TickCount;
                _lastGood.TryGetValue(device, out good);
            }
            try { stream.Dispose(); }   // antes dos pedidos abaixo: é o fechamento que tira o aparelho de ordem
            catch (Exception) { }
            Turn turn = TurnOf(device);
            turn.Burns = 2;
            if (good != null)
            {
                IntPtr scrap = System.Runtime.InteropServices.Marshal.AllocHGlobal(64 * 1024);
                try
                {
                    while (turn.TakeBurn())
                        try
                        {
                            using (IDeviceStream s = _backend.OpenRead(device, good)) s.Read(scrap, 64 * 1024);
                        }
                        catch (Exception) { }
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(scrap); }
            }
            turn.Hush(turn.Burns > 0 ? Tuning.DeviceBurnPauseMs : SettleMs, string.Format(TextSettlingAfter, PathUtil.Name(DevicePath.Clean(path))));
        }

        bool WasUndelivered(string path)
        {
            lock (_sync)
            {
                int when;
                string key = DevicePath.Clean(path);
                if (!_undelivered.TryGetValue(key, out when)) return false;
                if (unchecked(Environment.TickCount - when) < Tuning.DeviceUndeliveredMs) return true;
                _undelivered.Remove(key);
                return false;
            }
        }

        void Good(string device, string id)
        {
            lock (_sync) _lastGood[device] = id;
        }

        void ForgetDir(string dirPath)
        {
            lock (_sync) _dirs.Remove(DevicePath.Clean(dirPath));
        }

        // Uma operação sobre o objeto de um caminho. O identificador vem da listagem guardada da pasta, que pode ter
        // envelhecido (alguém mexeu no aparelho por fora): se o nome não está nela, ou se o aparelho diz que o objeto
        // não existe, a pasta é esquecida, o caminho é resolvido de novo uma vez e a operação se repete. op recebe
        // null quando o caminho não existe.
        T OnObject<T>(string path, Func<Target, T> op)
        {
            Target t = Resolve(path, CancellationToken.None, true);
            try { return op(t); }
            catch (IOException ex)
            {
                if (t == null || t.Id == null || !DeviceRules.IsNotFound(ex)) throw;
            }
            ForgetDir(PathUtil.Parent(DevicePath.Clean(path)));
            return op(Resolve(path, CancellationToken.None, true));
        }

        // ---- nome → identificador ----

        static Item DirItem(string name, string path)
        {
            return new Item { Name = name, Path = path, Flags = ItemFlags.Directory };
        }

        static Item Copy(Item mold)
        {
            return new Item { Name = mold.Name, Size = mold.Size, ModifiedUtc = mold.ModifiedUtc, CreatedUtc = mold.CreatedUtc, Flags = mold.Flags };
        }

        // O objeto do caminho, ou null se não existe. Nunca para a raiz "aparelho:". Lança DeviceGoneException para um
        // caminho de dentro de um aparelho que não está ligado.
        Target Resolve(string path, CancellationToken ct)
        {
            return Resolve(path, ct, false);
        }

        // fresh: um nome que não está na listagem guardada faz a pasta ser lida de novo, por mais nova que ela seja.
        Target Resolve(string path, CancellationToken ct, bool fresh)
        {
            string clean = DevicePath.Clean(path);
            string[] parts = DevicePath.Parts(clean);
            if (parts.Length == 0) return null;
            DeviceInfo device = FindDevice(parts[0]);
            // O aparelho não está ligado: ele mesmo "não existe"; o que fica dentro dele não pode ser consultado, e o
            // erro diz isso (é o que aparece em cada item de um trabalho quando o cabo sai).
            if (device == null)
            {
                if (parts.Length == 1) return null;
                throw new DeviceGoneException();
            }
            if (parts.Length == 1) return new Target { Device = device, Item = DirItem(parts[0], DevicePath.Of(parts[0])) };

            string parent = PathUtil.Parent(clean), name = parts[parts.Length - 1];
            Dir dir;
            lock (_sync) _dirs.TryGetValue(parent, out dir);
            bool justRead = dir == null;
            if (dir == null) dir = ReadDir(parent, ct, null);
            if (dir == null) return null;
            Entry e;
            if (!dir.ByName.TryGetValue(name, out e))
            {
                // A listagem guardada pode ser velha: o item pode ter chegado depois dela.
                if (justRead) return null;
                if (!fresh && unchecked(Environment.TickCount - dir.Tick) < Tuning.DeviceCacheMs) return null;
                dir = ReadDir(parent, ct, null);
                if (dir == null || !dir.ByName.TryGetValue(name, out e)) return null;
            }
            Item item = Copy(e.Item);
            item.Path = clean;
            return new Target { Device = device, Id = e.Id, Item = item };
        }

        // Lê a pasta no aparelho e guarda. null: a pasta não existe (ou é um arquivo). each recebe cada item, na ordem.
        Dir ReadDir(string dirPath, CancellationToken ct, Action<Item> each)
        {
            string clean = DevicePath.Clean(dirPath);
            Target t = Resolve(clean, ct);
            if (t == null || !t.Item.IsDir) return null;
            string device = t.Device.Id;
            IList<string> found;
            try { found = Ask(device, "listar", clean, ct, () => _backend.ChildIds(device, t.Id)); }
            catch (IOException ex)
            {
                // o identificador guardado desta pasta ficou velho: resolve de novo uma vez
                if (t.Id == null || !DeviceRules.IsNotFound(ex)) throw;
                ForgetDir(PathUtil.Parent(clean));
                Target again = Resolve(clean, ct, true);
                if (again == null || !again.Item.IsDir) return null;
                t = again;
                found = Ask(device, "listar", clean, ct, () => _backend.ChildIds(device, again.Id));
            }
            var ids = new List<string>(found ?? new string[0]);
            ids.Sort(string.CompareOrdinal);   // a mesma ordem a cada leitura: "nome (2)" é sempre o mesmo objeto
            var dir = new Dir();
            IOException skipped = null;
            int skips = 0, inARow = 0;
            foreach (string id in ids)
            {
                ct.ThrowIfCancellationRequested();
                DeviceObject o;
                // Cada consulta pega a vez de novo: entre uma e outra, quem está copiando abre o próximo arquivo.
                try { o = Ask(device, "consultar", clean + " [objeto " + id + "]", ct, () => _backend.Describe(device, id)); }
                catch (IOException ex)
                {
                    // Um item que o aparelho não deixa consultar não esconde os outros da pasta: eles seguem, e a
                    // pasta fica marcada como incompleta. Com o aparelho fora, ou falha atrás de falha, para aqui.
                    if (ex is DeviceGoneException || ++inARow >= Tuning.DeviceSkipMax) throw;
                    if (skipped == null) skipped = ex;
                    skips++;
                    continue;
                }
                inARow = 0;
                if (o == null) continue;   // saiu entre a lista e a consulta
                string name = PathUtil.KeepBothName(DevicePath.SafeName(o.Name), dir.ByName.ContainsKey);
                var mold = new Item
                {
                    Name = name, Size = o.IsDir ? 0 : Math.Max(0, o.Size), ModifiedUtc = o.ModifiedUtc, CreatedUtc = o.CreatedUtc,
                    Flags = o.IsDir ? ItemFlags.Directory : ItemFlags.None
                };
                var e = new Entry { Id = id, Item = mold };
                dir.ByName[name] = e;
                dir.Order.Add(e);
                if (each != null)
                {
                    Item item = Copy(mold);
                    item.Dir = clean;
                    each(item);
                }
            }
            if (skipped != null)
                dir.Incomplete = new IOException((skips == 1 ? "Um item desta pasta não pôde ser lido no aparelho: " : skips + " itens desta pasta não puderam ser lidos no aparelho: ")
                    + skipped.Message, skipped.HResult);
            dir.Tick = Environment.TickCount;
            lock (_sync)
            {
                if (_dirs.Count >= Tuning.DeviceCacheDirs && !_dirs.ContainsKey(clean)) _dirs.Clear();
                _dirs[clean] = dir;
            }
            return dir;
        }

        // Este local acabou de criar o item: a listagem guardada da pasta dele passa a tê-lo.
        void Added(string path, string id, long size, bool isDir)
        {
            string clean = DevicePath.Clean(path), parent = PathUtil.Parent(clean), name = PathUtil.Name(clean);
            lock (_sync)
            {
                Dir dir;
                if (!_dirs.TryGetValue(parent, out dir)) return;
                if (id == null || dir.ByName.ContainsKey(name))
                {
                    _dirs.Remove(parent);   // não dá para saber qual é qual: a próxima consulta lê de novo
                    return;
                }
                DateTime now = DateTime.UtcNow;
                var e = new Entry
                {
                    Id = id,
                    Item = new Item { Name = name, Size = size, ModifiedUtc = now, CreatedUtc = now, Flags = isDir ? ItemFlags.Directory : ItemFlags.None }
                };
                dir.ByName[name] = e;
                dir.Order.Add(e);
                dir.Tick = Environment.TickCount;   // a pasta acabou de ser mexida por aqui: a listagem guardada está em dia
            }
        }

        void Removed(string path)
        {
            string clean = DevicePath.Clean(path), parent = PathUtil.Parent(clean), name = PathUtil.Name(clean);
            lock (_sync)
            {
                _dirs.Remove(clean);
                Dir dir;
                Entry e;
                if (_dirs.TryGetValue(parent, out dir) && dir.ByName.TryGetValue(name, out e))
                {
                    dir.ByName.Remove(name);
                    dir.Order.Remove(e);
                }
            }
        }

        // ---- listar e consultar ----

        public void List(string dir, Action<IList<Item>> onChunk, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = new List<Item>();
            if (DevicePath.IsRoot(dir))
            {
                foreach (KeyValuePair<string, DeviceInfo> d in Ask(() => Devices()))
                    chunk.Add(new Item { Name = d.Key, Dir = DevicePath.Root, Flags = ItemFlags.Directory });
                if (chunk.Count > 0) onChunk(chunk);
                return;
            }
            // Cada item custa uma consulta ao aparelho: o que já chegou é entregue de tempos em tempos.
            int last = Environment.TickCount;
            Dir read = ReadDir(dir, ct, delegate(Item it)
            {
                chunk.Add(it);
                int now = Environment.TickCount;
                if (chunk.Count < Tuning.ListChunk && unchecked(now - last) < Tuning.DeviceListFlushMs) return;
                onChunk(chunk);
                chunk = new List<Item>();
                last = now;
            });
            if (read == null) throw new DirectoryNotFoundException("A pasta não existe no aparelho. (" + dir + ")");
            if (chunk.Count > 0) onChunk(chunk);
            if (read.Incomplete != null) throw read.Incomplete;   // o que deu para ler já foi entregue
        }

        public Item Stat(string path)
        {
            if (!DevicePath.Is(path)) return null;
            if (DevicePath.IsRoot(path)) return DirItem(DevicePath.RootLabel, DevicePath.Root);
            string[] valid;
            if (!DevicePath.TryParts(path, out valid)) return null;   // caminho que não é de aparelho nenhum: não existe
            Target t = Resolve(path, CancellationToken.None);
            return t == null ? null : t.Item;
        }

        // ---- ler ----

        public IReader OpenRead(string path, long sizeHint, bool noCache, bool readAhead = false)
        {
            return OnObject<IReader>(path, delegate(Target t)
            {
                if (t == null) throw new FileNotFoundException("O arquivo não existe no aparelho. (" + path + ")", path);
                if (t.Item.IsDir) throw new IOException("É uma pasta. (" + path + ")");
                if (WasUndelivered(path)) throw new IOException(DeviceRules.NotDelivered(path), DeviceRules.HrNoData);
                // A vez fica com o leitor até ele fechar: nenhum outro pedido entra no meio do arquivo.
                Turn turn = TurnOf(t.Device.Id);
                turn.Enter(CancellationToken.None);
                try
                {
                    IDeviceStream stream = Told(t.Device.Id, "abrir", path, () => _backend.OpenRead(t.Device.Id, t.Id));
                    return new Reader(stream, this, turn, t.Device.Id, t.Id, DevicePath.Clean(path), t.Item.Size);
                }
                catch
                {
                    turn.Exit();
                    throw;
                }
            });
        }

        sealed class Reader : IReader
        {
            readonly IDeviceStream _stream;
            readonly DeviceLocation _owner;
            readonly Turn _turn;
            readonly string _device, _id, _path;
            readonly long _expected;   // o tamanho que a listagem informou
            long _total;
            volatile bool _cancelled;
            int _disposed;

            public Reader(IDeviceStream stream, DeviceLocation owner, Turn turn, string device, string id, string path, long expected)
            {
                _stream = stream;
                _owner = owner;
                _turn = turn;
                _device = device;
                _id = id;
                _path = path;
                _expected = expected;
            }

            // O aparelho informou um tamanho e entregou outro: é a resposta de outro pedido (ele saiu de passo), não
            // este arquivo. Nada disso pode chegar ao destino como se fosse o arquivo.
            // Se não veio nada, é este arquivo que o aparelho não entrega (ver Undelivered).
            void WrongSize()
            {
                string op = "ler (vieram " + _total + " de " + _expected + " bytes)";
                if (_total == 0)
                {
                    var none = new IOException(DeviceRules.NotDelivered(_path), DeviceRules.HrNoData);
                    _owner.Say(op, _path, none);
                    _owner.Undelivered(_device, _path, _stream);
                    throw none;
                }
                var ex = new IOException(DeviceRules.TextOutOfStep, DeviceRules.HrIncompleteTransfer);
                _owner.Failed(_device, op, _path, ex);
                throw ex;
            }

            // O bloco sai cheio, menos o último: o gravador sem cache do disco só aceita o último incompleto.
            public int Read(Block b)
            {
                int filled = 0;
                while (filled < b.Capacity)
                {
                    if (_cancelled) throw new OperationCanceledException();
                    int n;
                    try { n = _stream.Read(b.Ptr + filled, b.Capacity - filled); }
                    catch (IOException ex)
                    {
                        _owner.Failed(_device, "ler", _path, ex);
                        _owner.Lost(ex);
                        throw;
                    }
                    if (n <= 0)
                    {
                        if (_expected > 0 && _total != _expected) WrongSize();
                        _owner.Good(_device, _id);
                        break;
                    }
                    filled += n;
                    _total += n;
                    if (_expected > 0 && _total > _expected) WrongSize();
                }
                b.Count = filled;
                return filled;
            }

            public void Cancel()
            {
                _cancelled = true;
                if (Thread.VolatileRead(ref _disposed) == 0) _stream.Cancel();
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
                try { _stream.Dispose(); }
                catch (Exception) { }   // o aparelho já saiu: não há o que fechar
                _turn.Exit();   // só agora os outros pedidos ao aparelho andam
            }
        }

        // ---- gravar ----

        // O objeto só nasce no aparelho com o Commit: não existe temporário visível, e uma gravação interrompida não
        // deixa nada. O aparelho quer o tamanho antes do primeiro byte: sizeHint é o tamanho, e se o que chegar for
        // diferente a gravação é desfeita.
        public IWriter OpenWrite(string finalPath, long sizeHint)
        {
            if (DevicePath.Parts(finalPath).Length < 3) throw new IOException(DeviceRules.TextNotHere);
            return new Writer(this, DevicePath.Clean(finalPath), Math.Max(0, sizeHint));
        }

        sealed class Writer : IWriter
        {
            readonly DeviceLocation _owner;
            readonly string _final;
            readonly long _size;
            IDeviceSink _sink;
            Turn _turn;   // a vez no aparelho, do pedido de gravação até concluir ou desistir
            string _device;
            long _written;
            bool _done;
            bool _taken;   // já havia um item com este nome quando a gravação foi pedida

            public Writer(DeviceLocation owner, string finalPath, long size)
            {
                _owner = owner;
                _final = finalPath;
                _size = size;
            }

            public string TempPath { get { return _final; } }

            void Open()
            {
                if (_sink != null) return;
                string parent = PathUtil.Parent(_final);
                // Antes de pedir a gravação: com ela aberta o aparelho não atende a consulta da pasta.
                _taken = _owner.Stat(_final) != null;
                _sink = _owner.OnObject<IDeviceSink>(parent, delegate(Target dir)
                {
                    if (dir == null || !dir.Item.IsDir) throw new DirectoryNotFoundException("A pasta não existe no aparelho. (" + parent + ")");
                    Turn turn = _owner.TurnOf(dir.Device.Id);
                    turn.Enter(CancellationToken.None);
                    try
                    {
                        IDeviceSink sink = _owner.Told(dir.Device.Id, "criar arquivo", _final,
                            () => _owner._backend.Create(dir.Device.Id, dir.Id, PathUtil.Name(_final), _size));
                        _turn = turn;
                        _device = dir.Device.Id;
                        return sink;
                    }
                    catch
                    {
                        turn.Exit();
                        throw;
                    }
                });
            }

            void Free()
            {
                Turn turn = Interlocked.Exchange(ref _turn, null);
                if (turn != null) turn.Exit();
            }

            public void Write(Block b)
            {
                if (_done) throw new ObjectDisposedException("DeviceLocation.Writer");
                Open();
                _owner.Told(_device, "gravar", _final, delegate { _sink.Write(b.Ptr, b.Count); return 0; });
                _written += b.Count;
            }

            public void Close(bool flush) { }

            public void Commit(Item source, bool replaceExisting)
            {
                if (_done) throw new ObjectDisposedException("DeviceLocation.Writer");
                if (_sink != null ? _taken : _owner.Stat(_final) != null)
                {
                    if (replaceExisting) throw new IOException(DeviceRules.TextNoReplace);
                    throw Native.Error(Native.ERROR_ALREADY_EXISTS, _final);
                }
                Open();   // arquivo de 0 bytes: nenhum Write chegou
                if (_written != _size)
                {
                    Abort();   // já: o que foi enviado é desfeito antes de o erro subir
                    throw new IOException("O arquivo mudou de tamanho durante a cópia e não foi gravado no aparelho. (" + _final + ")");
                }
                string id = _owner.Told(_device, "concluir gravação", _final, () => _sink.Commit());
                _done = true;
                Free();
                _owner.Added(_final, id, _written, false);
            }

            public void Abort()
            {
                if (_done) return;
                _done = true;
                // Sem Commit o objeto não existe no aparelho: mesmo que o aparelho já tenha saído, nada fica para trás.
                if (_sink != null)
                    try { _sink.Abort(); }
                    catch (Exception) { }
                Free();
            }

            public void Dispose()
            {
                try { Abort(); }
                catch (Exception) { }
                if (_sink != null)
                    try { _sink.Dispose(); }
                    catch (Exception) { }
                Free();
            }
        }

        public void CreateDir(string path)
        {
            string clean = DevicePath.Clean(path);
            Item it = Stat(clean);
            if (it != null)
            {
                if (it.IsDir) return;
                throw Native.Error(Native.ERROR_ALREADY_EXISTS, clean);
            }
            if (DevicePath.Parts(clean).Length < 3) throw new IOException(DeviceRules.TextNoFolderHere);
            string parent = PathUtil.Parent(clean);
            CreateDir(parent);
            string id = OnObject<string>(parent, delegate(Target dir)
            {
                if (dir == null) throw new DirectoryNotFoundException("A pasta não existe no aparelho. (" + parent + ")");
                return Ask(dir.Device.Id, "criar pasta", clean, () => _backend.CreateFolder(dir.Device.Id, dir.Id, PathUtil.Name(clean)));
            });
            Added(clean, id, 0, true);
        }

        // Só o nome, na mesma pasta. Falha se newPath existe; trocar só a caixa das letras pode.
        public void Rename(string path, string newPath)
        {
            string from = DevicePath.Clean(path), to = DevicePath.Clean(newPath);
            if (DevicePath.Parts(from).Length < 3) throw new IOException(DeviceRules.TextNoRenameHere);
            if (!string.Equals(PathUtil.Parent(from), PathUtil.Parent(to), StringComparison.OrdinalIgnoreCase))
                throw new IOException(DeviceRules.TextNoMove);
            bool caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
            OnObject<int>(from, delegate(Target t)
            {
                if (t == null) throw new FileNotFoundException("O item não existe no aparelho. (" + from + ")", from);
                if (!caseOnly && Stat(to) != null) throw Native.Error(Native.ERROR_ALREADY_EXISTS, to);
                return Ask(t.Device.Id, "renomear", from, delegate { _backend.Rename(t.Device.Id, t.Id, PathUtil.Name(to)); return 0; });
            });
            lock (_sync) _dirs.Clear();   // os caminhos guardados abaixo do nome antigo não valem mais
        }

        // ---- apagar (só o desfazer de uma cópia para o aparelho chega aqui; o comando Excluir fica desligado) ----

        public void DeletePermanent(string path)
        {
            DeletePermanent(path, null, null);
        }

        public void DeletePermanent(string path, Action checkpoint, Action<string> deleted)
        {
            string clean = DevicePath.Clean(path);
            if (DevicePath.Parts(clean).Length < 3) throw new IOException(DeviceRules.TextStorageStays);
            Target t = Resolve(clean, CancellationToken.None);
            if (t == null) return;
            if (t.Item.IsDir)
            {
                Dir dir = ReadDir(clean, CancellationToken.None, null);
                if (dir != null && dir.Incomplete != null) throw dir.Incomplete;   // há mais na pasta do que deu para ver
                if (dir != null)
                    foreach (Entry e in new List<Entry>(dir.Order))
                    {
                        if (checkpoint != null) checkpoint();
                        DeletePermanent(PathUtil.Combine(clean, e.Item.Name), checkpoint, deleted);
                    }
            }
            try { Ask(t.Device.Id, "apagar", clean, delegate { _backend.Delete(t.Device.Id, t.Id); return 0; }); }
            catch (IOException ex)
            {
                // identificador velho: resolve de novo uma vez; se o item já não existe, não há o que apagar
                if (!DeviceRules.IsNotFound(ex)) throw;
                ForgetDir(PathUtil.Parent(clean));
                Target again = Resolve(clean, CancellationToken.None, true);
                if (again != null) Ask(again.Device.Id, "apagar", clean, delegate { _backend.Delete(again.Device.Id, again.Id); return 0; });
            }
            Removed(clean);
            if (deleted != null) deleted(clean);
        }

        public void RemoveEmptyDir(string path)
        {
            string clean = DevicePath.Clean(path);
            if (DevicePath.Parts(clean).Length < 3) throw new IOException(DeviceRules.TextStorageStays);
            Target t = Resolve(clean, CancellationToken.None);
            if (t == null) return;
            Dir dir = ReadDir(clean, CancellationToken.None, null);
            if (dir == null) throw new IOException("Não é uma pasta. (" + clean + ")");
            if (dir.Incomplete != null) throw dir.Incomplete;
            if (dir.Order.Count > 0) throw new IOException("A pasta não está vazia. (" + clean + ")", unchecked((int)0x80070091));
            Ask(t.Device.Id, "apagar", clean, delegate { _backend.Delete(t.Device.Id, t.Id); return 0; });
            Removed(clean);
        }

        // ---- o que o aparelho não tem ----

        public string FileId(string path) { return null; }
        public bool CanRecycle(string path) { return false; }
        public void Restore(string token, string originalPath) { throw new IOException("O aparelho não tem Lixeira."); }

        public IList<string> Recycle(IList<string> paths)
        {
            var list = new List<string>();
            foreach (string p in paths) list.Add(RecycleBin.NotDeleted);
            return list;
        }

        // Um caminho de aparelho não tem outro caminho que chegue ao mesmo lugar: ele é o caminho de verdade. Sem falar
        // com o aparelho.
        public string RealPath(string path)
        {
            return DevicePath.Is(path) ? DevicePath.Clean(path) : null;
        }

        // ---- volume e dispositivo (pelo texto do caminho, sem falar com o aparelho) ----

        public long FreeSpace(string path)
        {
            try
            {
                string[] parts = DevicePath.Parts(path);
                if (parts.Length < 2) return -1;
                Target storage = Resolve(PathUtil.Combine(DevicePath.Of(parts[0]), parts[1]), CancellationToken.None);
                return storage == null ? -1 : Ask(storage.Device.Id, "espaço livre", storage.Item.Path, () => _backend.FreeSpace(storage.Device.Id, storage.Id));
            }
            catch (Exception) { return -1; }
        }

        // Nunca "o mesmo volume": mover dentro do aparelho não vira um renomear.
        public bool SameVolume(string a, string b) { return false; }

        public string VolumeOf(string path)
        {
            string[] parts;
            DevicePath.TryParts(path, out parts);
            return parts.Length == 0 ? null : DevicePath.Of(parts[0]);
        }

        public string DeviceKey(string path)
        {
            string[] parts;
            DevicePath.TryParts(path, out parts);
            return parts.Length == 0 ? null : "aparelho:" + parts[0].ToUpperInvariant();
        }

        // Um trabalho por vez em cada aparelho: ele atende um pedido de cada vez.
        public DeviceKind KindOf(string path) { return DeviceKind.Exclusive; }

        // Por que o caminho está fora do ar, quando há um motivo melhor que "aguardando o dispositivo": o aparelho no
        // tempo de silêncio, se acertando, com os segundos que faltam. null: sem motivo a dizer.
        public string WaitReason(string path)
        {
            string[] parts;
            if (!DevicePath.TryParts(path, out parts) || parts.Length == 0) return null;
            DeviceInfo device;
            lock (_sync)
                if (_devices == null || !_devices.TryGetValue(parts[0], out device)) return null;
            return TurnOf(device.Id).Why;
        }

        // false: o aparelho do caminho não está na lista dos ligados, ou está no tempo de silêncio depois de responder
        // fora de ordem. O trabalho espera e repete a ação que falhou, como faz com um disco. Ao voltar, os objetos
        // têm outros identificadores: a lista de aparelhos mudou e nada guardado vale mais, tudo é achado de novo pelo nome.
        public bool IsOnline(string path)
        {
            string[] parts;
            if (!DevicePath.TryParts(path, out parts) || parts.Length == 0) return true;
            DeviceInfo device = null;
            try
            {
                foreach (KeyValuePair<string, DeviceInfo> d in Devices())
                    if (string.Equals(d.Key, parts[0], StringComparison.OrdinalIgnoreCase)) device = d.Value;
            }
            catch (DeviceGoneException) { return false; }
            catch (Exception) { return true; }   // a lista não respondeu: não dá para dizer que ele saiu
            if (device == null) return false;
            Turn turn = TurnOf(device.Id);
            if (turn.IsQuiet) return false;
            if (!turn.Away) return true;
            // Ele saiu no meio de um pedido e está na lista: só voltou se responder e mostrar o armazenamento (o iPhone
            // com a tela bloqueada aparece, mas vazio ou sem responder).
            try
            {
                IList<string> stores = _backend.ChildIds(device.Id, null);
                if (stores == null || stores.Count == 0) return false;
            }
            catch (Exception) { return false; }
            turn.Away = false;
            return true;
        }
    }
}
