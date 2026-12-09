using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PainelPokeIdle;

internal sealed class AutoUpdater : IDisposable
{
    private const string RepoOwner = "Jadley";
    private const string RepoName = "Idle-panel";
    private const string ReleasesListApi = "https://api.github.com/repos/Jadley/Idle-panel/releases?per_page=5";
    private const string AllowedDownloadPrefix = "https://github.com/Jadley/Idle-panel/releases/download/";

    private readonly Action onStateChanged;
    private readonly Action requestAppExit;
    private readonly Timer pollTimer = new Timer { Interval = 30 * 60 * 1000 }; // 30 min
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };

    public string CurrentVersion { get; }
    public bool Checking { get; private set; }
    public bool Downloading { get; private set; }
    public bool UpdateAvailable { get; private set; }
    public string UpdateMode { get; private set; } = ""; // "release" or "git"
    public string LatestLabel { get; private set; } = "";
    public string StatusText { get; private set; } = "";
    public string ReleaseNotes { get; private set; } = "";

    private string releaseAssetUrl = "";
    private string releaseAssetName = "";
    private string sha256SumsUrl = "";
    private string gitRepoRoot = "";
    private bool useGhCliDownload;

    public AutoUpdater(Action onStateChanged, Action requestAppExit)
    {
        this.onStateChanged = onStateChanged;
        this.requestAppExit = requestAppExit;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        CurrentVersion = ver != null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "0.8.0";
        gitRepoRoot = DetectGitRoot(AppDomain.CurrentDomain.BaseDirectory);
        StatusText = $"v{CurrentVersion}";

        pollTimer.Tick += async (_, __) => await CheckForUpdatesAsync(manual: false);
        pollTimer.Start();
    }

    private static string DetectGitRoot(string startDir)
    {
        try
        {
            var dir = new DirectoryInfo(startDir);
            for (int depth = 0; depth < 6 && dir != null; depth++, dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, ".git")) &&
                    File.Exists(Path.Combine(dir.FullName, "windows", "IdlePanel.csproj")))
                {
                    return dir.FullName;
                }
            }
        }
        catch { }
        return "";
    }

    private static Version ParseSemVer(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return new Version(0, 0, 0);
        string clean = tag.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        if (dash > 0) clean = clean.Substring(0, dash);
        var parts = clean.Split('.');
        int major = parts.Length > 0 && int.TryParse(parts[0], out int a) ? a : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out int b) ? b : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out int c) ? c : 0;
        return new Version(major, minor, patch);
    }

    public object GetSidebarState() => new
    {
        currentVersion = CurrentVersion,
        checking = Checking,
        downloading = Downloading,
        available = UpdateAvailable,
        mode = UpdateMode,
        latest = LatestLabel,
        status = StatusText
    };

    public async Task CheckForUpdatesAsync(bool manual)
    {
        if (Checking || Downloading) return;
        Checking = true;
        StatusText = "Verificando GitHub…";
        onStateChanged?.Invoke();

        try
        {
            bool foundRelease = await Task.Run(CheckGitHubRelease);
            bool foundGit = false;
            if (!foundRelease && !string.IsNullOrEmpty(gitRepoRoot))
            {
                foundGit = await Task.Run(CheckGitWorkspaceBehind);
            }

            if (!foundRelease && !foundGit)
            {
                UpdateAvailable = false;
                UpdateMode = "";
                LatestLabel = "";
                StatusText = $"Atualizado (v{CurrentVersion})";
            }
        }
        catch (Exception ex)
        {
            StatusText = manual ? ("Falha ao checar: " + ex.Message) : $"v{CurrentVersion}";
        }
        finally
        {
            Checking = false;
            onStateChanged?.Invoke();
        }
    }

    private bool CheckGitHubRelease()
    {
        try
        {
            string rawJson = null;
            useGhCliDownload = false;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(ReleasesListApi);
                req.UserAgent = $"IdlePanel/{CurrentVersion} ({RepoOwner}/{RepoName})";
                req.Accept = "application/vnd.github+json";
                req.Timeout = 12000;
                using var resp = (HttpWebResponse)req.GetResponse();
                using var reader = new StreamReader(resp.GetResponseStream() ?? Stream.Null, Encoding.UTF8);
                rawJson = reader.ReadToEnd();
            }
            catch
            {
                try
                {
                    rawJson = RunProcessCapture("gh", $"api repos/{RepoOwner}/{RepoName}/releases?per_page=5", AppDomain.CurrentDomain.BaseDirectory, 12000);
                    useGhCliDownload = !string.IsNullOrWhiteSpace(rawJson);
                }
                catch { return false; }
            }

            if (string.IsNullOrWhiteSpace(rawJson)) return false;
            var releases = json.Deserialize<object[]>(rawJson);
            if (releases == null || releases.Length == 0) return false;

            Version localVer = ParseSemVer(CurrentVersion);
            Dictionary<string, object> data = null;
            Version bestVer = localVer;
            foreach (var rel in releases.OfType<Dictionary<string, object>>())
            {
                if (rel.TryGetValue("draft", out var dObj) && dObj is bool isDraft && isDraft) continue;
                if (rel.TryGetValue("prerelease", out var pObj) && pObj is bool isPrerelease && isPrerelease) continue;
                string candTag = rel.TryGetValue("tag_name", out var tObj) ? Convert.ToString(tObj) ?? "" : "";
                if (!System.Text.RegularExpressions.Regex.IsMatch(candTag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z")) continue;
                Version candVer = ParseSemVer(candTag);
                if (candVer > bestVer)
                {
                    bestVer = candVer;
                    data = rel;
                }
            }
            if (data == null || !data.TryGetValue("tag_name", out var tagObj)) return false;

            string tag = Convert.ToString(tagObj) ?? "";

            string releasePrefix = AllowedDownloadPrefix + tag + "/";
            string setupUrl = "", setupName = "", zipUrl = "", zipName = "", sumsUrl = "";
            if (data.TryGetValue("assets", out var assetsObj) && assetsObj is IEnumerable list)
            {
                foreach (var item in list.OfType<Dictionary<string, object>>())
                {
                    string name = item.TryGetValue("name", out var n) ? Convert.ToString(n) ?? "" : "";
                    string url = item.TryGetValue("browser_download_url", out var u) ? Convert.ToString(u) ?? "" : "";
                    if (url != releasePrefix + name) continue;

                    if (name == "IdlePanel-Windows-x64-Setup.exe")
                    { setupUrl = url; setupName = name; }
                    else if (name == $"IdlePanel-{tag}-Windows-x64.zip")
                    { zipUrl = url; zipName = name; }
                    else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    { sumsUrl = url; }
                }
            }

            bool isInstalledWithNsis = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Desinstalar.exe"));
            string chosenUrl = isInstalledWithNsis || string.IsNullOrEmpty(zipUrl) ? setupUrl : zipUrl;
            string chosenName = isInstalledWithNsis || string.IsNullOrEmpty(zipUrl) ? setupName : zipName;
            if (string.IsNullOrEmpty(chosenUrl) || string.IsNullOrEmpty(sumsUrl)) return false;

            releaseAssetUrl = chosenUrl;
            releaseAssetName = chosenName;
            sha256SumsUrl = sumsUrl;
            ReleaseNotes = data.TryGetValue("body", out var bodyObj) ? Convert.ToString(bodyObj) ?? "" : "";
            UpdateAvailable = true;
            UpdateMode = "release";
            LatestLabel = tag;
            StatusText = $"Nova versão {tag} disponível!";
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool CheckGitWorkspaceBehind()
    {
        try
        {
            RunProcessCapture("git", "fetch origin --quiet", gitRepoRoot, 12000);
            string countStr = RunProcessCapture("git", "rev-list --count HEAD..@{u}", gitRepoRoot, 5000).Trim();
            if (int.TryParse(countStr, out int behind) && behind > 0)
            {
                string latestMsg = RunProcessCapture("git", "log -1 --format=%s @{u}", gitRepoRoot, 5000).Trim();
                UpdateAvailable = true;
                UpdateMode = "git";
                LatestLabel = behind == 1 ? "1 novo commit" : $"{behind} novos commits";
                ReleaseNotes = latestMsg;
                StatusText = $"Update Git ({LatestLabel})";
                return true;
            }
        }
        catch { }
        return false;
    }

    private static string RunProcessCapture(string fileName, string arguments, string workingDir, int timeoutMs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDir,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        using var proc = Process.Start(psi);
        if (proc == null) return "";
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(timeoutMs);
        if (proc.ExitCode != 0) throw new InvalidOperationException("Exit " + proc.ExitCode);
        return output;
    }

    public async Task TriggerInteractiveAsync(IWin32Window owner)
    {
        if (Downloading || Checking) return;
        if (!UpdateAvailable)
        {
            await CheckForUpdatesAsync(manual: true);
            if (!UpdateAvailable)
            {
                MessageBox.Show(owner,
                    $"O IdlePanel já está na versão mais recente do GitHub (v{CurrentVersion}).",
                    "Atualização do IdlePanel",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
        }

        string detail = string.IsNullOrWhiteSpace(ReleaseNotes)
            ? ""
            : "\n\nNovidades:\n" + (ReleaseNotes.Length > 350 ? ReleaseNotes.Substring(0, 350) + "…" : ReleaseNotes);
        var confirm = MessageBox.Show(owner,
            $"Atualização encontrada em github.com/{RepoOwner}/{RepoName}: {LatestLabel}{detail}\n\n" +
            "Deseja atualizar agora? Suas contas, logins e configurações serão preservados e o IdlePanel reabrirá automaticamente.",
            "Atualizar IdlePanel",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        if (UpdateMode == "git" && !string.IsNullOrEmpty(gitRepoRoot))
        {
            LaunchGitWorkspaceUpdate(owner);
            return;
        }
        if (UpdateMode == "release" && !string.IsNullOrEmpty(releaseAssetUrl))
        {
            await DownloadAndInstallReleaseAsync(owner);
        }
    }

    private void LaunchGitWorkspaceUpdate(IWin32Window owner)
    {
        try
        {
            string exePath = Application.ExecutablePath;
            string scriptPath = Path.Combine(Path.GetTempPath(), "idlepanel-git-update.ps1");
            string ps = $@"
$ErrorActionPreference = 'Stop'
Write-Host 'Aguardando o IdlePanel fechar...' -ForegroundColor Cyan
Start-Sleep -Seconds 2
$env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')
if (Test-Path ""$env:LOCALAPPDATA\Microsoft\dotnet"") {{ $env:DOTNET_ROOT = ""$env:LOCALAPPDATA\Microsoft\dotnet"" }}
Set-Location -LiteralPath '{gitRepoRoot.Replace("'", "''")}'
Write-Host 'Puxando versão nova do GitHub (git pull)...' -ForegroundColor Cyan
git pull --ff-only
Write-Host 'Compilando IdlePanel atualizado...' -ForegroundColor Cyan
dotnet build windows\IdlePanel.csproj -c Debug
Write-Host 'Reabrindo IdlePanel...' -ForegroundColor Green
Start-Process -FilePath '{exePath.Replace("'", "''")}'
Start-Sleep -Seconds 1
";
            File.WriteAllText(scriptPath, ps, Encoding.UTF8);
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                UseShellExecute = true
            });
            requestAppExit?.Invoke();
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, "Não foi possível iniciar o atualizador Git:\n" + ex.Message,
                "Erro na atualização", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task DownloadAndInstallReleaseAsync(IWin32Window owner)
    {
        if (!releaseAssetUrl.StartsWith(AllowedDownloadPrefix, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(owner, "URL de download bloqueada por segurança.", "Atualização", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Downloading = true;
        StatusText = $"Baixando {LatestLabel}…";
        onStateChanged?.Invoke();

        try
        {
            string staging = Path.Combine(Path.GetTempPath(), "IdlePanel-Update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(staging);
            string targetFile = Path.Combine(staging, Path.GetFileName(releaseAssetName));

            await Task.Run(() =>
            {
                string fileNameOnly = Path.GetFileName(releaseAssetName);
                string sumsText = null;
                if (useGhCliDownload)
                {
                    RunProcessCapture("gh",
                        $"release download {LatestLabel} -R {RepoOwner}/{RepoName} --dir \"{staging}\" --pattern \"{fileNameOnly}\" --pattern \"SHA256SUMS.txt\" --clobber",
                        staging, 120000);
                    string localSums = Path.Combine(staging, "SHA256SUMS.txt");
                    if (File.Exists(localSums)) sumsText = File.ReadAllText(localSums, Encoding.UTF8);
                }
                else
                {
                    using var wc = new WebClient();
                    wc.Headers[HttpRequestHeader.UserAgent] = $"IdlePanel/{CurrentVersion}";
                    wc.DownloadFile(releaseAssetUrl, targetFile);
                    if (!string.IsNullOrEmpty(sha256SumsUrl) &&
                        sha256SumsUrl.StartsWith(AllowedDownloadPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        sumsText = wc.DownloadString(sha256SumsUrl);
                    }
                }

                string expected = ParseExpectedSha256(sumsText, fileNameOnly);
                if (string.IsNullOrEmpty(expected))
                    throw new InvalidDataException("A release não contém um SHA-256 válido para este instalador.");
                using var stream = File.OpenRead(targetFile);
                using var sha = SHA256.Create();
                string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Falha na verificação SHA-256 do instalador baixado.");
            });

            string currentExe = Application.ExecutablePath;
            string currentDir = Path.GetDirectoryName(currentExe) ?? AppDomain.CurrentDomain.BaseDirectory;
            string installedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "IdlePanel", "IdlePanel.exe");
            string cmdPath = Path.Combine(staging, "apply-update.cmd");

            if (targetFile.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string relaunchExe = File.Exists(Path.Combine(currentDir, "Desinstalar.exe")) ? currentExe : installedExe;
                string cmd = "@echo off\r\n" +
                             "timeout /t 2 /nobreak >nul\r\n" +
                             $"\"{targetFile}\" /S\r\n" +
                             $"if exist \"{relaunchExe}\" start \"\" \"{relaunchExe}\"\r\n";
                File.WriteAllText(cmdPath, cmd, Encoding.Default);
            }
            else
            {
                string psExtract = Path.Combine(staging, "apply-zip.ps1");
                string ps = $@"
Start-Sleep -Seconds 2
Expand-Archive -LiteralPath '{targetFile.Replace("'", "''")}' -DestinationPath '{currentDir.Replace("'", "''")}' -Force
Start-Process -FilePath '{currentExe.Replace("'", "''")}'
";
                File.WriteAllText(psExtract, ps, Encoding.UTF8);
                string cmd = "@echo off\r\n" +
                             $"powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{psExtract}\"\r\n";
                File.WriteAllText(cmdPath, cmd, Encoding.Default);
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{cmdPath}\"\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            requestAppExit?.Invoke();
        }
        catch (Exception ex)
        {
            Downloading = false;
            StatusText = "Erro ao atualizar";
            onStateChanged?.Invoke();
            MessageBox.Show(owner, "Falha ao baixar ou validar a atualização:\n" + ex.Message,
                "Atualização do IdlePanel", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string ParseExpectedSha256(string sumsContent, string fileName)
    {
        if (string.IsNullOrWhiteSpace(sumsContent)) return "";
        foreach (var rawLine in sumsContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = rawLine.Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart().TrimStart('*') == fileName &&
                parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit))
                return parts[0].ToLowerInvariant();
        }
        return "";
    }

    public void Dispose()
    {
        pollTimer.Dispose();
    }
}
