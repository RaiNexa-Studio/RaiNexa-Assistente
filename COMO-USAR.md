# Guia completo da Rainexa
[Voltar pra página inicial](README.md) · Versão 0.6.0

Você fala e ela faz. A Rainexa mora numa carinha no alto da tela e fica ouvindo o tempo todo. Só age quando você fala o
nome dela: olha a tela, clica, digita, confere o resultado e vai até o fim.

## 1. Instalar
1. [Baixe o `RaiNexa.exe`](https://github.com/leorochaa20111997-sketch/rainexa-voz-/raw/aplicativo/RaiNexa.exe) e deixe numa pasta fixa, por exemplo `C:\RaiNexa`.
2. Abra o `RaiNexa.exe`. O Windows vai dizer que não conhece o arquivo, porque ele não tem assinatura digital paga:
   **Mais informações > Executar assim mesmo**.
3. Em **Suas contas**, clique em **Entrar** (ou **Instalar e entrar**) no Claude ou no ChatGPT e autorize no navegador.
4. Confira a opção **Fazer tudo sozinha, sem pedir confirmação** (veja o item 4) e clique em **Salvar e começar**.
5. Na primeira vez ela baixa o "ouvido" (490 MB, ocupa uns 650 MB). A carinha mostra o andamento. Se a internet cair, ela continua de onde parou.

O ouvido roda no seu PC e usa perto de 1 GB de memória.

## 2. A carinha

| Carinha | O que quer dizer |
|---|---|
| Cinza, olhos fechados | Microfone desligado |
| Olhos abertos | De butuca: ouvindo, esperando o nome |
| Olhos grandes, anel pulsando | Ouvindo você |
| Anel girando, olhos indo e vindo | Trabalhando. O passo aparece escrito ao lado |
| Olhos meio fechados | Tarefa pausada |

**Clique** nela pra abrir o menu. Lá dá pra desligar o microfone.

## 3. Falar com ela
O microfone fica sempre aberto. Comece com o nome e diga o que quer: "Rainexa, faz esse curso completo pra mim".

Conversa sem o nome ela ouve e ignora. Pode falar com a família à vontade. Falar *dela* ("a Rainexa abre programas") também
não conta como ordem. O nome vale pra tudo, até pra parar: "Rainexa, para". Se você disser só "Rainexa", ela responde "Oi?" e
espera uns 6 segundos pela ordem.

Ela começa enquanto você ainda fala. Dá pra emendar tudo numa frase só:
"Rainexa, abre a calculadora, depois procura um vídeo de violão e depois faz esse curso inteiro pra mim".

| Você diz | O que acontece |
|---|---|
| "Rainexa, em que parte você tá?" | Responde sem parar o trabalho |
| "Rainexa, baixa os PDFs também" | Acrescenta à tarefa, sem parar |
| "Rainexa, abre meu e-mail" | Pausa a tarefa e faz a outra. No fim, pergunta se volta |
| "Rainexa, para" | Pausa na hora |
| "Rainexa, continua" | Volta de onde parou |
| "Rainexa, cancela" | Desiste da tarefa |
| "Rainexa, de agora em diante anota tudo em tópicos" | Vira regra pra todas as tarefas |
| "Rainexa, me mostra onde fica o botão de salvar" | Desenha um círculo no lugar |

A resposta aparece inteira num balão no canto direito, embaixo, e some sozinha em 10 segundos. O clique passa por ele.
Pra mudar esse tempo: Configurações > RaiNexa > **Tempo da resposta** (de 3 a 120 segundos).
A carinha no alto mostra o que ela ouviu e o passo do momento. Se quiser voz, ligue em Configurações > RaiNexa.

**Ditar um texto:** segure **Ctrl direito**, fale e solte.

## 4. Modo automático
Você escolhe na instalação, e muda quando quiser em Configurações > RaiNexa:
- **Marcado:** faz tudo sem pedir confirmação. Isso inclui apagar, enviar, publicar e comprar, se ela entender que a tarefa pede.
  Uma página maliciosa também pode tentar enganar a IA.
- **Desmarcado:** pede um "ok" antes dessas ações. Responda "Rainexa, pode" ou "Rainexa, não".

**Pra parar na hora: Esc ou "Rainexa, para".** Se você pegar o mouse, ela espera e volta sozinha uns 3 segundos depois
que você soltar.

## 5. Fazer um curso inteiro
Abra o curso com o login já feito e dê a ordem. Ela lê as aulas, toca e ouve os vídeos, baixa os PDFs, responde os
exercícios e os quizzes, passa pra próxima etapa e fecha as abas que abriu.

**Anotações no Word:** diga "Rainexa, faz esse curso e vai anotando no Word os pontos mais importantes". Ela monta o arquivo do
Word enquanto trabalha, com um título pra cada aula, salva a cada anotação em `Documentos\RaiNexa` e abre no fim. Vale também
pra análise e resumo: "Rainexa, analisa esse trabalho e anota no Word". Se o arquivo estiver aberto no Word, ela salva numa cópia
ao lado, com (2) no nome.

**A prova final do certificado é com você.** Ela faz o resto, monta um guia de estudo, deixa a prova aberta sem iniciar e
avisa. Depois que passar, diga: "Rainexa, baixa o certificado e fecha as abas".

## 6. Rotinas
Configurações > RaiNexa > Rotinas, uma por linha:

    08:00 | abra meu e-mail e anote o que é urgente

O computador precisa estar ligado e com a RaiNexa aberta.

## 7. Contas, modelos e limites
Clique na carinha e abra **Contas e limites**. A Rainexa usa as contas que você já paga, sem chave de API. Ela acha sozinha
os programas oficiais do Claude, do ChatGPT e do Grok neste PC. Se faltar um, **Instalar e entrar** baixa do site da empresa
e abre o login no navegador. Quem cuida do login é o programa oficial, e ela não vê a sua senha.

**Quem faz o trabalho** olha a tela e clica. É quem gasta quase todo o limite. Dá pra escolher a conta, o modelo e o esforço.
A lista mostra todos os modelos que a sua conta tem.

| Se você quer | Escolha |
|---|---|
| Gastar o mínimo | Haiku, esforço Baixo |
| Equilíbrio (já vem assim) | Sonnet, esforço Baixo |
| Capricho numa tarefa difícil | Opus ou Fable. O limite vai embora bem mais rápido |

**Quem entende o que você fala** só separa os pedidos. Pode deixar no Haiku.

**Limites:** a tela mostra quanto já foi da sessão de 5 horas e da semana, e quando renova. Ela avisa em 80% e em 95%. Se
acabar no meio de uma tarefa, ela espera renovar e continua sozinha, ou você troca de conta ali mesmo. O limite é da conta
toda: conversar no Claude ou usar o Claude Code em outro lugar gasta do mesmo.

- **Grok:** ainda não foi testado com uma conta de verdade, e ele não informa o limite pra outros programas.
- **Gemini:** só com chave (grátis em https://aistudio.google.com/apikey). O Google proíbe usar o login dele em outros programas.
- **Outra IA:** OpenRouter, Mistral ou uma IA no próprio PC (Ollama, LM Studio). Preencha endereço, chave e modelo em **Outras IAs**.
  Pra fazer o trabalho, o modelo precisa enxergar imagens.

O login é pra uso pessoal, com a sua própria conta. Não use pra oferecer o serviço a outras pessoas.

## 8. Privacidade
- O som do microfone e o das aulas viram texto no seu PC. O áudio só sai dele se você colocar uma chave do Groq (no ditado)
  ou desligar o ouvido local.
- O texto do que você fala pra ela, e **imagens da tela inteira** durante as tarefas, vão pra IA escolhida. Feche o que não
  quiser mostrar.
- O que for dito sem o nome dela vira texto só na memória do seu PC, pra procurar o nome, e é descartado. Não é gravado nem vai
  pra IA. Com o ouvido local desligado, o começo de cada fala vai pro Groq.
- Chaves e histórico ficam criptografados no seu PC.

## 9. Limites
- Ordens simples (abrir programa ou site, rolar, trocar de aba, volume, clicar num botão pelo nome) saem na hora. O que
  precisa de inteligência leva alguns segundos por passo, porque a IA recebe fotos da tela, não vídeo contínuo.
- **Modo rápido:** quando a mesma sequência se repete (play, próxima, play, próxima), ela aprende os botões e clica sozinha, sem
  perguntar pra IA a cada passo. A IA só diz quantas vezes repetir. Se um botão some, a página muda ou você fala com ela, a IA
  volta a olhar. Não vale pra aula que é pra assistir ou anotar. Pra desligar: carinha, **Configurações…**, aba **RaiNexa**.
- Às vezes ela não reconhece o nome na primeira. Fale "Rainexa" com calma e repita.
- Se alguém em casa se chama Vanessa ou Nessa, o som é parecido. Ela foi ajustada pra ignorar esses nomes.
- Para em CAPTCHA, login e código por SMS.
- Não controla programas abertos como administrador. PowerShell vem desligado.

## 10. Lista de teste
1. A carinha aparece no alto da tela e o download termina.
2. "Rainexa, abre a calculadora."
3. Converse uns minutos perto do computador sem falar o nome. Ela não pode fazer nada.
4. "Rainexa, abre o Bloco de Notas e escreve um poema curto." No meio, mexa o mouse: ela espera e volta sozinha.
5. "Rainexa, para." E depois: "Rainexa, continua."
6. Um curso curto: "Rainexa, faz esse curso completo e vai anotando no Word".

Se algo falhar, mande um print e diga qual foi o item.

## Créditos
- [FreeFlow](https://github.com/zachlatta/freeflow), de Zach Latta, e o porte pra Windows
  [blackenedstrang/freeflow](https://github.com/blackenedstrang/freeflow), licença MIT (arquivo `LICENSE`).
- Reconhecimento de voz: [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache-2.0) com o modelo
  [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3), da NVIDIA (CC-BY-4.0). Descompactação: SharpZipLib (MIT).
- Jeito de escrever: ideias da skill [humanizer](https://github.com/blader/humanizer), de Siqi Chen (MIT), adaptadas pro português falado.
