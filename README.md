# redplay-client
## Launcher Windows — build 5 / versão 2.3

O código-fonte do launcher está em `desktop/RedPlayGamesLauncher/`. Para gerar o executável e o ZIP x64 no ambiente de build, use `./desktop/RedPlayGamesLauncher/publish.sh`.

### Atualizações desta versão

- Atualiza a identidade visual para Brasil Play Red (BPR), incluindo o ícone do launcher e o atalho da Área de Trabalho.
- Solicita aceite dos Termos de Uso e da Política de Privacidade antes de liberar Instalar e Jogar.
- Mantém o menu de Binds sobre o GTA sem ativar a janela do overlay, evitando minimizar o jogo; libera o cursor e restaura seu recorte ao fechar.
- Fecha o launcher antigo após a substituição, remove `RedPlayGamesLauncher.exe` e apaga atalhos `RedPlay*.lnk` antes de criar `Brasil Play Red.lnk`.
- Mantém o autoatualizador como executável auxiliar e publica o launcher Windows x64 em arquivo único.

### Manifesto de atualização

Antes de distribuir o build 5 / versão 2.3, publique o EXE e o pacote de dados v2 e confira os links e hashes reais em `version_pc.json`. Este commit registra o código-fonte e a documentação; ele não publica um release nem altera esses endereços.
