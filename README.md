# Painel PokéIdle para Mac

O Painel abre duas contas do PokéIdle lado a lado na mesma janela. Cada lado usa uma WKWebView nativa e um perfil persistente do WebKit. Esta versão requer um Mac com Apple Silicon e macOS 14 ou posterior.

## Abrir e jogar

1. Extraia `Painel-PokeIdle-v0.4.0-macOS-Apple-Silicon.zip` e abra **Painel PokéIdle.app**. Você também pode mover o aplicativo para **Aplicativos**.
2. Entre com uma conta diferente de cada lado e conclua a verificação do jogo quando ela aparecer. Ao atualizar da versão 0.3, o Painel reutiliza automaticamente os seus dois perfis.
3. Ao fechar e reabrir, cada lado recupera os dados da própria sessão. O PokéIdle pode pedir um novo login se a sessão expirar.

## Barra lateral e sessões

Use o botão de barra lateral no título da janela. Em **Sessões**, clique em uma conta para alterar o nome, os alertas ou a recarga automática. As preferências são independentes e ficam salvas no Mac.

## Extensões nas duas contas

Em Macs com macOS 15.4 ou posterior, abra **Extensões → Adicionar extensão…** na barra lateral. Selecione a pasta da extensão ou um ZIP com o arquivo `manifest.json` na raiz. Confira o nome, os sites e as permissões solicitadas e clique em **Ativar nas duas**. O Painel copia o pacote e restaura as extensões ativas a cada abertura. Cada conta mantém os próprios cookies e os dados da extensão.

Quando quiser aplicar a mudança à partida já aberta, use ↻ em cada cabeçalho. Clique no nome da extensão na barra para desativar, remover ou abrir a ação dela em uma conta, quando disponível. A instalação aceita WebExtensions compatíveis com o WebKit. Uma extensão que dependa de APIs exclusivas do Chrome pode precisar de adaptação. Links da Chrome Web Store não são um formato de importação.

## Quando a conexão cai

O cabeçalho identifica a conta afetada, exibe a contagem até a recarga e oferece o botão ↻ para recarga manual. O Painel emite um som e envia uma notificação se o macOS permitir. Para receber banners, permita notificações quando o sistema perguntar.

O Painel acompanha os avisos visíveis de desconexão do jogo, as falhas de carregamento da página e a disponibilidade da rede do Mac. Ele dá ao jogo cerca de 30 segundos para se reconectar. Se a falha persistir, reabre a página daquela conta. Nas tentativas seguintes, o intervalo aumenta para 60, 120 e até 180 segundos. A outra conta continua jogando.

Sem rede, o Painel espera. Se o jogo voltar sozinho, a recarga pendente é cancelada. A tela de login, a verificação de acesso e os avisos que pedem uma ação sua ficam disponíveis para você responder. O monitor funciona enquanto o aplicativo está aberto e o Mac está acordado.

## Gerar o ZIP

No Mac, com as ferramentas de linha de comando do Xcode instaladas, execute na pasta do projeto

```sh
./scripts/empacotar.sh
```

O ZIP aparece em `dist/`. A compilação usa o SDK do macOS e assinatura local. O código da versão atual está em `nativo/`.

Para testar o isolamento dos perfis, a persistência entre aberturas e a recuperação de uma queda com um jogo fictício, execute `python3 test/nativo/testar.py` em uma sessão gráfica do macOS. O teste cria e remove dois perfis exclusivos.
