using B.Explorer.Core;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace B.Explorer.Setup
{
    // O instalador: um arquivo só, com o B.Explorer.exe dentro. Por usuário, sem pedir administrador.
    //   B.Explorer.Setup.exe           pergunta, instala ou atualiza, oferece abrir
    //   B.Explorer.Setup.exe /quiet    sem janelas (o código de saída diz se deu certo)
    static class Program
    {
        const string Title = "Instalar o B.Explorer";

        [STAThread]
        static int Main(string[] args)
        {
            bool quiet = false;
            foreach (string a in args) if (string.Equals(a, "/quiet", StringComparison.OrdinalIgnoreCase)) quiet = true;
            Application.EnableVisualStyles();
            try { return Run(quiet); }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show("A instalação não terminou.\n\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        static int Run(bool quiet)
        {
            InstallPlace place = InstallPlace.Default();
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            string had = Installer.InstalledVersion(place);

            if (!quiet)
            {
                string ask = had == null
                    ? "Instalar o B.Explorer " + version + " para este usuário?\n\nPasta: " + place.Dir + "\nNão pede senha de administrador."
                    : "O B.Explorer" + (had.Length > 0 ? " " + had : "") + " já está instalado.\n\nInstalar a versão " + version + " por cima? As configurações ficam.";
                if (MessageBox.Show(ask, Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 2;
            }

            if (Installer.Running(place.Exe).Count > 0 && !Installer.AskToClose(place.Exe, Tuning.InstallCloseWaitMs))
            {
                if (!quiet)
                    MessageBox.Show("O B.Explorer está aberto e não fechou (pode haver uma cópia em andamento ou uma pergunta esperando resposta).\n\n" +
                        "Feche o B.Explorer e rode o instalador de novo. Nada foi alterado.", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 3;
            }

            Installer.Install(place, Payload(), version);

            if (!quiet &&
                MessageBox.Show("B.Explorer " + version + " instalado.\n\nEle está no menu Iniciar e em Configurações > Aplicativos instalados.\n\nAbrir agora?",
                    Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo(place.Exe) { WorkingDirectory = place.Dir, UseShellExecute = true });
            return 0;
        }

        static byte[] Payload()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Installer.ExeName))
            {
                if (s == null) throw new IOException("Este instalador está incompleto: falta o programa dentro dele.");
                var data = new byte[s.Length];
                int at = 0;
                while (at < data.Length)
                {
                    int n = s.Read(data, at, data.Length - at);
                    if (n <= 0) throw new IOException("Este instalador está danificado.");
                    at += n;
                }
                return data;
            }
        }
    }
}
