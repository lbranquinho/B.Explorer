using System;
using System.IO;

namespace B.Explorer.Core
{
    // O que a caixa "Abrir pastas com o B.Explorer" das opções mostra.
    public sealed class DefaultOptionState
    {
        public bool Installed;   // o executável roda de dentro da pasta de instalação
        public bool On;          // o B.Explorer é hoje o programa que abre pastas
        public bool Enabled;     // a caixa aceita clique
        public string Note;      // o texto embaixo dela
    }

    // A chave de "gerenciador padrão" das opções: o estado da caixa, os textos e a troca, pelo mesmo DefaultManager da
    // linha de comando. Sem interface; os testes usam um DefaultPlace e um InstallPlace próprios.
    public static class DefaultOption
    {
        public const string Label = "Abrir pastas com o B.Explorer";
        public const string TextUndo = "Para voltar atrás: desmarque esta caixa, ou rode B.Explorer.exe /restore.";
        public const string TextNotInstalled = "Disponível só com o B.Explorer instalado: este executável não está na pasta de instalação.";
        public const string TextOnElsewhere = "Ligado por uma cópia do B.Explorer que não é a instalada. Dá para desligar aqui; para ligar, instale o B.Explorer.";
        public const string TextFailed = "Não foi possível alterar o padrão: ";

        // true: o executável está na pasta de instalação (não numa subpasta nem numa cópia em outro lugar).
        public static bool IsInstalled(string exe, InstallPlace place)
        {
            if (string.IsNullOrEmpty(exe) || place == null || string.IsNullOrEmpty(place.Dir)) return false;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(exe));
                return string.Equals(dir.TrimEnd('\\'), Path.GetFullPath(place.Dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        // Lê o disco (a cópia do estado anterior): fora da thread da interface.
        public static DefaultOptionState Read(DefaultPlace place, InstallPlace install, string exe)
        {
            bool installed = IsInstalled(exe, install);
            bool on = DefaultManager.IsOn(place);
            return new DefaultOptionState
            {
                Installed = installed, On = on,
                // desligar vale sempre: quem ligou por uma cópia solta não fica preso
                Enabled = installed || on,
                Note = installed ? TextUndo : on ? TextOnElsewhere : TextNotInstalled
            };
        }

        // Liga ou desliga. null: feito. Senão, o motivo (e nada ficou pela metade que o DefaultManager não desfaça).
        // Ligar só vale instalado. Grava no registro e no disco: fora da thread da interface.
        public static string Apply(DefaultPlace place, InstallPlace install, string exe, bool on)
        {
            try
            {
                if (on)
                {
                    if (!IsInstalled(exe, install)) return TextNotInstalled;
                    DefaultManager.TurnOn(place, exe);
                }
                else DefaultManager.TurnOff(place);
                return null;
            }
            catch (Exception ex) { return TextFailed + ex.Message; }
        }
    }
}
