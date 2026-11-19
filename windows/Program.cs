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
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\JadLabs.PainelPokeIdle.Show");
        if (!first)
        {
            showSignal.Set();
            return;
        }
        try
        {
            CoreWebView2Environment.GetAvailableBrowserVersionString();
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "JadLabs", "PainelPokeIdle");
            var window = new MainWindow(new LocalStore(root));
            ThreadPool.RegisterWaitForSingleObject(showSignal, (_, __) =>
            {
                if (!window.IsDisposed && window.IsHandleCreated)
                    window.BeginInvoke(new Action(window.RestoreFromTray));
            }, null, -1, false);
            Application.Run(window);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show("O IdlePanel precisa do Microsoft Edge WebView2 Runtime. Abrir o instalador oficial?",
                "IdlePanel", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
        }
        catch (Exception error) { MessageBox.Show(error.Message, "Falha ao abrir o IdlePanel"); }
    }
}
