# Launcher Brasil Play Red para Windows

Projeto desktop em C# / Avalonia para Windows 10/11 x64. A identidade visual usa a logo e a imagem de fundo oficiais fornecidas para o Brasil Play Red.

## Publicar no Linux

Com .NET 8 e ImageMagick (`magick` ou `convert`) instalados:

```bash
./publish.sh
```

O executável e o ZIP prontos para baixar ficam em `generated-artifacts/launcher/win-x64/BrasilPlayRedLauncher.exe` e `generated-artifacts/launcher/BrasilPlayRedLauncher-win-x64.zip`.

## O que o launcher faz

- Consulta o protocolo UDP de informações SA-MP em `149.56.41.51:7770` a cada cinco segundos.
- Usa a pasta padrão `%LOCALAPPDATA%\BrasilPlayRed\Client` e baixa o pacote completo do GitHub Releases: `https://github.com/bradescoseguros1992-max/redplay-client/releases/download/v1.0/data.zip`.
- Limpa downloads parciais antigos, reutiliza o pacote válido em cache e segue redirecionamentos para o CDN do GitHub.
- Extrai diretamente na pasta automática com validação de caminhos e limites de 15 GB / 50.000 arquivos; exige `gta_sa.exe` e `samp.exe` na raiz do ZIP e na pasta instalada. Configurações antigas de `%LOCALAPPDATA%\RedPlayGames` são reaproveitadas sem mover a pasta `Client` já instalada.
- Antes de iniciar, valida `gta_sa.exe` e `samp.exe` na pasta selecionada, grava o nickname em `HKCU\Software\SAMP\PlayerName` e atualiza `HKCU\Software\SAMP\gta_sa_exe` com o caminho absoluto de `gta_sa.exe`. Inicia `samp.exe 149.56.41.51:7770` com a pasta do cliente como diretório de trabalho.
- Permite binds F2–F12, números, NumPad, letras autorizadas e Insert/Delete/Home/End com entrada Unicode via `SendInput`, independente do layout ABNT2. Pausa os atalhos durante o chat aberto por T, F6 ou /.
- Inclui menu radial configurável por tecla (Z por padrão) ou botão do meio; apresenta até seis comandos com ícones vetoriais no lado esquerdo, centralizados verticalmente, sem ativar nem minimizar o jogo.
- Consulta `version_pc.json` imediatamente e a cada dois minutos sem cache. Exibe avisos na página inicial, usa notificação da bandeja quando o launcher está oculto e um banner sem foco durante o jogo.
- Atualiza automaticamente o executável quando `versao_codigo` supera o código da versão atual e atualiza a data quando `data_versao` supera a versão instalada. Os links são limitados a releases HTTPS do repositório oficial, com validação de SHA-256 quando informada.
- A aba Binds permite capturar a tecla individualmente e selecionar a tecla do menu radial; os atalhos de letras/números pausam até Enter ou Esc quando o chat é aberto por T, F6 ou /.
- Prepara microfone, volume 100 e dispositivo padrão em arquivos SampVoice JSON/INI conhecidos e no `svconfig.bin` v1.0.0 reconhecido; formatos binários desconhecidos são preservados.
- Abre Instagram, WhatsApp, Kwai, Facebook, TikTok/Notícias e YouTube pelos links oficiais configurados.
- Exibe o crédito clicável de Sullver Design; configurações avançadas aparecem como “Em breve”.
- Detecta pastas/arquivos incompatíveis e oferece movê-los para uma quarentena local reversível. Não apaga esses itens silenciosamente.
- Monitora a pasta do jogo durante a sessão e permanece na bandeja do Windows; o X oculta o launcher e a bandeja oferece “Abrir Brasil Play Red” e “Sair totalmente”.

## Melhorias recentes

- Troca o monograma antigo pela logo BPR fornecida e usa essa arte no ícone do executável e da bandeja.
- Usa a nova imagem da cidade como fundo da janela.
- Atualiza os textos e metadados visíveis para “Brasil Play Red”.
- Oculta o endereço do servidor e o IP nas telas do launcher. A conexão continua usando o endpoint configurado internamente.
- Mantém o GTA em primeiro plano ao abrir o menu radial; libera o cursor para seleção e restaura seu recorte ao fechar por X, Esc, clique direito ou pela tecla que o abriu.
- Gera `BrasilPlayRedLauncher.exe` e o ZIP `BrasilPlayRedLauncher-win-x64.zip`; o atualizador ainda aceita instalações com o nome antigo.
- Cria ou atualiza um atalho “Brasil Play Red” na Área de Trabalho sem deixar uma cópia antiga do launcher.
- Remove a antiga tela de configurações e mostra “Configurações avançadas em breve” ao passar o mouse ou clicar.
- Solicita aceite local dos Termos de Uso e da Política de Privacidade antes de liberar Instalar e Jogar.
- Atualiza a logo BPR no atalho e pede ao Windows para atualizar o cache do ícone.
- Oculta caminhos locais da confirmação de instalação.

### Versão atual: código 5 / nome 2.3

- Usa AssemblyVersion e FileVersion `5.0.0.0` e InformationalVersion `2.3`; o rodapé e os User-Agent acompanham a versão.
- Atualiza o fallback do auto-update para o release `pc-launcher-v2.3` e o executável `BrasilPlayRedLauncher.exe`.
- O menu radial usa `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`; os cliques não ativam o overlay e o jogo permanece em primeiro plano.
- O autoatualizador grava o novo arquivo como `BrasilPlayRedLauncher.exe` e remove o EXE legado; ao iniciar, apaga os atalhos `RedPlay*.lnk` da Área de Trabalho antes de criar o atalho atual.
- A primeira abertura pede aceite dos termos e da política, salva a escolha localmente e só então inicia as verificações e libera os botões.
- Antes de publicar, configure o `version_pc.json` do GitHub com `versao_codigo: 5`, `versao_nome: "2.3"`, `data_versao: "2"`, e os links reais do EXE e do `data.zip` v2. O arquivo remoto não é alterado por este build.

## Histórico de atualização anterior

### Correção do botão JOGAR

- O launcher deixa de depender de um caminho antigo salvo por outra instalação do SA-MP.
- Antes de iniciar o jogo, grava o caminho absoluto da pasta atual em `HKCU\Software\SAMP\gta_sa_exe`.
- Grava também o nickname em `HKCU\Software\SAMP\PlayerName`.
- Define a pasta selecionada do cliente como diretório de trabalho de `samp.exe` e conecta em `149.56.41.51:7770`.
- Confirma que `gta_sa.exe` e `samp.exe` existem na pasta antes da inicialização.

### Versão anterior: código 4 / nome 2.2

- Define `AssemblyVersion` e `FileVersion` como `4.0.0.0` (código 4) e `InformationalVersion` como `2.2`.
- Atualiza o rodapé para exibir “Versão 2.2”, identifica as requisições HTTP com 2.2 e aponta o URL de contingência para o release `pc-launcher-v2.2`.
- Mantém o build Windows x64 self-contained, single-file, com bibliotecas nativas embutidas, Obfuscar e símbolos de depuração desativados.
- SHA-256 do executável atualizado: `b8f44d3b5f49b919ec1466b6c117f95f69a0d7c05d4edb3af54b5feef3c94ff8`.
- O pacote ZIP está dividido em seis partes no repositório GitHub; use `release/assemble-launcher.bat` para reconstituí-lo e extrair o EXE.
- O `version_pc.json` público continua inalterado; atualize-o somente depois de publicar um release que contenha `BrasilPlayRedLauncher.exe`.

## Limites importantes de integridade e download

O manifesto é uma referência local criada depois da instalação; ele detecta mudanças posteriores, mas não comprova que os arquivos vieram do publicador oficial. Para autenticação real dos arquivos, publique os SHA-256 oficiais fora do pacote e configure-os como referência confiável.

Se o download direto for bloqueado, use o botão para abrir o link do pacote no navegador. O launcher monitora `%USERPROFILE%\\Downloads` e instala automaticamente quando detectar o `data.zip` concluído.

O monitor de integridade fica silencioso enquanto `gta_sa.exe` ou `samp.exe` estiver aberto e só restaura a janela depois que ambos terminarem.

Algumas versões do SampVoice recebem a tecla Push-to-Talk do servidor, não de um arquivo local. Se o servidor sobrescrever a tecla, defina B também na configuração SampVoice do servidor.

O script publica a versão de código 5, nome 2.3, com Obfuscar e sem símbolos de depuração. A assinatura Authenticode é opcional e só acontece quando as chaves `REDPLAY_SIGNING_CERT_PEM_B64` e `REDPLAY_SIGNING_KEY_PEM_B64` estão configuradas em Replit Secrets e `osslsigncode` está disponível no ambiente. A chave privada nunca deve ser salva no repositório. Um certificado autoassinado não elimina o aviso SmartScreen para outros computadores.
