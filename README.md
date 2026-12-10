<div align="center">
  <img src="marca/simbolo.png" alt="Símbolo Dobra do IdlePanel" width="112">

  <h1>IdlePanel</h1>

  <p><strong>Até quatro contas do PokéIdle em uma janela.</strong></p>
  <p>Perfis separados, sessões salvas e recarga por conta no macOS e no Windows.</p>

  <p>
    <a href="#baixar">Baixar</a> ·
    <a href="#em-funcionamento">Ver o app</a> ·
    <a href="#usar-o-painel">Usar o painel</a> ·
    <a href="#desenvolvimento">Desenvolvimento</a> ·
    <a href="#contribuir">Contribuir</a>
  </p>
</div>

## Baixar

| Plataforma | Requisitos | Estável 0.8.0 | Beta 0.8.5 |
| :--- | :--- | :--- | :--- |
| **macOS** | Apple Silicon (M1 ou posterior), macOS 14+ | [Baixar DMG estável][mac-estavel] | [Baixar DMG beta][mac-beta] |
| **Windows** | Windows 10 ou 11 x64, .NET Framework 4.8 e WebView2 | [Baixar EXE estável][windows-estavel] | [Baixar EXE beta][windows-beta] |

As páginas das versões trazem as notas e o arquivo `SHA256SUMS.txt`. [Estável 0.8.0][release-estavel] · [Beta 0.8.5][release-beta]

<details>
<summary><strong>Instalar no Mac</strong></summary>

1. Encerre o IdlePanel se estiver aberto. Abra o DMG e arraste o app para **Aplicativos**.
2. Abra o IdlePanel e entre com uma conta por tela. Permita notificações se quiser receber alertas fora da janela.
3. O app usa assinatura local. Se o macOS pedir confirmação na primeira abertura, consulte a [orientação oficial da Apple](https://support.apple.com/pt-br/102445).

</details>

<details>
<summary><strong>Instalar no Windows</strong></summary>

1. Encerre a versão anterior. Execute o Setup e abra **IdlePanel** pelo menu **Iniciar**.
2. Se o WebView2 estiver ausente, o app oferece o download da Microsoft. Entre com uma conta por tela.
3. O instalador ainda não tem assinatura de editor. A instalação automatizada é testada no Windows. O login no jogo e a verificação humana aguardam validação manual em um PC.

</details>

## Em funcionamento

As capturas mostram o IdlePanel em execução com sessões e dados simulados.

![IdlePanel no tema escuro, com quatro sessões simuladas em grade e métricas na aba Farm](marca/capturas/quatro-sessoes-escuro.webp)

<details>
<summary><strong>Ver o tema claro com duas contas</strong></summary>

![IdlePanel no tema claro, com duas sessões simuladas lado a lado e a aba Contas](marca/capturas/duas-sessoes-claro.webp)

</details>

## Usar o painel

| Recurso | Onde encontrar |
| :--- | :--- |
| **Uma a quatro contas** | Escolha **1T** a **4T** na barra superior. Em **1T** e **2T**, use **Contas** para escolher quem aparece em cada tela. Com três ou quatro contas, organize a janela em grade ou colunas. Cada perfil guarda sua própria sessão. |
| **Alertas e reconexão** | Na aba **Contas**, abra as opções da sessão. Ative alertas e recarga automática ou use **↻** para recarregar aquela conta. |
| **Mercado e combate** | A barra lateral reúne **Mercado**, **Bolsa/Auto**, **Combate** e **Lives**. A reposição de itens é configurada por conta. |
| **Foco e aparência** | Amplie uma conta pelo cabeçalho da sessão. O ícone de aparência alterna entre **Sistema**, **Claro** e **Escuro**. |
| **Segundo plano** | Feche a janela para recolher o painel. Use a bandeja do Windows ou a barra de menus do Mac para voltar ao app ou escolher **Sair**. |

Para importar uma extensão, abra **Contas → Extensões → Adicionar extensão** e escolha um ZIP ou uma pasta com `manifest.json` de uma fonte confiável. O macOS requer a versão 15.4 ou posterior para essa função. [Extensões e avisos de terceiros](THIRD_PARTY_NOTICES.md)

A partir da beta 0.8.2, a compatibilidade do Auto Hunt 1.1.1 é aplicada à cópia local da extensão. Se ela já estiver instalada, basta abrir a versão atualizada. Em uma instalação nova, importe o ZIP original do autor.

## Desenvolvimento

```sh
git clone https://github.com/Jadley/Idle-panel.git
cd Idle-panel
```

<details>
<summary><strong>Build e testes no macOS</strong></summary>

Instale as ferramentas de linha de comando do Xcode e o Python 3.

```sh
./scripts/empacotar.sh
python3 scripts/instalador.py mac
python3 test/nativo/testar.py
```

O DMG fica em `dist/`. O teste do WebKit usa contas fictícias e precisa de uma sessão gráfica.

</details>

<details>
<summary><strong>Build e testes no Windows</strong></summary>

Instale o SDK do .NET 8 ou posterior, Python 3 e NSIS 3. Coloque o `makensis` no PATH.

```powershell
py -3 scripts/empacotar-windows.py
py -3 scripts/instalador.py windows
dotnet run --project test/windows/recuperacao/Teste.csproj
```

O Setup fica em `dist/`. Para testar a integração do WebView2 em um Windows x64, use um ZIP da extensão de teste obtido de uma fonte confiável.

```powershell
dotnet run --project test/windows/webview/TesteWebView.csproj -- (Resolve-Path caminho/para/extensao.zip).Path
```

</details>

<details>
<summary><strong>Publicar uma release</strong></summary>

Crie uma tag `vX.Y.Z` em um commit da `main`. Use a mesma versão em `nativo/Info.plist`, `windows/IdlePanel.csproj` e `windows/app.manifest`. O GitHub Actions compila os instaladores, testa a instalação no Windows e publica o SHA-256. Para criar uma pré-release, inclua um arquivo `BETA` em `downloads/vX.Y.Z/` antes da tag.

</details>

## Contribuir

Abra uma issue ou envie um pull request. Consulte o [guia de contribuição](CONTRIBUTING.md) e o [código de conduta](CODE_OF_CONDUCT.md). Para vulnerabilidades, use o [canal privado](SECURITY.md). Consulte também como o app trata [dados e privacidade](PRIVACIDADE.md).

O código próprio é licenciado sob [MIT](LICENSE). Consulte os [avisos de terceiros](THIRD_PARTY_NOTICES.md) e as [orientações de identidade visual](marca/IDENTIDADE.md#uso-do-nome-e-do-símbolo). O IdlePanel é um projeto independente para PokéIdle.

[mac-estavel]: https://github.com/Jadley/Idle-panel/releases/download/v0.8.0/IdlePanel-macOS-Apple-Silicon.dmg
[windows-estavel]: https://github.com/Jadley/Idle-panel/releases/download/v0.8.0/IdlePanel-Windows-x64-Setup.exe
[release-estavel]: https://github.com/Jadley/Idle-panel/releases/tag/v0.8.0
[mac-beta]: https://github.com/Jadley/Idle-panel/releases/download/v0.8.5/IdlePanel-macOS-Apple-Silicon.dmg
[windows-beta]: https://github.com/Jadley/Idle-panel/releases/download/v0.8.5/IdlePanel-Windows-x64-Setup.exe
[release-beta]: https://github.com/Jadley/Idle-panel/releases/tag/v0.8.5
