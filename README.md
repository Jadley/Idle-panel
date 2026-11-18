# IdlePanel

Abra duas contas do PokéIdle lado a lado na mesma janela. Cada lado guarda seu próprio login, avisa quando a conexão cai e pode recarregar o jogo sem interromper a outra conta.

## Baixe o app

Para testar ou compartilhar o app, use a [página da versão 0.4.0](https://github.com/Jadley/Idle-panel/releases/tag/v0.4.0). Para baixar diretamente, escolha seu sistema na tabela. Como o repositório é privado, entre no GitHub com uma conta que tenha acesso ao projeto.

| Seu computador | Download da versão 0.4.0 |
| --- | --- |
| Windows 10 ou 11, processador x64 (Intel ou AMD) | [Baixar para Windows](https://github.com/Jadley/Idle-panel/releases/download/v0.4.0/Idle-panel-v0.4.0-Windows-x64.zip) |
| Mac com chip Apple Silicon (M1 ou posterior), macOS 14 ou mais recente | [Baixar para Mac](https://github.com/Jadley/Idle-panel/releases/download/v0.4.0/Idle-panel-v0.4.0-macOS-Apple-Silicon.zip) |

A versão 0.4.0 foi publicada com o nome **Idle-panel**. Os pacotes novos usam **IdlePanel**.

## Abrir no Windows

1. Baixe o ZIP para Windows na tabela acima.
2. No **Explorador de Arquivos**, clique com o botão direito no ZIP e escolha **Extrair tudo**. Mantenha os arquivos extraídos na mesma pasta.
3. Abra a pasta extraída e dê dois cliques em **IdlePanel.exe** (**Idle-panel.exe** na versão 0.4.0).
4. Se o app pedir o **Microsoft Edge WebView2 Runtime**, aceite abrir o instalador da Microsoft, conclua a instalação e abra o aplicativo novamente. O app também requer o .NET Framework 4.8 ou posterior.
5. Entre com a primeira conta à esquerda e com a segunda à direita. Se o jogo mostrar a verificação do Cloudflare, conclua-a no painel em que apareceu.

**Validação no Windows**

O pacote foi compilado e os testes da lógica de reconexão passaram. O login pelo Cloudflare e a interface ainda aguardam teste em um PC real. Depois de entrar, feche e reabra o app para conferir os dois logins. Com um Pokémon em campo, abra **/hunt** de cada lado. Por fim, clique em **↻** em uma conta e confira se a outra continua jogando.

## Abrir no Mac

1. Baixe o ZIP para Mac na tabela acima e dê dois cliques nele no **Finder**.
2. Se estiver atualizando, encerre o app antigo com **⌘Q**. Arraste **IdlePanel.app** (**Idle-panel.app** na versão 0.4.0) para **Aplicativos** e abra o app. As sessões salvas serão reutilizadas.
3. Na primeira utilização, entre com uma conta diferente em cada lado e conclua a verificação que o jogo apresentar.
4. Quando o macOS pedir permissão para notificações, escolha **Permitir** se quiser receber alertas de queda fora da janela.

O pacote para Mac usa assinatura local. Caso o macOS informe que não pôde verificar o desenvolvedor, confira o procedimento de primeira abertura da Apple. [Abrir apps com segurança no Mac](https://support.apple.com/pt-br/102445)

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
```

Abra o ZIP gerado em `dist/` e siga os passos de abertura no Mac. Para testar o isolamento das sessões e a recuperação de quedas com dados fictícios, rode `python3 test/nativo/testar.py` em uma sessão gráfica do macOS.

### Windows

Com Python 3 e o SDK do .NET 8 ou posterior instalados, rode no PowerShell, na raiz do repositório

```powershell
py -3 scripts/empacotar-windows.py
```

O ZIP aparece em `dist/`. O mesmo script funciona no Mac com `python3`. Para executar os testes de recuperação e, em um Windows x64 com WebView2, o teste gráfico com perfis temporários, use

```powershell
dotnet run --project test/windows/recuperacao/Teste.csproj
dotnet run --project test/windows/webview/TesteWebView.csproj -- (Resolve-Path downloads/Hunt-for-PokeIdle-1.0.20.zip).Path
```

</details>
