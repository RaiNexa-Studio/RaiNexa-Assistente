# RaiNexa para Windows

Fale e o computador faz: ditado por voz e um agente que olha a tela, age, confere o resultado e continua até terminar.
Versão de teste, para uso pessoal.

## 1. Instalar
1. Extraia o ZIP e ponha `RaiNexa.exe` em uma pasta fixa (ex.: `C:\RaiNexa`).
2. Abra. O Windows vai avisar que não conhece o arquivo, porque ele não tem assinatura digital paga:
   **Mais informações > Executar assim mesmo**.
3. Crie uma chave gratuita em https://console.groq.com/keys e cole na janela inicial. Ela transforma sua voz em texto.
4. Instale o Claude Code, que é a IA padrão. Abra o **PowerShell** e rode:

       irm https://claude.ai/install.ps1 | iex
       claude

   Faça o login com a sua assinatura e feche a janela.
5. Ícone perto do relógio > Settings > Dictation language: **Portuguese**.

## 2. Conversar
Com o **modo conversa** ligado (já vem assim), não precisa apertar nada. Chame **"Rainexa"** ou **"Nexa"** e fale:
- "Rainexa, abra o YouTube e procure aulas de violão"
- "Rainexa, faz esse curso completo por mim, etapa por etapa, e anota os pontos principais"

Ela responde em voz alta e continua ouvindo enquanto trabalha:

| Você diz | O que acontece |
|---|---|
| "Rainexa, como está indo?" | Responde sem parar o trabalho |
| "Rainexa, baixa os PDFs também" | Acrescenta à tarefa, sem parar |
| "Rainexa, abre meu e-mail" | Pausa a tarefa e faz a outra. No fim, pergunta se deve voltar |
| "Rainexa, para" | Pausa na hora |
| "Rainexa, continua" | Volta de onde parou |
| "Rainexa, cancela" | Desiste da tarefa |

Logo depois que ela termina ou faz uma pergunta, você tem uns 12 segundos para responder sem dizer o nome.
Use fone de ouvido se puder: o som das caixas pode atrapalhar.

**Ditar um texto:** segure **Ctrl direito**, fale e solte. O texto aparece onde está o cursor.
**Ctrl direito + Shift** liga e desliga sem segurar. Termine com "aperta enter" para enviar.

Para desligar a escuta: botão direito no ícone perto do relógio > **Modo conversa**.

## 3. Modo automático
No primeiro comando, o RaiNexa pergunta como você quer trabalhar:
- **Sim:** faz tudo sem pedir confirmação. Isso inclui apagar, enviar, publicar e comprar, se entender que a tarefa pede.
  Uma página com texto malicioso também pode tentar enganar a IA.
- **Não:** pede um "ok" antes das ações arriscadas.

**Para parar na hora: aperte Esc, mexa o mouse ou diga "Rainexa, para".** Depois é só dizer "continua".
No modo "Não", dá para responder "pode" ou "não" por voz. Dá para trocar o modo em Settings > RaiNexa.

## 4. Fazer um curso inteiro
Abra o curso já com o login feito e dê o comando. Ele:
- lê as aulas, toca os vídeos e ouve o áudio;
- baixa PDFs e materiais;
- responde os exercícios e os quizzes, e anota cada resposta com o porquê;
- marca as etapas como concluídas, segue para a próxima e fecha as abas que abriu.

As anotações ficam em `Documentos\RaiNexa`.

**A prova final do certificado é com você.** Ele faz o resto, prepara um guia de estudo, deixa a prova aberta sem iniciar
e avisa. Depois que passar, diga: "Rainexa, baixe o certificado e feche as abas".

Durante um curso, não use o mouse: mexer nele para o agente. Enquanto um vídeo está sendo ouvido, pode mexer.

## 5. Rotinas
Settings > RaiNexa > Rotinas, uma por linha:

    08:00 | abra meu e-mail e anote o que é urgente

O computador precisa estar ligado e com o RaiNexa aberto.

## 6. Outras IAs
Em Settings > RaiNexa:
- **ChatGPT (Plus/Pro):** instale o Node.js e rode `npm install -g @openai/codex` e depois `codex login`.
- **Gemini:** crie uma chave gratuita em https://aistudio.google.com/apikey e cole. O login do Gemini CLI não é usado
  porque o Google proíbe isso em outros programas e pode suspender a conta.

Cada tarefa gasta o limite da sua assinatura, e tarefas longas gastam bastante. Confira os termos de cada serviço.

## 7. Privacidade
- **Modo conversa:** o microfone fica aberto. Para achar o nome, o começo de cada fala perto dele (até 2 segundos) vai
  para o Groq, inclusive a voz de outras pessoas. Sem o nome, o resto não sai do PC. Avise quem estiver por perto.
- O áudio dos seus comandos, do ditado e das aulas também vai para o Groq.
- Nos comandos, **capturas da tela inteira** vão para a IA escolhida. Feche o que não quiser mostrar.
- No ditado, uma captura da janela ativa pode ir junto. Para desligar: Settings > **Use the active window as context**.
- Chaves e histórico ficam criptografados no seu PC.

## 8. Limites
- Ele vigia a tela cerca de 10 vezes por segundo no seu PC e reage quando ela muda, mas a IA recebe fotos da tela,
  não um vídeo contínuo.
- O uso gratuito do Groq tem limite de pedidos. Com muita conversa em volta, ela pode demorar a responder.
- Para em CAPTCHA, login e código por SMS.
- Não controla programas abertos como administrador.
- PowerShell vem desligado.

## 9. Lista de teste
1. Ditado no Bloco de Notas.
2. "Rainexa, abra o Bloco de Notas e escreva teste."
3. Mexa o mouse no meio de uma tarefa: ela deve parar. Diga "Rainexa, continua": ela deve voltar.
4. "Rainexa, abra a Wikipédia, procure fotossíntese e anote os pontos principais."
5. Um curso curto.

Se algo falhar, mande um print e diga qual foi o item.

## Créditos
Baseado no [FreeFlow](https://github.com/zachlatta/freeflow), de Zach Latta, e no porte para Windows
[blackenedstrang/freeflow](https://github.com/blackenedstrang/freeflow), ambos com licença MIT (arquivo `LICENSE`).
