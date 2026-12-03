# Changelog

## 1.3.1 — 03/12/2026

### Corrigido

- O menu aberto pela opção **Kwall** do desktop agora espera a liberação do
  clique que o abriu e fecha somente quando ocorre um novo clique fora dele ou
  de seus submenus.
- O contador do menu passa a mostrar o progresso sobre o total real de imagens
  da pasta, em vez do tamanho decrescente da fila ainda pendente.

### Verificado

- O autoteste passou em 36 verificações, incluindo clique externo sem
  fechamento prematuro e o total estável da coleção no contador.

## 1.3.0 — 03/12/2026

### Corrigido

- A configuração não é mais truncada diretamente durante cada troca. As
  gravações agora usam arquivo temporário, flush no disco, substituição atômica,
  checksum de integridade e uma reserva válida em `config.txt.bak`.
- Se uma tela azul ou queda de energia danificar `config.txt`, o Kwall recupera
  automaticamente a última cópia íntegra. A escolha de iniciar com o Windows,
  a rodada, as pastas e os ajustes manuais deixam de voltar ao estado inicial.
- A escrita do estado é serializada com a atualização da fila, eliminando uma
  disputa entre a troca em segundo plano e ações feitas pelo menu.
- O embaralhamento deixa de impor progressões artificiais sobre a ordem natural
  da pasta. Cada rodada usa um Fisher–Yates independente alimentado pelo gerador
  criptográfico do Windows, sem repetir arquivos antes de esgotar a coleção.
- Ao atualizar, somente as imagens ainda pendentes são reembaralhadas: as já
  exibidas na rodada atual continuam bloqueadas contra repetição.

### Adicionado

- A rodinha do mouse controla o zoom no editor manual, desde a imagem inteira
  até quatro vezes o preenchimento da tela.
- As setas **←/→** abrem o wallpaper anterior ou seguinte dentro do mesmo editor;
  o enquadramento da imagem deixada para trás é salvo antes da navegação.
- O zoom passa a ser lembrado junto da posição, pelo caminho e pela identidade
  SHA-256 do conteúdo da imagem.

### Verificado

- O autoteste passou em 34 verificações, incluindo recuperação a partir de uma
  configuração principal vazia, preservação de início automático, posição e
  zoom, ordens criptográficas independentes e zoom sem corte da imagem inteira.

## 1.2.3 — 01/11/2026

### Corrigido

- A fila aleatória restante é migrada imediatamente para a geração 3, sem
  repetir as imagens já exibidas. A nova ordem evita imagens vizinhas na ordem
  natural da pasta e interrompe progressões longas na mesma direção.
- Na primeira execução, o Kwall pergunta se deve iniciar junto com o Windows.
  **Sim** registra automaticamente o executável atual; **Não** remove uma entrada
  anterior e a escolha fica salva para não perguntar novamente.
- Exceções da interface deixam de derrubar silenciosamente a bandeja; elas são
  registradas em `%APPDATA%\Kwall\kwall.log` e o ciclo do aplicativo se recupera
  quando termina sem uma solicitação explícita de saída.
- Tarefas em segundo plano agora capturam um contexto válido da interface, sem
  descartar avisos ou uma reaplicação pendente durante a inicialização.
- O autoteste agora restaura o arquivo de configuração byte a byte, impedindo
  que uma compilação altere a rodada, o histórico ou o wallpaper atual.

### Adicionado

- O submenu de intervalo agora também oferece 15 e 20 segundos.
- O menu de contexto do papel de parede recebe a opção **Kwall**, que abre o
  mesmo menu completo da bandeja na posição atual do mouse.

### Verificado

- O autoteste passou em 32 verificações, incluindo antipadrões da ordem
  aleatória, comando do menu do desktop, retorno seguro à interface,
  preservação de caminhos com espaços e as duas respostas da pergunta inicial.

## 1.2.2 — 31/10/2026

### Corrigido

- A nova rodada agora mantém uma janela entre repetições: o quarto de imagens
  visto mais recentemente é afastado do começo da rodada seguinte.
- O histórico recente sobrevive ao reinício do aplicativo e é inicializado a
  partir da rodada atual ao atualizar da versão 1.2.0.
- A fila pendente da versão anterior é descartada uma única vez e recriada só
  com as imagens ainda não exibidas, sem reiniciar a rodada.
- A ordem completa da rodada anterior passa a ser persistida. A rodada seguinte
  não mantém nenhuma imagem na mesma posição nem repete uma transição consecutiva.

### Verificado

- A fila atual continua sem repetições: cada caminho aparece uma única vez por
  rodada, e a ordem restante não apresenta progressão pela ordem da pasta.

## 1.2.0 — 30/10/2026

### Alterado

- O aplicativo, executável, código-fonte, repositório e releases agora usam o
  nome **Kwall**.
- A configuração é movida de `%APPDATA%\KaelithWall` para `%APPDATA%\Kwall` na
  primeira execução. O cache antigo é removido depois que o novo wallpaper é
  aplicado com sucesso; nenhuma cópia de rollback é mantida.
- Nova vitrine bilíngue e responsiva, com demonstrações animadas e interativas
  da rodada sem repetição e do enquadramento manual.

### Compatibilidade

- O Kwall ainda reconhece a instância do nome antigo durante a transição para
  impedir dois trocadores de wallpaper simultâneos.

## 1.1.1 — 30/10/2026

### Corrigido

- A ordem aleatória agora mantém uma rodada verificável: todas as imagens da
  pasta são exibidas uma vez antes que qualquer uma possa se repetir.
- A fila embaralhada e o conjunto de imagens já exibidas sobrevivem ao reinício
  do aplicativo e às novas varreduras da pasta. Arquivos adicionados entram na
  rodada atual sem jogar fora a sequência restante; arquivos removidos deixam
  de bloquear o avanço.
- O embaralhamento usa números aleatórios criptográficos sem viés de módulo,
  evitando que novas execuções com sementes próximas produzam sequências
  parecidas.
- A posição manual passou a ser associada ao conteúdo da imagem, além do
  caminho. Renomear, mover ou copiar o mesmo arquivo não perde mais o
  enquadramento salvo.
- O estado da rodada só marca uma imagem como exibida depois que ela é aplicada
  com sucesso pelo Windows.

### Alterado

- Configurações antigas de posição são migradas automaticamente para a nova
  identidade por conteúdo, sem apagar a compatibilidade pelo caminho.
- A bateria `--autoteste` passou de 20 para 25 verificações, incluindo rodada
  completa sem repetição, retomada após reinício e enquadramento preservado
  entre caminhos diferentes.

## 1.1.0 — 28/10/2026

### Adicionado

- Editor manual de enquadramento em tela cheia: arraste a imagem e escolha
  **Aplicar** ou **Cancelar** antes de alterar o wallpaper.
- Posição de enquadramento persistente por imagem.
- Menu de pastas recentes na bandeja, sem duplicatas e com a pasta mais recente
  no topo.

### Alterado

- **Preencher** agora compõe o wallpaper já na resolução da tela, centralizado
  pelo mesmo cálculo usado no editor manual.
- A bateria `--autoteste` passou de 14 para 20 verificações.

### Corrigido

- Imagens marcadas como 72 DPI não são mais ampliadas em 33,33% durante a
  conversão; a cópia agora preserva as dimensões reais em pixels.
- A orientação EXIF é aplicada antes do enquadramento e da conversão.
- Uma solicitação para reaplicar o wallpaper feita durante outra troca não é
  mais descartada: o último pedido fica pendente e roda ao final.

## 1.0.0 — 28/10/2026

Primeira versão.

### Adicionado

- Trocador de papel de parede na bandeja do sistema, em arquivo único
  (`KaelithWall.cs`), compilado com o `csc.exe` do .NET Framework 4 que já vem
  no Windows — sem SDK, sem pacote, sem dependência. Exe de 232 KB.
- Menu da bandeja: Próximo, Anterior, Pausar/Retomar, Abrir local da imagem
  (abre o Explorer com o arquivo atual selecionado), ordem aleatória ou em
  sequência, intervalo (10 s a 1 h), ajuste na tela (preencher, ajustar,
  esticar, centralizar), escolher pasta, incluir subpastas, recarregar pasta.
  Clique duplo no ícone avança. O item do topo mostra o nome da imagem e a
  posição no ciclo.
- Ordem em sequência usa `StrCmpLogicalW`, a mesma comparação do Explorer:
  `9.jpg` vem antes de `10.jpg`.
- Ordem aleatória embaralha a lista inteira e percorre até o fim antes de
  repetir, em vez de sortear uma imagem por vez.
- Configuração em texto simples, em `%APPDATA%\KaelithWall\config.txt`.
- Ícone próprio em dez tamanhos (16 a 256), gerado de `logo.webp` pelo
  `fazer_ico.py`, com redução em alfa premultiplicado e desenho simplificado
  abaixo de 24 px.
- `--autoteste`: 14 verificações da lógica real, sem tocar no papel de parede.
  Sai com 0 se passou, 2 se falhou.

### Corrigido

- O texto do ícone na bandeja agora respeita o limite de 63 caracteres do
  Windows, inclusive com nomes de arquivo longos.
- A próxima imagem é decodificada e preparada por completo em um BMP de cache
  antes da troca. O wallpaper anterior permanece visível enquanto isso.
- O estado da imagem atual só é salvo depois que o Windows confirma que aplicou
  o novo wallpaper.
- O autoteste não altera mais a configuração do usuário.

### Desempenho

A preparação ocorre numa thread separada para manter o menu da bandeja
responsivo. Dois arquivos BMP são alternados em `%LOCALAPPDATA%\KaelithWall`,
evitando sobrescrever o arquivo que o Windows ainda está usando.

As medições anteriores pertenciam à implementação que entregava a imagem
original diretamente ao Windows e não representam esta versão. CPU, memória e
tempo de troca ainda precisam ser medidos novamente com o preparo em BMP.

### Testes

`--autoteste`: 14/14. Cobre varredura, ordem natural, Próximo, Anterior, volta
do ciclo nas duas pontas, embaralhamento sem perder nem repetir imagem, pausa,
intervalo e filtro de extensão.

### Pendente

- Atalhos globais de teclado
- Vários monitores com imagens diferentes
