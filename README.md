<p align="center"><img src="imagens/logo.png" width="420" alt="RaiNexa"></p>

# Rainexa

Você fala "Rainexa, faz tal coisa" e ela faz no seu computador Windows, olhando a tela. Fica ouvindo o tempo todo, mas só age
quando ouve o nome dela. Versão de teste, pra uso pessoal.

**Nesta página:** [Baixar](#1-baixar) · [Instalar](#2-instalar) · [Rodar](#3-rodar) · [Problemas](#problemas) ·
[Atualizar ou remover](#atualizar-ou-remover) · **[Guia completo de uso](COMO-USAR.md)**

## Precisa ter
- Windows 10 ou 11 de 64 bits, microfone e internet
- Uns 2 GB livres no disco
- Assinatura do Claude, do ChatGPT ou do Grok. Não usa chave de API

## 1. Baixar
> O botão verde **Code > Download ZIP** baixa o código, que **não instala**. O programa pronto fica no caminho abaixo.

1. Entre na sua conta do GitHub.
2. Abra a **[lista de versões prontas](https://github.com/leorochaa20111997-sketch/rainexa-voz-/actions/workflows/windows.yml?query=is%3Asuccess)** e clique na primeira.
3. Role até **Artifacts** e clique em **RaiNexa-windows-x64**.

Não precisa clicar em **Run workflow** nem **Re-run**: esses botões montam o programa nos servidores do GitHub, não no seu PC.
O GitHub guarda cada versão por 14 dias.

## 2. Instalar
**A Rainexa**
1. Clique com o botão direito no ZIP e escolha **Extrair tudo**.
2. Ponha o `RaiNexa.exe` numa pasta fixa, por exemplo `C:\RaiNexa`, e dê dois cliques nele. Não tem instalador, ele já abre.
3. Se aparecer uma tela azul do Windows: **Mais informações > Executar assim mesmo**. Ela aparece porque o programa não tem
   assinatura digital paga.
4. Confira as opções e clique em **Salvar e começar**. A opção **Fazer tudo sozinha** inclui apagar, enviar e comprar sem
   perguntar. Desmarque se não quiser.
5. Espere a carinha no alto da tela terminar de baixar o ouvido (490 MB, uma vez só).

<img src="imagens/instalacao.png" width="480" alt="Janela de instalação da Rainexa, com as contas, os limites e a escolha do modelo">

**A sua conta do Claude ou do ChatGPT**
1. Na mesma janela, em **Suas contas**, ela mostra o que já está instalado e conectado neste PC.
2. Se aparecer **Entrar** ou **Instalar e entrar**, clique. Abre uma janela preta e o seu navegador: autorize lá e pronto.
   Não feche a janela preta antes de terminar.

Pra trocar de conta, de modelo ou de esforço, e ver quanto resta do limite: clique na carinha, **Contas e limites**.
Veja [Contas, modelos e limites](COMO-USAR.md#7-contas-modelos-e-limites).

## 3. Rodar
Abra o `RaiNexa.exe`. Se você deixou marcado, ela abre sozinha com o Windows. Depois é só falar:

| Você diz | Ela faz |
|---|---|
| "Rainexa, abre a calculadora" | Abre na hora |
| "Rainexa, procura um vídeo de violão no YouTube" | Pesquisa |
| "Rainexa, faça esse curso completo e vá anotando no Word" | Faz as aulas e os exercícios e monta o arquivo do Word |
| "Rainexa, em que parte você tá?" | Responde sem parar o trabalho |
| "Rainexa, para" | Para na hora. A tecla **Esc** também |
| "Rainexa, continua" | Volta de onde parou |

A prova final que dá o certificado fica com você. O resto está no [guia completo](COMO-USAR.md).

## Problemas
| O que acontece | O que fazer |
|---|---|
| Baixei e não tem `RaiNexa.exe` | Você baixou o código. Siga o item 1 |
| Carinha cinza, olhos fechados | Microfone desligado. Windows: Configurações > Privacidade > Microfone, e libere para aplicativos |
| Ela não reage | Veja se o download do ouvido terminou. Fale "Rainexa" com calma e repita |
| Pede pra entrar na conta | Carinha, **Contas e limites**, e clique em **Entrar** |
| O limite acaba rápido | Em **Contas e limites**, escolha o modelo Haiku pra quem faz o trabalho e deixe o esforço em Baixo |
| Quer desligar o modo rápido | Carinha, **Configurações**, aba **RaiNexa**, **Modo rápido no que se repete** |
| Parou no meio | Veja se o site pediu login ou CAPTCHA. Se foi o limite da assinatura, ela espera renovar e continua sozinha |
| Fez algo estranho ou deu erro | Clique na carinha, **Ver o que eu fiz**. O diário mostra cada passo e o motivo do erro. Fica só no seu PC, sem o que ela digitou |
| O som do PC tá mudo | Na hora de ouvir uma aula ela liga o som baixinho e depois deixa como estava |

## Atualizar ou remover
- **Atualizar:** clique na carinha, **Fechar a RaiNexa**, e troque o `RaiNexa.exe` pelo novo. As configurações continuam.
- **Remover:** no menu da carinha, desmarque **Abrir junto com o Windows** e feche. Apague a pasta do programa,
  `%APPDATA%\RaiNexa` (configurações) e `%ProgramData%\RaiNexa` (o ouvido). As anotações ficam em `Documentos\RaiNexa`.

## Pra montar a partir do código
Só pra quem programa. Precisa do [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

    dotnet run --project tests/RaiNexa.Core.Tests
    dotnet publish src/RaiNexa.Windows -c Release -r win-x64 -o out

`src/RaiNexa.Core` é a inteligência, `src/RaiNexa.Windows` é o programa e `tests` são os testes. A cada envio, o GitHub testa e
monta tudo num Windows de verdade.

## Créditos
Licença MIT, em [LICENSE](LICENSE). Começou a partir do código aberto do FreeFlow, de Zach Latta. A licença pede pra manter o
aviso dele, e os créditos completos estão no fim do [guia](COMO-USAR.md#créditos).
