# IdlePanel

Projeto de código aberto sob a licença [MIT](LICENSE). Para participar, veja o [guia de contribuição](CONTRIBUTING.md) e a [política de segurança](SECURITY.md).

Abra de uma a quatro contas do PokéIdle na mesma janela. Cada sessão guarda seu próprio login, avisa quando a conexão cai e pode recarregar o jogo individualmente.

## Baixe o IdlePanel

As releases do GitHub têm instaladores para Mac e Windows. Confira as notas e o SHA-256 antes de instalar.

| Seu computador | Instalador |
| --- | --- |
| Mac com chip M1 ou posterior e macOS 14+ | [Baixar imagem de disco (.dmg)](https://github.com/Jadley/Idle-panel/releases/latest/download/IdlePanel-macOS-Apple-Silicon.dmg) |
| Windows 10/11 x64 (Intel ou AMD) | [Baixar instalador (.exe)](https://github.com/Jadley/Idle-panel/releases/latest/download/IdlePanel-Windows-x64-Setup.exe) |

As notas da versão e o arquivo com as somas SHA-256 estão na [release do GitHub](https://github.com/Jadley/Idle-panel/releases/latest).

## Instalar e jogar

**Mac**

1. Feche o IdlePanel se ele estiver aberto. Abra o arquivo `.dmg` e arraste **IdlePanel** para **Aplicativos**.
2. Abra o IdlePanel em **Aplicativos**. Entre com uma conta em cada tela.
3. Permita notificações se quiser receber alertas fora da janela. O app usa assinatura local. [Orientação da Apple para a primeira abertura](https://support.apple.com/pt-br/102445)

**Windows**

1. Feche a versão anterior e execute **IdlePanel-Windows-x64-Setup.exe**. O assistente instala o app para o seu usuário e cria o atalho no menu **Iniciar**.
2. Abra **IdlePanel** e entre com uma conta em cada lado. O app usa .NET Framework 4.8 e WebView2. Se faltar o WebView2, o próprio painel oferece o download oficial da Microsoft.
3. Para remover o app, use **Configurações → Aplicativos**. Os perfis ficam guardados para uma próxima instalação.

O instalador de Windows ainda não tem assinatura de editor. O fluxo de publicação testa instalação, reinstalação e remoção em uma máquina Windows do GitHub. O login no jogo e a verificação humana ainda aguardam confirmação em um PC de teste.

## Usar o painel

- **Escolher o número de telas.** Use **1T a 4T** na barra superior. Com três ou quatro telas, alterne entre grade e colunas.
- **Acompanhar o jogo.** A barra lateral reúne **Mercado**, **Bolsa/Auto**, **Combate** e **Contas**. A reposição automática de itens é opcional e configurável por conta.
- **Fechar a janela.** Use o ícone na bandeja do Windows ou na barra de menus do Mac para voltar ao painel ou escolher **Sair**.
- **Trocar o nome de uma conta ou ajustar os alertas.** No Windows, clique em **Sessões e monitor**. No Mac, use o botão de barra lateral no título da janela. Na aba **Contas**, clique no nome da conta, ajuste as opções e salve.
- **Recuperar uma conexão.** Com a recarga automática ligada, o app espera cerca de 30 segundos pela reconexão do jogo. Se a falha continuar, recarrega apenas o painel afetado. Sem internet, aguarda a rede voltar. Use **↻** para recarregar uma conta manualmente.
- **Voltar a jogar depois.** Basta reabrir o IdlePanel no mesmo computador. Cada perfil conserva sua sessão enquanto ela estiver válida no jogo. O monitor de quedas funciona com o app aberto e o computador acordado.

## Escolher a aparência (a partir da versão 0.5.0)

No canto superior direito, clique no ícone de aparência. O monitor indica **Sistema**, o sol indica **Claro** e a lua indica **Escuro**. **Sistema** acompanha o tema do computador. **Claro** e **Escuro** mantêm o painel na aparência escolhida. A troca é imediata, mantém as duas sessões abertas e fica salva para a próxima vez. O PokéIdle controla as cores da página do jogo.

Na barra lateral e nos cabeçalhos, **01** em violeta identifica a conta da esquerda e **02** em verde-lima identifica a da direita. Os números acompanham as contas mesmo depois de você renomeá-las.

O ícone **Dobra** representa as duas telas lado a lado. O tema claro combina marfim e reflexos de verde-lima. O escuro combina grafite e reflexos de violeta.

Na versão 0.6.0, cada cartão indica se a recarga é automática ou manual. Clique nele para ajustar a sessão. A etiqueta junto ao nome de cada conta mostra o estado atual da conexão.

![Ícone Dobra e barra lateral nos temas claro e escuro do IdlePanel](marca/aparencia.png)

## Adicionar extensões

As extensões **/hunt for PokeIdle** e **Auto Hunt for PokeIdle** são de terceiros. Os instaladores mais novos usam importação opcional. Obtenha a versão adequada de uma fonte confiável e importe seu ZIP ou pasta com `manifest.json` em **Contas → Extensões → Adicionar extensão**. No Mac, o suporte a extensões requer macOS 15.4 ou posterior. [Hunt](https://chromewebstore.google.com/detail/hunt-for-pokeidle/mhnplloljgchpfpcpbhmcokmnefodjnh) · [Auto Hunt](https://chromewebstore.google.com/detail/auto-hunt-for-pokeidle/njdfockaafkfolaocfkocpcieieokndb)

## Desenvolvimento

<details>
<summary><strong>Compilar ou testar a partir do código-fonte</strong></summary>

### Obter o projeto

```sh
git clone https://github.com/Jadley/Idle-panel.git
cd Idle-panel
```

### Mac

Com as ferramentas de linha de comando do Xcode instaladas, rode na raiz do repositório

```sh
./scripts/empacotar.sh
python3 scripts/instalador.py mac
```

Abra o DMG gerado em `dist/` e siga os passos de abertura no Mac. Para testar o isolamento das sessões e a recuperação de quedas com dados fictícios, rode `python3 test/nativo/testar.py` em uma sessão gráfica do macOS.

### Windows

Com Python 3, o SDK do .NET 8 ou posterior e o NSIS 3 (`makensis` no PATH) instalados, rode no PowerShell, na raiz do repositório

```powershell
py -3 scripts/empacotar-windows.py
py -3 scripts/instalador.py windows
```

O instalador aparece em `dist/`. O empacotamento restaura a versão do Obfuscar fixada no manifesto de ferramentas do projeto. Os mesmos scripts funcionam no Mac com `python3`. Para executar os testes de recuperação e, em um Windows x64 com WebView2, o teste gráfico com perfis temporários, use

```powershell
dotnet run --project test/windows/recuperacao/Teste.csproj
dotnet run --project test/windows/webview/TesteWebView.csproj -- (Resolve-Path caminho/para/extensao.zip).Path
```

</details>

## Publicar uma versão

Mantenedores publicam a partir de uma tag `vX.Y.Z` cujo commit esteja na `main`. A tag deve coincidir com as versões em `nativo/Info.plist`, `windows/IdlePanel.csproj` e `windows/app.manifest`. O fluxo compila os instaladores, testa a instalação no Windows e publica o `SHA256SUMS.txt` junto com os arquivos. Para pré-release, inclua um arquivo `BETA` em `downloads/vX.Y.Z/` antes de criar a tag.

A versão mais recente oferece atualização pelo GitHub. Os builds futuros exigem SHA-256 válido antes de abrir o instalador. No Mac, o atualizador abre a imagem de disco para a instalação pelo Finder.

## Licenças

O código próprio usa [MIT](LICENSE). Veja também os [avisos de terceiros](THIRD_PARTY_NOTICES.md).
