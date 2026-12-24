# FreeFlow para Windows com comandos de voz e assinaturas de IA

Base: porte blackenedstrang/freeflow (MIT), do FreeFlow de Zach Latta. Versão de teste.

## 1. Instalar
1. Extraia o ZIP e mova `FreeFlow.exe` para uma pasta fixa (ex.: `C:\FreeFlow`).
2. Abra. O Windows SmartScreen vai avisar (o arquivo não é assinado): **Mais informações > Executar assim mesmo**.
3. Crie uma chave gratuita em https://console.groq.com/keys e cole na janela inicial.
   Ela é obrigatória: é o que transforma sua voz em texto.
4. Ícone perto do relógio > Settings > Dictation language: **Portuguese**.

## 2. Ditado
- Segure **Ctrl direito**, fale, solte.
- **Ctrl direito + Shift** liga e desliga sem segurar. **Esc** cancela.
- Termine com "aperta enter" para enviar.
- Modo de edição (ative em Shortcuts): selecione um texto e diga "deixe mais formal".

## 3. Usar sua assinatura (opcional)
Settings > General > **IA para texto e comandos**.

**Claude (Pro/Max)**, no PowerShell:

    irm https://claude.ai/install.ps1 | iex
    claude

Faça o login quando pedir. Modelo sugerido no FreeFlow: `haiku`.

**ChatGPT (Plus/Pro)**, precisa do Node.js instalado:

    npm install -g @openai/codex
    codex login

Cada uso consome o limite da sua assinatura. Confira os termos de uso de cada serviço.

## 4. Comandos de voz
Comece a frase com **"computador"**:
- "Computador, abra o bloco de notas e escreva lista de compras"
- "Computador, abra youtube.com"
- "Computador, salve este arquivo"

Aparece uma janela com as ações. **Nada roda sem você clicar em Executar.** Leia a lista,
principalmente quando houver texto digitado seguido de Enter em um terminal.

Limites desta versão:
- Não é o Skydive: não enxerga a tela ao vivo nem encadeia passos olhando o resultado.
  Faz um plano de até 10 ações e executa.
- Clicar pelo nome só funciona em programas que expõem os botões ao Windows.
- PowerShell vem desativado.
- Não controla programas abertos como administrador.

## 5. Privacidade
- O áudio vai para o Groq.
- Por padrão, título da janela, texto selecionado e **uma captura da janela ativa** também vão para o Groq,
  mesmo usando Claude ou ChatGPT. Para desligar: Settings > **Use the active window as context**.
- Nos comandos de voz, a IA recebe o nome da janela e os nomes dos botões visíveis.

## Atenção
Não use "Check for Updates": ele leva ao projeto base, sem as funções acima.

## Lista de teste
- [ ] Ditado no Bloco de Notas e no navegador
- [ ] "aperta enter"
- [ ] Modo de edição
- [ ] Claude e/ou ChatGPT como IA de texto
- [ ] Comando "computador, abra o bloco de notas"
- [ ] Cancelar um comando e confirmar que nada aconteceu

Se algo falhar: Settings > Run Log, e mande o texto do erro.
