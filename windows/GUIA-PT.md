# RaiNexa para Windows

Você fala e ela faz. A Rainexa mora numa carinha no alto da tela: escuta, olha a tela, clica, digita, confere o resultado
e vai até o fim. Versão de teste, pra uso pessoal.

## 1. Instalar
1. Extraia o ZIP e deixe o `RaiNexa.exe` numa pasta fixa, por exemplo `C:\RaiNexa`.
2. Instale o Claude Code, que é a IA dela. Abra o **PowerShell** e rode:

       irm https://claude.ai/install.ps1 | iex
       claude

   Entre com a sua assinatura e feche a janela.
3. Abra o `RaiNexa.exe`. O Windows vai dizer que não conhece o arquivo, porque ele não tem assinatura digital paga:
   **Mais informações > Executar assim mesmo**.
4. Clique em **Salvar e começar**. Na primeira vez ela baixa o "ouvido" (490 MB, ocupa uns 650 MB). A carinha mostra
   o andamento. Se a internet cair, ela continua de onde parou.

Não precisa mais de chave do Groq. O ouvido roda no seu PC e usa perto de 1 GB de memória.

## 2. A carinha

| Carinha | O que quer dizer |
|---|---|
| Cinza, olhos fechados | Microfone desligado |
| Olhos abertos, anel fraco | Esperando você chamar |
| Anel forte | Ligação aberta |
| Olhos grandes, anel pulsando | Ouvindo você |
| Anel girando, olhos indo e vindo | Trabalhando. O passo aparece escrito ao lado |
| Olhos meio fechados | Tarefa pausada |

**Clique** nela pra abrir ou desligar a ligação. **Botão direito** abre o menu.

## 3. Falar com ela
**Chamando pelo nome:** "Rainexa, abre a calculadora".

**Em ligação:** diga "Rainexa, me liga" ou clique na carinha. Daí em diante é só falar, sem o nome. Pra desligar, diga
"tchau" ou clique de novo. O trabalho continua depois que você desliga.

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

Ela responde por escrito, na barrinha. Se quiser voz, ligue em Configurações > RaiNexa.

**Ditar um texto:** segure **Ctrl direito**, fale e solte.

## 4. Modo automático
No primeiro comando ela pergunta como você quer trabalhar:
- **Sim:** faz tudo sem pedir confirmação. Isso inclui apagar, enviar, publicar e comprar, se ela entender que a tarefa pede.
  Uma página maliciosa também pode tentar enganar a IA.
- **Não:** pede um "ok" antes dessas ações. Dá pra responder "pode" ou "não" por voz.

**Pra parar na hora: Esc ou "Rainexa, para".** Se você pegar o mouse, ela espera e volta sozinha uns 3 segundos depois
que você soltar.

## 5. Fazer um curso inteiro
Abra o curso com o login já feito e dê a ordem. Ela lê as aulas, toca e ouve os vídeos, baixa os PDFs, responde os
exercícios e os quizzes, anota, passa pra próxima etapa e fecha as abas que abriu. As anotações ficam em `Documentos\RaiNexa`.

**A prova final do certificado é com você.** Ela faz o resto, monta um guia de estudo, deixa a prova aberta sem iniciar e
avisa. Depois que passar, diga: "Rainexa, baixa o certificado e fecha as abas".

## 6. Rotinas
Configurações > RaiNexa > Rotinas, uma por linha:

    08:00 | abra meu e-mail e anote o que é urgente

O computador precisa estar ligado e com a RaiNexa aberta.

## 7. Outras IAs
Em Configurações > RaiNexa:
- **ChatGPT (Plus/Pro):** instale o Node.js e rode `npm install -g @openai/codex` e depois `codex login`.
- **Gemini:** crie uma chave grátis em https://aistudio.google.com/apikey e cole. O login do Gemini CLI não é usado porque
  o Google proíbe isso em outros programas e pode suspender a conta.

O Claude é o mais rápido aqui: só com ele a Rainexa age enquanto a resposta ainda tá sendo escrita. Cada tarefa gasta o
limite da sua assinatura, e tarefas longas gastam bastante. Confira os termos de cada serviço.

## 8. Privacidade
- O som do microfone e o das aulas viram texto no seu PC. O áudio só sai dele se você colocar uma chave do Groq (no ditado)
  ou desligar o ouvido local.
- O texto do que você fala pra ela, e **imagens da tela inteira** durante as tarefas, vão pra IA escolhida. Feche o que não
  quiser mostrar.
- Em ligação, o que for dito perto do microfone também pode virar texto e ir pra IA. Avise quem estiver por perto.
- Chaves e histórico ficam criptografados no seu PC.

## 9. Limites
- Ordens simples (abrir programa ou site, rolar, trocar de aba, volume, clicar num botão pelo nome) saem na hora. O que
  precisa de inteligência leva alguns segundos por passo, porque a IA recebe fotos da tela, não vídeo contínuo.
- Se ela não entender o nome, fale "Rainexa" com calma. Em ligação o nome não faz falta.
- Um vídeo tocando nas caixas de som durante a ligação pode confundir. Fone de ouvido resolve.
- Para em CAPTCHA, login e código por SMS.
- Não controla programas abertos como administrador. PowerShell vem desligado.

## 10. Lista de teste
1. A carinha aparece no alto da tela e o download termina.
2. "Rainexa, abre a calculadora."
3. "Rainexa, me liga." Depois, sem o nome: "procura um vídeo de violão no YouTube".
4. "Abre o Bloco de Notas e escreve um poema curto." No meio, mexa o mouse: ela espera e volta sozinha.
5. "Rainexa, para." E depois: "Rainexa, continua."
6. Um curso curto.

Se algo falhar, mande um print e diga qual foi o item.

## Créditos
- [FreeFlow](https://github.com/zachlatta/freeflow), de Zach Latta, e o porte pra Windows
  [blackenedstrang/freeflow](https://github.com/blackenedstrang/freeflow), licença MIT (arquivo `LICENSE`).
- Reconhecimento de voz: [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache-2.0) com o modelo
  [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3), da NVIDIA (CC-BY-4.0). Descompactação: SharpZipLib (MIT).
- Jeito de escrever: ideias da skill [humanizer](https://github.com/blader/humanizer), de Siqi Chen (MIT), adaptadas pro português falado.
