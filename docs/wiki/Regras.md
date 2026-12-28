# Regras automáticas

As regras rodam **dentro do Meu Clima, no seu PC**. Elas só executam com o PC ligado, o app aberto
(na bandeja) e você **logado no Windows**. PC desligado, hibernado ou na tela de login = nenhuma regra
avalia nada. A única ação que sobrevive ao PC desligado é o timer que o **Modo noite** programa no
próprio aparelho. Na hora em que o PC desliga ou suspende, o **Ausente** desliga o ar (veja abaixo).

O app lê os aparelhos a cada 1 minuto (configurável: 1, 2 ou 5) e o clima a cada 15 minutos
(15, 30 ou 60), em **Ajustes**. As regras ligadas são avaliadas a cada poucos segundos com a última
leitura. Bloquear ou desbloquear a tela, suspender ou retomar o PC dispara uma avaliação na hora.

Ao concluir a configuração (conta, cidade e cômodo do PC), o app cria as regras **já ligadas**:
"Conforto" e "Ausente" no aparelho do cômodo do PC; "Janela aberta" e "Modo noite" em cada aparelho.
Desligue as que não quiser na central, em **Regras**. Cada regra age num aparelho, que você escolhe
ao editar.

Quem vem da v0.1: na primeira abertura, "Esfriar rápido" e "Antes do pico" viram um "Conforto" por
aparelho. Ele fica ligado se o "Esfriar rápido" estava ligado (sem ele, segue o "Antes do pico"). Herda
do "Esfriar rápido" a agenda, o "Só com alguém no PC" (ou o do "Antes do pico", se só ele existia) e a
faixa: a máxima é o alvo da fase 2 (padrão 24 °C), a mínima fica 1 °C abaixo e o turbo começa 2 °C acima.
O aviso do "Fora mais fresco" agora faz parte do Conforto, com a mesma diferença de temperatura, horário
fixo (7h–22h) e no máximo um a cada 3 h: horário e intervalo personalizados se perdem. Se o "Fora mais
fresco" estava desligado, a diferença vai para 15 °C, o que na prática cala o aviso. Quem tinha só o
"Fora mais fresco" fica sem ele até ligar um Conforto. Com duas agendas no mesmo aparelho, vale a primeira. Os padrões novos do "Ausente" também
passam a valer: desliga ao bloquear a tela e, na volta, não restaura o ajuste anterior.

Os valores abaixo são os **padrões**; os ajustáveis aparecem na configuração de cada regra.

## Como as regras convivem

- **Prioridade** — se duas regras querem mexer no mesmo aparelho no mesmo ciclo, vence a de maior
  prioridade: **Janela aberta > Modo noite > Ausente > Conforto**.
- **Seu ajuste manda** — mudou algo à mão, as automações daquele aparelho **pausam por 60 minutos**.
  Conta como manual: mudança pelo painel do Meu Clima, ou mudança no aparelho que o Meu Clima não
  comandou (controle remoto, app do celular). Ligar pelo controle ou pelo celular sem mudar modo nem
  temperatura não pausa: as regras assumem na hora. Religar depois de desligar pelo controle também
  solta a pausa desse desligar. No painel, **Mais ajustes** → **Pausar 1 h** pausa um
  aparelho por conta própria, e o menu **⋯** → **Pausar as regras por 1 h** pausa todos. Na linha
  "Você" do aparelho, **Retomar agora** encerra a pausa antes da hora. O ajuste manual também zera o que o
  Conforto e a Janela aberta estavam fazendo: ao fim da pausa, recomeçam do zero. A pausa continua
  valendo se o app reiniciar (atualização, PC desligado e ligado de novo).
- **Leitura recente** — nenhuma regra comanda o aparelho com a última leitura mais velha que 3 min
  (com leitura a cada 1 min): o aparelho pode ter mudado sem o app ver. O painel mostra "sem leitura
  nova desde HH:mm".
- **Sem comando à toa** — comando igual ao estado atual não é enviado, e há no mínimo 20 s entre
  comandos ao mesmo aparelho.
- **Atraso normal** — o aparelho leva cerca de 30 s para refletir um comando no estado que a API informa.
- **Aviso só com comando aceito** — avisos como "Conforto ligou o ar" ou "Desliguei o ar" só aparecem
  depois que a Electrolux aceita o comando. Comando recusado não gera aviso. Sem conexão, o aviso
  espera o reenvio por até 15 min.
- **O que o aparelho aceita** — ventilação que o aparelho não declara sai do comando, e um alvo fora
  da faixa dele vai para o limite. Modo que ele não declara (ex.: Quente num aparelho só de Frio)
  cancela o comando inteiro, para não ligar o ar no modo errado. O log registra o que ficou de fora.
- **Correção do sensor** — em **Ajustes** → **Correção do sensor do ar**, dá para somar de -3 a +3 °C à
  leitura de cada aparelho. Regras e painel usam o valor corrigido; o cômodo mostra ao lado a
  leitura bruta ("sensor 27"). Ao mudar a correção, a Janela aberta ignora as leituras anteriores.
  Use quando um termômetro na altura da mesa marcar 1 °C ou mais de diferença do aparelho; como
  calibrar está no [[FAQ]].
- **Termômetro na mesa** — com um Govee H5075 (Bluetooth), as regras e o painel usam a temperatura da
  mesa, com uma casa decimal, no lugar da leitura do aparelho. Para configurar, abra **Ajustes** →
  **Temperatura** → **Procurar termômetro** e escolha o seu na lista; tem mais de um por perto? Segure o
  seu na mão por um minuto e veja qual esquenta. A correção do sensor não se aplica a ele.
  - O app só escuta o que o termômetro transmite: não pareia nem conecta, e ignora qualquer outro por
    perto. Uma leitura fora de 5 a 45 °C, ou um salto de 2 °C que não se repete na leitura seguinte, é
    descartado. Com a pilha em 20 %, chega um aviso.
  - **Sem leitura por 10 min**, o painel avisa e o Conforto deixa o ar se regular sozinho: Frio
    econômico na máxima, sem turbo, sem ventilar e sem desligar pela leitura. Com o ar desligado, liga
    se o sensor dele passar da máxima por 5 min. Quando o termômetro volta, o Conforto recomeça por ele.
  - O endereço Bluetooth escolhe o termômetro, mas não o autentica: alguém a poucos metros com o
    equipamento certo pode imitá-lo. O pior efeito é o ar ligar ou desligar fora de hora.

---

## Conforto

**Para quê:** manter dentro entre **23 e 24 °C** gastando o mínimo de energia.

**Quando vale:** com você presente no PC e dentro da agenda. A agenda (dias da semana e horário) é
opcional; sem ela, vale para qualquer dia e hora. "Só com alguém no PC" pode ser desligado.

**Com o termômetro na mesa, a faixa vale para a sensação.** O app junta temperatura e umidade: com 50 %
as duas são iguais; cada 10 pontos a mais de umidade contam como 0,3 °C a mais, e 10 a menos, como 0,3 °C a
menos. Por isso, num dia úmido, o ar pode ficar em 23 °C para a sensação chegar a 24 °C:
o painel mostra os dois números. Se em 15 min a mesa não esfriar, o alvo desce mais 1 °C (até 2 °C).
Quando ela passa 15 min com folga de 0,5 °C abaixo da máxima, ele volta 1 °C por vez.
Com a sensação 2 °C ou mais acima da máxima, o ar começa com o alvo **2 °C mais baixo**, para esfriar mais rápido. Ele sobe
1 °C quando falta 1 °C para a máxima e volta ao normal ao chegar nela.
Abaixo, "dentro" é essa sensação; sem termômetro, é a leitura do aparelho.

**O que faz:**
- **Acima da máxima** por 5 min (por 2 min se estiver 2 °C ou mais acima): liga (ou passa) para Frio, ventilação Auto, **modo econômico**,
  alvo 24 °C. Com dentro 2 °C ou mais acima da máxima, esfria **sem o modo econômico**, que só volta ao
  chegar à máxima: num dia quente, o econômico sozinho não dá conta.
- **Calor forte** — dentro **≥ 26 °C** por 2 min: Frio com ventilação **Turbo** até voltar a 24 °C,
  por no máximo **30 min a cada 2 h**, somando todos os turbos (sair e voltar ao PC não zera a conta).
  Um turbo novo só começa com pelo menos 10 min de saldo (ou o limite inteiro, se você escolheu menos); até lá, Frio econômico. Esgotado o tempo,
  volta ao Frio econômico e só tenta o turbo de novo depois que dentro chegar à máxima ou passarem 2 h. Se os 30 min
  de turbo passarem, mesmo picados, sem a leitura baixar nem 1 °C, o painel avisa que o sensor do aparelho
  parece travado. Ele fica no aparelho, perto do teto, e pode marcar bem mais que a mesa: num caso
  real, 26 °C no aparelho com 23,3 °C na mesa.
- **Na mínima** por 10 min: **só ventila** (compressor desligado, ventilação baixa). Com "Só ventilar"
  desligado, desliga o ar. Volta ao frio quando dentro passar da máxima pelo mesmo tempo; enquanto espera, o painel diz
  desde quando passou e até que horas espera.
- **Ar úmido** (só com o termômetro na mesa): com **70 % ou mais por 15 min** e a sala já fresca, o
  cartão do aparelho pergunta se você quer secar o ar, e chega um aviso do Windows. Nada muda até você
  decidir.
  - **Secar o ar:** Frio com ventilação baixa até a umidade chegar a **55 %**, por no máximo **45 min**.
    Para antes se a sala chegar a 2 °C abaixo da mínima, se você sair do PC por mais de 15 min ou
    bloquear a tela, ou se você mexer no ar. Depois o Conforto volta. **Parar** encerra na hora.
  - **Agora não:** o alerta fica quieto por 3 h.
- **Lá fora mais fresco:** entre 7h e 22h, com o ar esfriando, a temperatura lá fora **3 °C abaixo** de
  dentro e o ar de fora seco o bastante (ponto de orvalho até 18 °C), avisa para abrir a janela e
  desligar, no máximo uma vez a cada 3 h. **Só avisa, não comanda.** É o único uso do clima de fora no
  Conforto: ele não liga nem segura o ar por causa da previsão.
- **Compressor:** entre ligar e desligar o compressor (Frio ou Quente de um lado; desligado ou só
  ventilando do outro), o Conforto espera pelo menos **5 min**. O painel diz até que horas. Seu ajuste
  não espera.
- Com o aparelho já ligado (antes de o app abrir, pelo controle ou pelo celular, ou pelo painel depois de terminada a pausa de 60 min),
  assume na hora, sem esperar os 5 min.
  Exceção: se você ligou em **Quente** e "Aquecer abaixo da mínima" está desligado, o Conforto não mexe.
- **Aquecendo:** quando dentro passa da mínima por 5 min, só ventila (ou desliga, com "Só ventilar"
  desligado). Nunca passa direto do Quente para o Frio.
- Durante a pausa por ajuste manual, ou com uma regra de prioridade maior no comando, o Conforto não
  avança nem avisa; depois recomeça a contagem do zero. A única coisa que ele ainda faz na pausa é
  encerrar a secagem ou o turbo (veja "Volta ao normal").
- **Depois de 10 min sem leitura** (PC desligado ou suspenso, app fechado), o Conforto recomeça do zero:
  não religa o ar com o que via antes e espera de novo os 5 min acima da máxima. Ar que já está só
  ventilando dentro da faixa continua ventilando.

**Por que não usa o modo Auto:** o Auto aquece sozinho quando dentro fica abaixo do alvo, o que nas
manhãs frias gasta energia sem você pedir. **Aquecer abaixo da mínima** existe como opção e vem
desligado. Em aparelho sem o modo Quente, a opção fica travada.

**Quando para:** você longe do PC ou fim da agenda. Ao parar, **não desliga** o aparelho (quem desliga
na ausência é a regra "Ausente"). **O turbo que já começou continua por até 15 min sem uso do teclado e do
mouse**, para não ser cortado enquanto você lê ou conversa; com a tela bloqueada, ele sai na hora. Se você voltar
em até 15 min sem usar o PC (contando os 5 min até o app notar), o Conforto continua de onde parou,
sem reenviar comandos: cada comando apita no aparelho.

**Volta ao normal.** Para secar, no turbo, com o ar úmido ou com a sala muito quente, o Conforto usa um alvo mais baixo que a sua
máxima. Quando ele deixa de cuidar do ar, desfaz isso: ventilação Auto, modo econômico e alvo na máxima
(24 °C). Só desfaz o que ele mesmo mudou; o que você ajustou fica. Isso acontece:
- depois de 15 min longe do PC, ou no fim da agenda;
- se você desligar, excluir ou passar a regra para outro aparelho;
- ao sair do app pelo menu (o app espera até 4 s para enviar);
- se você pausar as regras, ou mexer no ar durante a secagem ou o turbo;
- se você mudar só a ventilação enquanto ele esfria rápido uma sala muito quente;
- ao ativar o Modo noite, que parte do alvo normal, e não do alvo baixo.

Se a Electrolux recusar ou o ar não aplicar, o app tenta de novo, mesmo depois de reiniciar. Sem internet
na hora de sair do app ou de desligar o PC, o ar fica como estava até o app abrir outra vez.

**Atenção:** o sensor do aparelho mede graus inteiros e às vezes salta numa leitura só; por isso
cada mudança de fase espera alguns minutos de confirmação, com pelo menos uma leitura nova do aparelho.
Depois de duas leituras do mesmo lado, uma leitura isolada do outro lado não zera a contagem; duas
seguidas zeram. Um salto de 3 °C ou mais de uma leitura para a seguinte espera os 5 min normais, mesmo
acima de 26 °C. O clima de fora vem do Open-Meteo para a sua região, não da sua janela.

---

## Ausente

**Para quê:** não refrigerar a sala vazia. Vale para o aparelho do cômodo onde fica o PC.

**Ausência:** tela bloqueada (Win+L), PC em suspensão ou 5 min sem uso de teclado e mouse.

**O que faz:**
- **Tela bloqueada:** desliga **na hora**. Dá para esperar alguns minutos antes (útil para pausas
  curtas) ou desligar essa opção.
- **PC desligando, suspendendo ou saindo da sessão:** desliga o ar na hora, antes de o PC apagar.
  Não desliga durante a pausa por ajuste manual ou com o Modo noite ativo (o timer do
  aparelho cuida). Ligar só pelo controle não cria pausa: nesse caso o ar desliga. A opção "Desligar quando o PC desligar ou suspender" vem ligada; desligada, o ar
  fica como está.
- **Sem uso do PC**, com a tela desbloqueada: com **20 min**, passa para Frio 26 °C (alívio); com
  **60 min**, desliga. Se estava no Turbo, o alívio também volta a ventilação para Auto. Se o ar estava
  aquecendo ou só ventilando, não alivia: só desliga no tempo.
- **Você mexeu durante a ausência** (religou pelo controle, pelo celular ou pelo painel): o Ausente não
  desliga de novo até você voltar ao PC, nem no desligamento do PC. Na volta, não restaura nada.
- **Na volta:** as regras ativas, como o Conforto, decidem se o ar liga de novo. Com "Voltar ao
  ajuste anterior" ligado, restaura o que estava antes (ligado, modo, ventilação e temperatura);
  tenta por até 15 min e, se o aparelho não aceitar nesse prazo, desiste.
- **Sala quente sem ninguém** (opção "Esfriar mesmo na ausência", desligada por padrão): se dentro passar
  de **27 °C** por 3 min, liga em Frio sem o modo econômico, esfria até **24 °C** e desliga. Repete quantas vezes
  precisar, em qualquer dia e horário. Se você sair com a sala já acima do teto e o ar ligado, ele segue
  esfriando em vez de desligar. Se a sala estacionar entre as duas temperaturas, o alvo do ar baixa 1 °C a
  cada 30 min e, depois de 2 h assim, ele desliga até a sala passar de 27 °C de novo. Respeita 5 min de descanso do compressor. Com o termômetro na mesa, vale a
  temperatura dele, e o ar recebe um alvo 2 °C mais baixo para a mesa chegar lá. Só funciona com o PC
  ligado: suspenso ou desligado, o app não roda. Ajuste feito por você durante a ausência vale mais, e o Modo
  noite também: depois que o timer dele desliga o ar, esta opção só volta a agir quando você usar o PC. Se
  você voltar no meio, vale o item "Na volta"; sem Conforto ativo nem ajuste a restaurar, o ar continua ligado.
  - **Deixar esquentar mais com a GPU ociosa** (desligada por padrão, só placa NVIDIA): o computador
    trabalhando esquenta e precisa de sala fresca; parado, não. Com a GPU em carga valem as temperaturas acima;
    ociosa, o ar só liga acima de **29 °C** e esfria até **27 °C**. O app lê o uso da placa uma vez por minuto
    e decide pela média de uns 5 min: em carga a partir de 40 %, ociosa abaixo de 20 %. Enquanto não souber (app
    recém-aberto, PC acordando, sem placa NVIDIA), vale o limite da GPU em carga, mas o ar desligado espera 8 min para ligar. Só a GPU conta: processador ocupado com
    a GPU parada é tratado como ocioso.

Com o aparelho desligado e sem essa opção, a regra não faz nada.

**Atenção:** é ausência **do PC**. Se você estiver na sala sem mexer no computador, a regra age. No
desligamento o Windows dá poucos segundos: o app envia um único comando, sem renovar o acesso à
Electrolux. Sem internet nesse instante, o ar fica ligado; o log registra o que aconteceu.

---

## Janela aberta

**Para quê:** não refrigerar a rua.

**O que faz:** se o aparelho está ligado em Frio há **≥ 15 min** e a temperatura do ambiente **sobe
≥ 2 °C em 15 min** e **se mantém** assim por 3 min, em pelo menos duas leituras, o app desliga o aparelho e avisa. Nos **60 min**
seguintes, mantém o aparelho desligado. O aviso sai só depois que o comando é aceito.

Não dispara quando:
- o alvo está no nível de dentro ou acima (o alívio do Ausente e o Modo noite sobem o alvo de propósito);
- o alvo mudou nos últimos 15 min;
- o aparelho está em pausa por ajuste manual.

No painel, a regra diz o motivo e o prazo, por exemplo: "Dentro subiu de 24 para 26 °C com o ar no
frio: janela ou porta aberta? Ar desligado até 11:20 ou até você religar."

**Cancela antes da hora** se você mexer no aparelho (veja "Seu ajuste manda") ou se ele for religado
e dentro voltar a ficar abaixo da temperatura que disparou a regra.

**Atenção:** é uma **suspeita**, não um sensor de janela. O sensor do aparelho mede em graus inteiros,
por isso a regra só reage a variações claras. Porta aberta, sol forte de repente ou muita gente
entrando também podem disparar.

---

## Modo noite

**Para quê:** dormir sem frio e sem o ar ligado a noite toda.

**Como ativar:**
- **Pelo painel:** clique no ícone da bandeja → **Mais ajustes** no aparelho → **Modo noite** →
  **Ativar**. O mesmo botão vira **Cancelar**.
- **Por horário (opcional):** na regra, ligue "Ativar todo dia às" e escolha a hora. No horário, se o
  aparelho estiver ligado, ativa; se estiver desligado, não ativa naquele dia (ligar depois não
  adianta). Os 30 min seguintes só cobrem o app abrir atrasado.

Ativar pelo painel também encerra uma pausa por ajuste manual daquele aparelho, e liga a regra (ou
cria uma, se não existir).

**O que faz:**
- Programa o **timer do próprio aparelho** para desligar em **4 h**. Esse timer **funciona mesmo com
  o PC desligado**.
- Enquanto o PC estiver ligado, **sobe 1 °C por hora**, a partir do alvo do momento, com teto de 28 °C.
  Aquecendo, não sobe: mantém o alvo.
- Se você mudar ou zerar o timer pelo painel do Meu Clima, o Modo noite não programa outro naquela
  noite. Timer zerado ou trocado pelo controle ou pelo celular também passa a ser seu: o app registra
  no log e não reprograma.
- Se o timer não chegar ao aparelho, o próprio app desliga o ar ao fim das 4 h (com o PC ligado).
- Ao cancelar, o app zera o timer que o Modo noite programou.

---

## Limites que valem para todas

- **Rede:** sem internet no PC, o app não lê o aparelho nem envia comando.
- **API da Electrolux:** instabilidade esporádica acontece; o app tenta de novo no ciclo seguinte.
- **Credenciais:** com o refresh token revogado ou invalidado, o app para de controlar o aparelho até
  você informar um novo.
