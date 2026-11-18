# Painel PokéIdle no Chrome

Esta extensão local usa duas janelas do Chrome com perfis separados. Cada conta mantém sua própria sessão do jogo. A verificação do Cloudflare acontece na página normal do PokéIdle.

## Instalar em cada perfil

1. Abra o menu de perfis do Chrome. Use dois perfis existentes ou crie dois perfis locais, como **PokéIdle 1** e **PokéIdle 2**.
2. No primeiro perfil, abra `chrome://extensions`, ative **Modo do desenvolvedor** e clique em **Carregar sem compactação**.
3. Selecione a pasta `chrome` deste projeto, ou a pasta extraída do ZIP que contém o arquivo `manifest.json`.
4. Repita os passos 2 e 3 no segundo perfil.

## Usar

1. Abra [PokéIdle](https://pokeidle.io/app) e entre manualmente em uma conta em cada perfil.
2. No menu de extensões, abra **Painel PokéIdle**. Escolha **À esquerda** na primeira janela e **À direita** na segunda. Se quiser, fixe o ícone na barra do Chrome.
3. Deixe as janelas abertas e o Mac acordado enquanto a hunt roda. Para receber banners, habilite as notificações do Google Chrome nos Ajustes do Sistema.

A extensão detecta a perda de conexão pelo aviso que o jogo registra na tela. Se o jogo não voltar sozinho, a primeira tentativa de recarga ocorre após cerca de 30 segundos, com intervalos maiores nas tentativas seguintes. A extensão pausa as recargas automáticas quando o jogo volta para o login ou exibe um aviso que precisa de intervenção. Depois de uma queda, o próprio jogo pode exigir que você inicie a hunt de novo.
