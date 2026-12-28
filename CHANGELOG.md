# Changelog

Todas as mudanças relevantes deste projeto são documentadas neste arquivo.

O formato segue [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e o projeto adota [Semantic Versioning](https://semver.org/lang/pt-BR/).

## [Não lançado]

## [0.8.1] — 2026

### Corrigido
- "Conforto": o alvo que desce quando a sala demora a esfriar agora volta depois que ela esfria. Antes ficava 1 ou
  2 °C mais baixo até o ar parar de esfriar, deixando a sala mais fria do que o pedido.
- "Conforto": com a sala dentro da faixa, a tela agora mostra a temperatura em que o ar está quando ela é diferente
  da máxima escolhida.

## [0.8.0] — 2026

### Adicionado
- "Ausente" → "Esfriar mesmo na ausência" pode olhar a placa de vídeo (NVIDIA): com a GPU em carga valem as
  temperaturas de sempre; ociosa, a sala pode ir até 29 °C e esfria só até 27 °C. Vem desligado.

### Mudado
- A umidade pesa menos na sensação: 10 pontos contam 0,3 °C, e não mais quase 1 °C, como indicam os estudos de
  conforto térmico. Em dia úmido o ar esfria menos; em dia seco, um pouco mais.

## [0.7.1] — 2026

### Mudado
- "Esfriar mesmo na ausência" agora esfria sem o modo econômico. Com ele, a sala levou de 106 a 125 min para
  cair 2 °C e o ar desligou pelo prazo antes de chegar aos 24 °C; sem ele, a mesma queda leva de 16 a 42 min.

## [0.7.0] — 2026

### Adicionado
- "Ausente" pode esfriar a sala mesmo sem ninguém: se dentro passar de 27 °C, liga em Frio econômico, vai até
  24 °C e desliga. Vale em qualquer dia e horário, com o PC ligado. Vem desligado; ative em Regras → Ausente →
  "Esfriar mesmo na ausência", onde também dá para mudar as duas temperaturas.

## [0.6.5] — 2026

### Mudado
- O turbo do "Conforto" não é mais cortado depois de 5 min sem mexer no teclado ou no mouse: ele continua por até
  15 min sem uso. Com a tela bloqueada, ainda sai na hora.

### Corrigido
- Quando a secagem terminava sem ninguém usando o PC, o "Conforto" podia começar um turbo ou pôr o ar em Quente.
  Agora ele só devolve o ar ao normal.

## [0.6.4] — 2026

### Corrigido
- O limite de tempo do turbo no "Conforto" agora vale também quando o ar para de informar a temperatura, quando o
  app fecha no meio do turbo e quando ele reabre procurando o termômetro da mesa.
- Turbo escolhido por você depois que o "Conforto" devolveu o ar não entra mais no limite da regra.
- Com "Turbo por no máximo" em 5 min, o turbo nunca ligava. Agora liga e fica os 5 min.
- O aviso "Conforto ligou o ar" podia citar um alvo ou modo diferente do aplicado. Agora diz só por que ligou.

## [0.6.3] — 2026

### Corrigido
- "Conforto" volta a usar o turbo 2 horas depois do último, mesmo que a sala não tenha chegado à máxima. Antes,
  um turbo que terminava com a sala ainda quente podia deixar o turbo automático parado por dias. O limite de
  30 min a cada 2 h continua valendo.

## [0.6.2] — 2026

### Alterado
- "Conforto" com o termômetro na mesa esfria mais rápido uma sala quente: com a sensação 2 °C ou mais acima da
  máxima, o ar começa com o alvo 2 °C mais baixo e volta ao normal conforme a sala chega perto. O ar pode
  gastar mais no começo.

### Corrigido
- Aparelho sem conexão há mais de 2 dias mostra a data certa da queda. Antes, a data andava junto com o relógio.

## [0.6.1] — 2026

### Corrigido
- O ar demora de 5 a 7 min para aparecer desligado. O app esperava só 3 min e tratava o próprio desligamento
  como ajuste seu: avisava "Você mexeu no ar" e parava as regras por 1 hora. Agora ele reconhece o comando
  dele, e o "Conforto" volta a ligar o ar quando você retorna.

## [0.6.0] — 2026

### Adicionado
- Escolha do termômetro na tela: **Ajustes** → **Temperatura** → **Procurar termômetro**. Dá para trocar ou
  parar de usar ali mesmo, sem editar o `settings.json`.
- Alerta de ar úmido: com 70 % ou mais na mesa por 15 min, o cartão do aparelho pergunta se você quer secar o
  ar, e o Windows avisa. Se você aceitar, o ar fica no frio com ventilação baixa até 55 % ou por até 45 min, e
  o Conforto volta sozinho. "Agora não" cala o alerta por 3 horas.

### Alterado
- "Conforto" com o termômetro na mesa decide pela **sensação**: temperatura e umidade juntas. Os mesmos 24 °C
  contam como mais quentes num dia abafado. Em dias úmidos a sala fica mais fresca do que antes, e o ar pode
  gastar mais.
- "Conforto" não olha mais a previsão do tempo para decidir. Saiu o "ligar antes do calor", e o aviso de que lá
  fora está mais fresco não atrasa mais o ar: só sugere abrir a janela.
- Termômetro sem sinal por 10 min: o ar fica no Frio econômico na máxima e se regula pelo próprio termostato,
  sem turbo nem desligar por um sensor menos preciso.
- O app responde mais rápido. Os cliques não esperam mais a leitura da Electrolux terminar, e a bandeja já
  abre carregada quando o app inicia com o Windows.

### Corrigido
- O texto do cômodo na bandeja não corta mais a umidade.
- O turbo e o alvo baixo não ficam mais esquecidos no ar. Se você pausar, desligar a regra, ativar o Modo
  noite, sair do PC por mais de 15 min ou fechar o app, o Conforto devolve o ar ao econômico, na máxima da
  faixa. O que você ajustou à mão fica como está.
- Um clique dado enquanto uma regra envia comandos não gera mais o aviso falso de "ajustado fora do Meu
  Clima".
- Suspender o PC por poucos minutos, ou um clique que a Electrolux recusou, também não geram mais esse aviso.
- Desligar o PC ou atualizar o app no meio da renovação do acesso não desconecta mais a conta Electrolux.
- A aba Insights não dá mais erro quando é aberta antes da primeira leitura do ar.

## [0.5.1] — 2026

### Adicionado
- O histórico passa a guardar o uso de energia que o ar informa à Electrolux (de 0 a 100 %), para medir
  quanto o termômetro da mesa economiza. Nenhuma regra usa esse número ainda.

## [0.5.0] — 2026

### Adicionado
- Termômetro na mesa (Govee H5075, Bluetooth). Com ele configurado, as regras e o painel usam a temperatura
  da mesa no lugar da leitura do ar, que às vezes trava ou marca 2 a 3 °C a mais. O app só escuta o que o
  termômetro já transmite: não pareia nem conecta.
- Sem leitura do termômetro por 10 min, as regras voltam ao sensor do ar e o painel avisa. Também avisa
  quando a pilha do termômetro chega a 20 %.
- O histórico guarda a temperatura e a umidade da mesa ao lado da leitura do ar, para comparar os dois.
- Por enquanto o termômetro se configura no `settings.json` (campo `mesa`, com o endereço Bluetooth). A
  tela de configuração vem numa versão seguinte.

### Alterado
- A temperatura de dentro passa a ter uma casa decimal quando vem do termômetro. "Acima de 24 °C" agora
  vale a partir de 24,1 °C, e não mais só a partir de 25, como acontecia com o sensor do ar, que só mede
  graus inteiros.

## [0.4.2] — 2026

### Alterado
- "Conforto": com a sala 2 °C ou mais acima da máxima, o ar esfria sem o modo econômico e chega mais rápido
  ao alvo. O econômico volta quando a sala chega à máxima. Antes, num dia quente, o ar ficava horas no
  econômico sem chegar a 24 °C.

## [0.4.1] — 2026

### Alterado
- Ligar o ar pelo controle, sem mudar modo nem temperatura, não pausa mais as regras: elas assumem na hora.
  Se o ar tinha sido desligado pelo controle, religar também solta a pausa desse desligar. Mudar
  temperatura, modo ou ventilação pelo controle continua pausando as regras por 1 hora.
- Por isso, se você ligou o ar só pelo controle, o "Ausente" volta a desligá-lo quando você bloqueia, suspende
  ou desliga o PC.

### Compatibilidade
- As pausas passam a ser gravadas num formato novo. Uma versão anterior não lê esse formato: se você
  voltar de versão, as pausas em andamento se perdem uma vez.

## [0.4.0] — 2026

### Adicionado
- Luz do escritório (interruptor Sonoff com eWeLink, pela rede local, sem nuvem): acender e apagar pelo
  menu da bandeja. Ela apaga sozinha quando você bloqueia, suspende ou desliga o PC. Se alguém acender a
  luz no interruptor com o PC bloqueado, o app não apaga de novo. Por enquanto, a configuração é por linha de
  comando (`--importar-ewelink <keys.json> --luz <nome>`); a tela de configuração vem na próxima etapa.

### Compatibilidade
- A luz é gravada no campo `luz` do `settings.json`. Uma versão anterior ignora esse campo e o apaga na
  próxima vez que salvar as configurações; depois de voltar de versão, importe a luz de novo.

## [0.3.3] — 2026

### Corrigido
- Uma leitura atrasada do aparelho ou outra regra no comando, enquanto você está longe do PC por pouco tempo,
  não faz mais o "Conforto" recomeçar: ao voltar, ele continua de onde parou, sem reenviar comandos.

## [0.3.2] — 2026

### Corrigido
- Com o sensor do aparelho marcando bem acima do cômodo (26 °C no aparelho, 23,3 °C na mesa), o
  "Conforto" ligava o turbo de novo a cada volta ao PC e a proteção do sensor travado nunca agia. Agora
  os turbos picados por saídas curtas somam, e o app desiste do turbo depois de 30 min sem a leitura baixar.
- Voltar ao PC em até 15 min sem uso não reenvia econômico, alvo e turbo: o "Conforto" continua de onde
  parou, sem os apitos repetidos no aparelho.

## [0.3.1] — 2026

### Adicionado
- "Modo noite" percebe o timer zerado ou trocado pelo controle ou pelo celular: o timer passa a ser
  seu e o app não reprograma.
- Regra que pede um modo que o aparelho não tem (ex.: Quente num aparelho só de Frio) aparece
  bloqueada com o motivo, e "Aquecer abaixo da mínima" fica travado nesse aparelho.
- O log avisa quando o `settings.json` tem campo que esta versão não conhece.

### Mudado
- Ajuda do sensor de temperatura e FAQ com o passo a passo de calibração: diferença abaixo de 1 °C
  não pede correção.

### Corrigido
- Com o Modo noite ou uma pausa manual no comando, o log registrava a mesma troca de fase do
  "Conforto" a cada 5 s.
- Com o timer zerado ou mudado por você, o "Modo noite" ainda dizia "Desliga em h:mm" (quem desliga é o
  timer, e o app não reprograma). Só ventilando, prometia subir um alvo que esse modo não usa.

## [0.3.0] — 2026

### Adicionado
- Correção do sensor por aparelho, de -3 a +3 °C, em **Ajustes** → **Sensor de temperatura**. As
  regras e o painel usam o valor corrigido.
- O "Conforto" espera 5 min entre ligar e desligar o compressor, para poupar o aparelho. O painel
  diz até que horas.
- Com lá fora mais fresco e seco (temperatura 3 °C abaixo e ponto de orvalho até 18 °C), o "Conforto"
  sugere abrir a janela e espera 20 min antes de ligar o ar.
- Ventilação que o aparelho não aceita sai do comando; alvo fora da faixa vai para o limite; modo que
  ele não aceita cancela o comando inteiro (em vez de ligar no último modo) e fica registrado no log.

### Corrigido
- O "Conforto" ligava o ar e no mesmo instante avisava para abrir a janela e desligar.
- O teto de 30 min do turbo era burlado saindo e voltando ao PC; agora vale para cada 2 h.
- Uma leitura isolada de 1 °C a menos no meio de uma hora quente prendia o "Conforto" sem esfriar.
- Um salto de 3 °C numa leitura só disparava o turbo em 2 min.
- Aquecendo, o "Conforto" podia passar direto do Quente para o Frio.
- Depois de você religar o ar durante a ausência, o "Ausente" desligava de novo a cada hora e no
  desligamento do PC.
- O alívio do "Ausente" trocava "só ventilar" por Frio, ligando o compressor.
- A "Janela aberta" disparava com o alvo subido pelo alívio do "Ausente" ou pelo "Modo noite", com o
  alvo recém-mudado e durante a pausa manual (desligava o ar só no fim da pausa).
- O "Modo noite" reprogramava o timer que você tinha acabado de zerar e subia o alvo aquecendo.
- Avisos como "Conforto ligou o ar" saíam mesmo com o comando recusado ou sem conexão.
- Um comando que demorava a responder virava "ajuste manual" e pausava as regras por 1 h.
- Regra sem tipo no `settings.json` fazia o app recriar as regras padrão; agora abre só para leitura.

### Mudado
- O "lá fora mais fresco" usa a temperatura e o ponto de orvalho, não a sensação térmica.
- As actions do GitHub passaram para o Node 24.

## [0.2.4] — 2026

### Corrigido
- Desligar, suspender o PC ou sair da sessão deixava o ar ligado. O "Ausente" agora desliga o ar
  nesse momento, com um único comando. Não desliga com ajuste manual em vigor ou Modo noite ativo, e
  a opção "Desligar quando o PC desligar ou suspender" permite manter o ar como está.
- Ao ligar o PC de manhã, o "Conforto" retomava a fase da véspera e religava o ar em Frio com dentro
  abaixo da faixa. Depois de 10 min sem leitura ele recomeça do zero, e uma fase de ar ligado nunca
  religa sozinha um ar que está desligado.
- Ao fim do turbo com dentro já na mínima, o "Conforto" ia para o Frio econômico; agora vai para só
  ventilar (ou desliga, conforme a regra).
- Nenhuma regra comanda o aparelho com leitura mais velha que 3 min.
- A pausa de 1 h por ajuste manual se perdia quando o app reiniciava (atualização, PC desligado).
- Um `settings.json` gravado por versão mais nova fazia o app recriar as regras padrão e gravar por
  cima; agora ele abre só para leitura, sem regras, e avisa.

### Mudado
- O log registra cada mudança de fase do "Conforto" com o motivo, o recomeço depois de uma lacuna,
  bloqueio e desbloqueio da tela, suspensão e retomada do PC e o que foi feito no desligamento.

## [0.2.3] — 2026

### Corrigido
- Sair e voltar ao PC liberava um novo turbo do "Conforto" mesmo depois de o turbo anterior ter
  esgotado os 30 min sem esfriar.
- Turbo inteiro sem a leitura de dentro baixar 1 °C: o "Conforto" não repete o turbo e o painel
  avisa que o sensor do aparelho parece travado.
- Qualquer ajuste de regra recusado logo após outro ajuste aceito no mesmo envio (ex.: turbo
  recusado logo após desligar o modo econômico) é reenviado no ciclo seguinte, sem aviso.

### Mudado
- O log registra os campos de temperatura que a Electrolux devolve, quando mudam.

## [0.2.2] — 2026

### Corrigido
- Ao sair do turbo, a Electrolux recusava o modo econômico enviado logo após a troca de ventilação:
  o alvo ficava em 23 °C (mais frio que a faixa), aparecia o aviso "Comando não aplicado" e o
  Conforto ficava 10 min sem agir. Agora qualquer ajuste recusado logo após trocar modo ou
  ventilação é reenviado no ciclo seguinte, sem aviso.

## [0.2.1] — 2026

### Mudado
- "Conforto" reage mais rápido ao calor forte: com dentro 2 °C ou mais acima da máxima, volta ao frio
  (ou entra no turbo) em 2 min, não em 5. Enquanto espera, o painel diz desde quando passou da máxima
  e até que horas espera.
- O log (`%LocalAppData%\MeuClima\meuclima.log`) registra cada leitura que mudou, o que cada regra
  decidiu e cada comando aplicado, para diagnosticar o comportamento das regras.

### Corrigido
- Ao sair de "só ventilar", a Electrolux recusava a temperatura alvo enviada logo após a troca de
  modo: aparecia o aviso "Comando não aplicado" e o Conforto ficava 10 min sem comandar o aparelho.
  Agora o alvo é reenviado no ciclo seguinte, sem aviso.
- "Sem conexão desde" mostra o dia quando a queda não é de hoje ("ontem 17:53").

## [0.2.0] — 2026

### Adicionado
- **Regra "Conforto"**: mantém dentro numa faixa (padrão 23–24 °C) gastando o mínimo. Acima da
  máxima, Frio econômico com alvo na máxima; na mínima, só ventila (compressor desligado); turbo
  só a partir de 26 °C e por no máximo 30 min. Liga antes do calor pela sensação térmica prevista.
  Avisa quando a sensação lá fora está mais fresca que dentro. Não usa o modo Auto, que aquece
  sozinho; aquecer é opcional e vem desligado. Não troca o aquecimento que você ligou. Durante a
  pausa por ajuste manual, não avança nem avisa. Ao sair por ausência ou fim da agenda, tira o turbo.
- **Projeção do custo no mês** nos Insights, pela média dos últimos 7 dias.
- **Quem manda no aparelho**: no painel da bandeja, cada aparelho mostra quem está no comando e por
  quê, numa frase: você (com "Retomar agora"), uma regra agindo ("Dentro está 25 °C, acima de 24 °C.
  Esfriando no modo econômico até 24 °C."), uma regra de olho, em espera ou nenhuma.
- Menu **⋯** no topo do painel: pausar as regras por 1 h, verificar atualizações e sair.

### Mudado
- "Conforto" substitui "Esfriar rápido", "Antes do pico" e "Fora mais fresco". As regras antigas
  migram sozinhas na primeira abertura, mantendo agenda, aparelho, "Só com alguém no PC" e a faixa
  do "Esfriar rápido". O Conforto fica ligado ou desligado como o "Esfriar rápido" estava.
- "Saí do PC" passa a se chamar **"Ausente"**. Bloquear a tela ou suspender o PC desliga o ar na
  hora (ou após N min, configurável). Na volta, as regras ativas decidem se o ar liga; voltar ao
  ajuste anterior virou opção. Sem uso do PC, alivia em Frio 26 °C, não mais em Auto.
- "Janela aberta" explica o motivo no painel ("Dentro subiu de 24 para 26 °C com o ar no frio:
  janela ou porta aberta?") e até quando mantém o ar desligado.
- O chip "aguardando" virou "enviando ao ar…": o comando foi enviado e a Electrolux leva cerca de
  30 s para confirmar.
- Quando a Electrolux recusa a leitura (HTTP 401/403), o aviso diz que pode ser a API key ou o
  limite de chamadas, e o log registra a resposta para diagnóstico.
- O insight "Pico previsto de amanhã" usa a sensação térmica, a mesma que o Conforto observa.
- Energia estimada por modo: só ventilar conta ~40 W, não a potência média do compressor.
- Fechar a central aberta pelo painel da bandeja volta ao painel.
- "Sair do Meu Clima" saiu do rodapé do painel e foi para o menu ⋯. O painel ganhou mais espaço
  entre os blocos.

### Corrigido
- "Janela aberta" disparava com um salto isolado do sensor; agora a subida precisa aparecer em
  duas leituras, por pelo menos 3 min. Cancela antes da hora com ajuste manual, ou com o ar religado
  e dentro abaixo da temperatura que disparou a regra.

## [0.1.1] — 2026

### Adicionado
- **Procurar atualizações automaticamente** em Ajustes: desligado, o app só consulta o GitHub
  quando você pede.
- Política de privacidade (`PRIVACIDADE.md`), mostrada pelo instalador antes de instalar.

### Mudado
- O instalador pergunta se o app deve iniciar com o Windows (vem marcado). A versão portable
  começa com essa opção desligada.
- As fontes das telas vêm de dentro do app; nada é carregado de servidores externos ao abrir
  as janelas.

### Corrigido
- A janela ficava em "Carregando…" até terminar a primeira leitura de todos os aparelhos; agora
  abre na hora com o último estado e mostra o clima assim que ele chega.
- Na abertura, o painel mostra "Lendo os seus aparelhos…" em vez de "Nenhum aparelho encontrado"
  enquanto a primeira leitura não termina.

## [0.1.0] — 2026

### Adicionado
- **App de bandeja do Windows**: o clique no ícone abre o painel com o clima, as regras em execução e
  o controle rápido; o menu do ícone abre a central, liga ou desliga o início com o Windows,
  verifica atualizações e encerra o app.
- **Controle do ar-condicionado Electrolux com Wi-Fi** pela Electrolux Group API oficial, para todos
  os aparelhos da conta: ligar, desligar, temperatura, modo, ventilação, oscilação, modo econômico e
  timer de desligamento. Funciona só com aparelhos Electrolux cadastrados no app Electrolux.
- **Credenciais do portal de desenvolvedor** (API key + refresh token) informadas pelo usuário,
  guardadas com DPAPI no perfil do Windows, com renovação automática do token.
- **Clima externo** via Open-Meteo: temperatura atual e previsão horária para a cidade configurada.
- **Regras automáticas**: "Esfriar rápido", "Saí do PC", "Antes do pico", "Janela aberta",
  "Modo noite" e "Fora mais fresco", cada uma ligada a um aparelho, com prioridade entre elas e pausa
  de 60 min após ajuste manual. Criadas e ligadas ao concluir a configuração. "Esfriar rápido" aceita
  agenda por dias da semana e horário; "Modo noite" pode ativar todo dia num horário.
- **Insights**: horas ligado, energia e custo estimados, minutos para baixar 1 °C, gráfico fora ×
  dentro de 24 h ou 7 dias e avisos de quedas de conexão, filtro, pico previsto de amanhã e economia
  do "Saí do PC".
- **Tema claro, escuro ou do sistema**: no modo sistema, segue o tema do Windows.
- **Inicia com o Windows**, registrado pelo próprio app no usuário atual. Vem ligado; desliga em
  Ajustes ou no menu do ícone da bandeja.
- **Atualização automática**: verifica novas versões no GitHub ao iniciar e a cada 30 min, e avisa
  pela bandeja. "Verificar atualizações" no menu do ícone da bandeja verifica na hora. Ao instalar,
  baixa o instalador, valida a integridade (SHA-256), reinstala em silêncio e reabre o app. A versão
  portable abre a página da release.
- Instalador (Inno Setup), sem exigir administrador.

[Não lançado]: https://github.com/adrianocaldeira/meu-clima/compare/v0.8.1...HEAD
[0.8.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.8.1
[0.8.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.8.0
[0.7.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.7.1
[0.7.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.7.0
[0.6.5]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.6.5
[0.6.4]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.6.4
[0.6.3]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.6.3
[0.6.2]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.6.2
[0.6.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.6.1
[0.6.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.6.0
[0.5.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.5.1
[0.5.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.5.0
[0.4.2]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.4.2
[0.4.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.4.1
[0.4.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.4.0
[0.3.3]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.3.3
[0.3.2]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.3.2
[0.3.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.3.1
[0.3.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.3.0
[0.2.4]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.2.4
[0.2.3]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.2.3
[0.2.2]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.2.2
[0.2.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.2.1
[0.2.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.2.0
[0.1.1]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.1.1
[0.1.0]: https://github.com/adrianocaldeira/meu-clima/releases/tag/v0.1.0
