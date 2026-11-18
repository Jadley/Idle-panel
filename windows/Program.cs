using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace PainelPokeIdle;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var singleInstance = new Mutex(true, @"Local\JadLabs.PainelPokeIdle", out bool first);
        if (!first)
        {
            MessageBox.Show("O Idle-panel já está aberto nesta sessão do Windows.", "Idle-panel");
            return;
        }
        try
        {
            CoreWebView2Environment.GetAvailableBrowserVersionString();
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "JadLabs", "PainelPokeIdle");
            Application.Run(new MainWindow(new LocalStore(root)));
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show("O Idle-panel precisa do Microsoft Edge WebView2 Runtime. Abrir o instalador oficial?",
                "Idle-panel", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
        }
        catch (Exception error) { MessageBox.Show(error.Message, "Falha ao abrir o Idle-panel"); }
    }
}
