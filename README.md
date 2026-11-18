# Painel PokéIdle para Mac e Windows

O Painel abre duas contas do PokéIdle lado a lado na mesma janela. Cada conta tem seu próprio perfil persistente. No Mac, o Painel usa o WebKit e requer Apple Silicon com macOS 14 ou posterior. No Windows, usa o Microsoft Edge WebView2.

## Abrir no Windows

1. Extraia todo o arquivo `Painel-PokeIdle-v0.4.0-Windows-x64.zip` para uma pasta e abra **PainelPokeIdle.exe**. A versão tem como alvo Windows 10 e 11 de 64 bits (x64), com .NET Framework 4.8 e WebView2 Evergreen. Se o runtime WebView2 estiver ausente, o Painel oferece o instalador da Microsoft.
2. Entre uma vez em cada conta no PC e conclua a verificação do jogo quando ela aparecer. As sessões e preferências ficam em `%LOCALAPPDATA%\JadLabs\PainelPokeIdle`. Cada computador mantém seus próprios logins.
3. A extensão **/hunt 1.0.20**, de Liang, acompanha o ZIP e é ativada para os dois perfis no primeiro uso. Com um Pokémon em campo, clique em **/hunt** acima dele. Em **Sessões e extensões**, clique na extensão para ativar, desativar ou remover. Para importar outra, selecione seu ZIP ou o arquivo `manifest.json` de uma pasta descompactada. Os efeitos na página aparecem após a próxima recarga. O painel Windows dá suporte às extensões que atuam dentro da página. [Página da /hunt](https://chromewebstore.google.com/detail/hunt-for-pokeidle/mhnplloljgchpfpcpbhmcokmnefodjnh)

Em **Sessões e extensões**, clique no nome de uma conta para editar nome, alertas e recarga. O Windows exibe os alertas pela área de notificação e respeita as configurações de notificações do sistema.

## Abrir no Mac

1. Extraia `Painel-PokeIdle-v0.4.0-macOS-Apple-Silicon.zip` e abra **Painel PokéIdle.app**. Você também pode mover o aplicativo para **Aplicativos**.
2. Entre com uma conta diferente de cada lado e conclua a verificação do jogo quando ela aparecer. Ao atualizar da versão 0.3, o Painel reutiliza automaticamente os seus dois perfis.
3. Ao fechar e reabrir, cada lado recupera os dados da própria sessão. O PokéIdle pode pedir um novo login se a sessão expirar.

## Barra lateral no Mac

Use o botão de barra lateral no título da janela. Em **Sessões**, clique em uma conta para alterar o nome, os alertas ou a recarga automática. As preferências são independentes e ficam salvas no Mac.

## Extensões no Mac

Em Macs com macOS 15.4 ou posterior, abra **Extensões → Adicionar extensão…** na barra lateral. Selecione a pasta da extensão ou um ZIP com o arquivo `manifest.json` na raiz. Confira o nome, os sites e as permissões solicitadas e clique em **Ativar nas duas**. O Painel copia o pacote e restaura as extensões ativas a cada abertura. Cada conta mantém os próprios cookies e os dados da extensão.

Quando quiser aplicar a mudança à partida já aberta, use ↻ em cada cabeçalho. Clique no nome da extensão na barra para desativar, remover ou abrir a ação dela em uma conta, quando disponível. A instalação aceita WebExtensions compatíveis com o WebKit. Uma extensão que dependa de APIs exclusivas do Chrome pode precisar de adaptação. Links da Chrome Web Store não são um formato de importação.

## Quando a conexão cai

O cabeçalho identifica a conta afetada, exibe a contagem até a recarga e oferece o botão ↻ para recarga manual. O Painel emite um som e envia uma notificação se o sistema permitir.

O Painel acompanha os avisos visíveis de desconexão do jogo, as falhas de carregamento da página e a disponibilidade da rede do computador. Ele dá ao jogo cerca de 30 segundos para se reconectar. Se a falha persistir, reabre a página daquela conta. Nas tentativas seguintes, o intervalo aumenta para 60, 120 e até 180 segundos. A outra conta continua jogando.

Sem rede, o Painel espera. Se o jogo voltar sozinho, a recarga pendente é cancelada. A tela de login, a verificação de acesso e os avisos que pedem uma ação sua ficam disponíveis para você responder. O monitor funciona enquanto o aplicativo está aberto e o computador está acordado.

## Gerar o ZIP

No Mac, com as ferramentas de linha de comando do Xcode instaladas, execute na pasta do projeto

```sh
./scripts/empacotar.sh
```

O ZIP aparece em `dist/`. A compilação usa o SDK do macOS e assinatura local. O código da versão Mac está em `nativo/`.

Para testar o isolamento dos perfis, a persistência entre aberturas e a recuperação de uma queda com um jogo fictício, execute `python3 test/nativo/testar.py` em uma sessão gráfica do macOS. O teste cria e remove dois perfis exclusivos.

Para gerar o ZIP do Windows em um Mac ou PC com Python 3 e o SDK do .NET 8 ou posterior, execute na raiz

```sh
python3 scripts/empacotar-windows.py
```

No Windows também funciona com `py -3` no lugar de `python3`. O script compila `windows/PainelPokeIdle.csproj`, inclui o carregador WebView2 x64 e confere o SHA-256 da /hunt antes de montar o ZIP em `dist/`. Para usar uma cópia já baixada da extensão, passe `--hunt-zip caminho/para/Hunt-for-PokeIdle-1.0.20.zip`.

O teste da lógica de reconexão roda em qualquer sistema com `dotnet run --project test/windows/recuperacao/Teste.csproj`. O teste gráfico abaixo requer Windows x64 com WebView2. Ele usa duas sessões temporárias e uma página fictícia para verificar a barra /hunt, a persistência e a recarga de uma conta.

```powershell
dotnet run --project test/windows/webview/TesteWebView.csproj -- "C:\caminho\Hunt-for-PokeIdle-1.0.20.zip"
```
