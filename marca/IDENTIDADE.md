# IdlePanel

O símbolo Dobra representa as duas contas como telas ligadas pelo centro. A abertura violeta e o recorte horizontal na face verde-lima identificam o ícone do aplicativo. Na barra lateral, a face esquerda é um contorno violeta (#B7A6FF) e a direita é preenchida de verde-lima (#D2F36B) nos dois temas.

O tema claro usa marfim (#F6F7F3) com reflexos verde-sálvia. O escuro usa grafite (#202026) com reflexos violeta. Violeta (#B7A6FF) identifica a primeira conta e lima (#D2F36B) identifica a segunda. Sobre superfícies claras, os textos usam variações mais escuras dessas cores.

O nome acompanha o símbolo em peso seminegrito. Os números 01 e 02 têm largura fixa, repetindo no cabeçalho a identificação da sessão. Os estados de conexão têm rótulos próprios e ficam separados das cores de cada conta.

O espaço livre fica junto aos controles. Os cabeçalhos são compactos e as duas áreas de jogo têm a mesma largura. A aparência do painel pode seguir o sistema ou permanecer clara ou escura.

A Dobra foi escolhida entre três estudos, comparados também em tamanho de barra lateral. [Comparar Dobra, Vigia e Monograma](estudos/IdlePanel-opcoes.png)


## Componentes da lateral

A lateral do Mac e a do Windows carregam o mesmo arquivo local. As variáveis CSS no início do arquivo definem superfície, texto, borda, destaque de foco e as duas cores de sessão. O JavaScript recebe do aplicativo os nomes das contas, a opção de recarga e as extensões instaladas. Os jogos usam suas próprias WebViews e perfis. [Interface compartilhada](../interface/sidebar.html)

Os cartões usam um realce radial que acompanha o ponteiro. O foco por teclado recebe um contorno e a preferência por movimento reduzido troca o efeito por uma superfície estática. O fundo pontilhado aparece junto à borda inferior. Esses componentes foram desenhados para o IdlePanel com referência no catálogo do Nyxhora UI. [Spotlight](https://ui.nyxhora.com/docs/components/spotlight) · [Nyxhora UI](https://github.com/nyxhora/nyxhora-ui)

## Uso do nome e do símbolo

IdlePanel e o símbolo Dobra identificam a distribuição publicada neste repositório. Ao mencionar o projeto, indique a origem. Ao distribuir uma versão modificada, indique que se trata de um fork e identifique o responsável pela distribuição. Use nome e ícone próprios para evitar confusão com as releases oficiais.

Mantenha o aviso de autoria e a licença MIT nas cópias do código que distribuir. Imagens, marcas e conteúdo de terceiros seguem as permissões dos respectivos titulares. [Licença do código](../LICENSE) · [Avisos de terceiros](../THIRD_PARTY_NOTICES.md)
