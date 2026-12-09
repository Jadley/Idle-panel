# Dados e privacidade

## No dispositivo

O IdlePanel usa perfis separados do WebKit no macOS e do WebView2 no Windows. O motor de navegação mantém cookies e armazenamento de sessão no perfil local. No Windows, os perfis e as preferências ficam abaixo de `%LOCALAPPDATA%\JadLabs\PainelPokeIdle`. Trate essas pastas como dados privados.

A aba Lives mantém as últimas 500 variações confirmadas por perfil no arquivo local `variacoes-lives.json`. Cada entrada contém o perfil local, a plataforma, o canal, a data e os saldos anterior e atual. O arquivo fica na pasta de dados do app e não inclui credenciais.

Use os próprios formulários dos serviços para entrar e sair. Uma extensão importada pode ler ou alterar páginas abrangidas pelas permissões que solicita. Revise a origem e as permissões antes de ativá-la. Revogue sessões também no serviço se suspeitar de exposição.

## Conexões externas

- Os painéis do jogo navegam no PokéIdle. A aba de mercado também consulta serviços da comunidade para a lista de encomendas.
- Ao usar Lives, as WebViews acessam Twitch ou Kick. O recurso usa credenciais de sessão desses serviços para operações da própria central.
- O atualizador consulta as releases do GitHub. O SHA-256 verifica a integridade do arquivo baixado. A assinatura do editor e a notarização são controles separados.

## Material público

Use contas e dados fictícios em screenshots, exemplos, issues e PRs. Exclua tokens, cookies, prompts privados, conversas, configurações locais de assistentes e IDs privados de projetos. Antes de anexar um log ou uma captura, revise o texto, os metadados e o conteúdo visível. Use o endereço `noreply` do GitHub se quiser manter seu e-mail fora dos novos commits.

Se uma credencial aparecer em conteúdo público, revogue ou rotacione no serviço emissor e avise o mantenedor pelo canal privado. Trate também cópias em comentários, anexos, logs ou forks quando aplicável. [Reportar uma exposição](SECURITY.md) · [Privacidade do e-mail Git no GitHub](https://docs.github.com/en/account-and-profile/how-tos/email-preferences/setting-your-commit-email-address)
