param([string]$Installer = "dist/IdlePanel-Windows-x64-Setup.exe")

# Runs on a clean GitHub-hosted Windows runner under Windows PowerShell (.NET Framework).
$ErrorActionPreference = "Stop"
if ($env:RUNNER_ENVIRONMENT -ne "github-hosted") { throw "Use a clean GitHub-hosted runner." }
$setup = (Resolve-Path $Installer).Path
$dir = Join-Path $env:LOCALAPPDATA "Programs/IdlePanel"
$data = Join-Path $env:LOCALAPPDATA "JadLabs/PainelPokeIdle"
if ((Test-Path $dir) -or (Test-Path $data)) { throw "A fresh profile is required." }

function Install-Panel {
    $process = Start-Process $setup -ArgumentList "/S" -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Setup failed with exit code $($process.ExitCode)." }
}

Install-Panel
$exe = Join-Path $dir "IdlePanel.exe"
if (!(Test-Path $exe)) { throw "Missing installed application." }
if (!(Test-Path (Join-Path $dir "Licencas/IdlePanel.txt"))) { throw "Missing project license." }
if (Test-Path (Join-Path $dir "Extensoes")) { throw "Unexpected third-party extension payload." }
$shortcut = Join-Path ([Environment]::GetFolderPath("Programs")) "IdlePanel.lnk"
if (!(Test-Path $shortcut)) { throw "Missing Start menu shortcut." }
New-Item -ItemType Directory -Path $data -Force | Out-Null
$sentinel = Join-Path $data "installation-test.txt"
Set-Content $sentinel "preserved"
Install-Panel
if ((Get-Content $sentinel) -ne "preserved") { throw "Update modified the profile." }

Add-Type -AssemblyName System.Web.Extensions
Add-Type -AssemblyName System.Windows.Forms
foreach ($dll in @("Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll")) {
    [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $dir $dll))) | Out-Null
}
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
if ($assembly.GetType("PainelPokeIdle.MainWindow")) { throw "Private type names still present." }
$serializer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$prefs = $serializer.Deserialize('{"Accounts":[{"Name":"Esquerda"},{"Name":"Direita"}],"Theme":"dark"}', $assembly.GetType("PainelPokeIdle.Preferences", $true))
if ($prefs.Accounts[1].Name -ne "Direita" -or $prefs.Theme -ne "dark") { throw "Preferences contract changed." }
$fresh = [Activator]::CreateInstance($prefs.GetType())
if ($fresh.Accounts.Length -ne 4 -or $fresh.ScreenCount -ne 2 -or $fresh.LayoutMode -ne "grid") {
    throw "Unexpected initial screen configuration."
}
foreach ($account in ($fresh.Accounts + $prefs.Accounts)) {
    if ($account.AutoBuyBalls -or $account.AutoBuyPotions -or $account.AutoBuyRevives) {
        throw "Automatic buying must be opt-in."
    }
}
$action = @($assembly.GetTypes() | Where-Object { $_.GetProperty("action") -and $_.GetProperty("y") })
if ($action.Count -ne 1) { throw "Sidebar contract missing." }
$msg = $serializer.Deserialize('{"action":"session","id":"1","y":24}', $action[0])
if ($msg.action -ne "session" -or $msg.id -ne "1" -or $msg.y -ne 24) { throw "Sidebar message failed." }
foreach ($resource in @("EstadoDoJogo.js", "sidebar.html")) {
    if ($resource -notin $assembly.GetManifestResourceNames()) { throw "Missing $resource." }
}
if (Get-ChildItem $dir -Recurse -Include *.cs,*.pdb,*.map,*.sln,Mapping.txt) { throw "Unexpected development files." }

# NSIS uses a temporary copy to remove the uninstaller itself.
$uninstaller = Join-Path $dir "Desinstalar.exe"
$process = Start-Process $uninstaller -ArgumentList "/S" -PassThru -Wait
if ($process.ExitCode -ne 0) { throw "Uninstall failed." }
for ($i = 0; $i -lt 30 -and (Test-Path $exe); $i++) { Start-Sleep -Seconds 1 }
if ((Test-Path $exe) -or (Test-Path $shortcut) -or (Get-Content $sentinel) -ne "preserved") {
    throw "Uninstall did not preserve the profile or clean the program."
}
