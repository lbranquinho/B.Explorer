using System;
using System.Collections.Generic;

namespace B.Explorer.Core
{
    // Os nomes que o vigia de uma pasta viu mudar desde a última vez que o painel olhou. Com poucos nomes o painel
    // consulta só eles e corrige a lista; com muitos (ou um aviso perdido) relê a pasta inteira.
    // Escrito pela thread do vigia e lido pela interface: tudo sob trava.
    public sealed class WatchNames
    {
        readonly object _lock = new object();
        readonly int _max;
        HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool _whole;

        public WatchNames(int max) { _max = max; }

        // Um nome que entrou, saiu ou mudou. Nome vazio ou com barra (não é desta pasta): vale reler tudo.
        public void Add(string name)
        {
            lock (_lock)
            {
                if (_whole) return;
                if (string.IsNullOrEmpty(name) || name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0) { Whole(); return; }
                _names.Add(name);
                if (_names.Count > _max) Whole();
            }
        }

        // O vigia perdeu avisos, ou mudou coisa demais: só reler a pasta inteira acerta a lista.
        public void Overflow()
        {
            lock (_lock) Whole();
        }

        void Whole()
        {
            _whole = true;
            _names.Clear();
        }

        // Já se sabe que vai ser preciso reler a pasta inteira.
        public bool WantsWhole
        {
            get { lock (_lock) return _whole; }
        }

        // Tira o que foi juntado e começa de novo. null: é preciso reler a pasta inteira.
        public List<string> Take()
        {
            lock (_lock)
            {
                bool whole = _whole;
                _whole = false;
                if (whole) return null;
                var r = new List<string>(_names);
                _names.Clear();
                return r;
            }
        }
    }
}
