Esta versão aprimora o empacotamento do IdlePanel para os testes privados. Se você já usa o painel, feche o app antes de atualizar. Cada conta continua usando seu perfil local.

| Plataforma | Instalação |
| --- | --- |
| **Windows 10/11 x64** | Execute **IdlePanel-Windows-x64-Setup.exe** e abra **IdlePanel** pelo menu Iniciar. A instalação é por usuário. O app requer .NET Framework 4.8 e WebView2. |
| **Mac com M1 ou posterior, macOS 14+** | Abra **IdlePanel-macOS-Apple-Silicon.dmg**, arraste o app para **Aplicativos** e abra-o de lá. |

### O que mudou

- O executável próprio do Windows passou por ofuscação dos nomes internos. Os nomes usados pelas preferências salvas e pela barra lateral foram preservados.
- No Mac, a build de distribuição remove símbolos locais e de depuração antes da assinatura.
- O GitHub testa instalação, reinstalação, compatibilidade das preferências e desinstalação no Windows e verifica os dois anexos por SHA-256 antes da publicação.

O instalador Windows ainda não tem assinatura Authenticode. O app Mac usa assinatura local, sem notarização. O login no jogo e a verificação humana no Windows ainda precisam ser confirmados por um testador.
