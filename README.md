# IdlePanel

Abra duas contas do PokéIdle lado a lado na mesma janela. Cada lado guarda seu próprio login, avisa quando a conexão cai e pode recarregar o jogo sem interromper a outra conta.

## Baixe o IdlePanel

A versão 0.6.2 tem instaladores para Mac e Windows. Para acessar a release no repositório privado, entre no GitHub com uma conta convidada.

| Seu computador | Instalador |
| --- | --- |
| Mac com chip M1 ou posterior e macOS 14+ | [Baixar imagem de disco (.dmg)](https://github.com/Jadley/Idle-panel/releases/latest/download/IdlePanel-macOS-Apple-Silicon.dmg) |
| Windows 10/11 x64 (Intel ou AMD) | [Baixar instalador (.exe)](https://github.com/Jadley/Idle-panel/releases/latest/download/IdlePanel-Windows-x64-Setup.exe) |

As notas da versão e o arquivo com as somas SHA-256 estão na [release do GitHub](https://github.com/Jadley/Idle-panel/releases/latest).

## Instalar e jogar

**Mac**

1. Feche o IdlePanel se ele estiver aberto. Abra o arquivo `.dmg` e arraste **IdlePanel** para **Aplicativos**.
2. Abra o IdlePanel em **Aplicativos**. Entre com uma conta em cada lado.
3. Permita notificações se quiser receber alertas fora da janela. O app usa assinatura local. [Orientação da Apple para a primeira abertura](https://support.apple.com/pt-br/102445)

**Windows**

1. Feche a versão anterior e execute **IdlePanel-Windows-x64-Setup.exe**. O assistente instala o app para o seu usuário e cria o atalho no menu **Iniciar**.
2. Abra **IdlePanel** e entre com uma conta em cada lado. O app usa .NET Framework 4.8 e WebView2. Se faltar o WebView2, o próprio painel oferece o download oficial da Microsoft.
3. Para remover o app, use **Configurações → Aplicativos**. Os perfis ficam guardados para uma próxima instalação.

O instalador de Windows ainda não tem assinatura de editor. O fluxo de publicação testa instalação, reinstalação e remoção em uma máquina Windows do GitHub. O login no jogo e a verificação humana ainda aguardam confirmação em um PC de teste.

## Usar as duas contas

- **Trocar o nome de uma conta ou ajustar os alertas.** No Windows, clique em **Sessões e extensões**. No Mac, use o botão de barra lateral no título da janela. Clique no nome da conta, ajuste as opções e salve.
- **Recuperar uma conexão.** Com a recarga automática ligada, o app espera cerca de 30 segundos pela reconexão do jogo. Se a falha continuar, recarrega apenas o painel afetado. Sem internet, aguarda a rede voltar. Use **↻** para recarregar uma conta manualmente.
- **Voltar a jogar depois.** Basta reabrir o IdlePanel no mesmo computador. Cada perfil conserva sua sessão enquanto ela estiver válida no jogo. O monitor de quedas funciona com o app aberto e o computador acordado.

## Escolher a aparência (a partir da versão 0.5.0)

No canto superior direito, clique no ícone de aparência. O monitor indica **Sistema**, o sol indica **Claro** e a lua indica **Escuro**. **Sistema** acompanha o tema do computador. **Claro** e **Escuro** mantêm o painel na aparência escolhida. A troca é imediata, mantém as duas sessões abertas e fica salva para a próxima vez. O PokéIdle controla as cores da página do jogo.

Na barra lateral e nos cabeçalhos, **01** em violeta identifica a conta da esquerda e **02** em verde-lima identifica a da direita. Os números acompanham as contas mesmo depois de você renomeá-las.

O ícone **Dobra** representa as duas telas lado a lado. O tema claro combina marfim e reflexos de verde-lima. O escuro combina grafite e reflexos de violeta.

Na versão 0.6.0, cada cartão indica se a recarga é automática ou manual. Clique nele para ajustar a sessão. A etiqueta junto ao nome de cada conta mostra o estado atual da conexão.

![Ícone Dobra e barra lateral nos temas claro e escuro do IdlePanel](marca/aparencia.png)

## Ativar a extensão /hunt

A **/hunt for PokeIdle**, de Liang, mostra um ranking de locais de caça para o Pokémon em campo. No Windows, o pacote já inclui a versão 1.0.20 e a ativa nas duas contas na primeira abertura. [Página da extensão](https://chromewebstore.google.com/detail/hunt-for-pokeidle/mhnplloljgchpfpcpbhmcokmnefodjnh)

No **macOS 15.4 ou posterior**, faça a instalação uma vez para as duas contas.

1. Baixe a [extensão /hunt em ZIP](downloads/Hunt-for-PokeIdle-1.0.20.zip?raw=true).
2. Na barra lateral do IdlePanel, abra **Extensões → Adicionar extensão…**. Escolha o ZIP. Se o navegador já o tiver extraído, selecione a pasta que contém `manifest.json`.
3. Clique em **Ativar nas duas**. Recarregue cada conta com **↻** quando for conveniente para a sua partida.
4. Com um Pokémon em campo, clique em **/hunt** acima dele. Cada conta guarda suas próprias preferências de ordenação.

<details>
<summary><strong>Compilar ou testar a partir do código-fonte</strong></summary>

### Obter o projeto

```sh
git clone git@github.com:Jadley/Idle-panel.git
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
dotnet run --project test/windows/webview/TesteWebView.csproj -- (Resolve-Path downloads/Hunt-for-PokeIdle-1.0.20.zip).Path
```

</details>

## Publicar uma versão

Copie os dois instaladores validados de `dist/` para `downloads/vX.Y.Z/`, usando a versão dos manifests do Mac e do Windows. Na mesma pasta, escreva as mudanças em `NOTAS.md` e gere `SHA256SUMS.txt` com `shasum -a 256 *.dmg *.exe > SHA256SUMS.txt`. Ao enviar as notas para `main`, o GitHub Actions prepara um rascunho, baixa e compara os anexos e publica a release. Os nomes estáveis dos instaladores mantêm os links de download da versão mais recente.

A build do Windows ofusca os nomes internos do executável próprio. A do Mac remove símbolos de depuração e símbolos locais. O código-fonte nativo, os arquivos PDB e o mapa da ofuscação ficam fora dos instaladores. HTML e JavaScript usados pela WebView continuam acessíveis a quem inspecionar o aplicativo.
