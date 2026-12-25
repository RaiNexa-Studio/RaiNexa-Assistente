# RaiNexa para Windows

Você fala "Rainexa, faz tal coisa" e ela faz no seu computador, olhando a tela. Versão de teste, pra uso pessoal.

## Baixar o programa
O botão verde **Code > Download ZIP** baixa o código-fonte, que **não instala**. O programa pronto fica aqui:

1. Entre na sua conta do GitHub e abra [esta página](https://github.com/leorochaa20111997-sketch/rainexa-voz-/actions/workflows/windows.yml?query=is%3Asuccess).
2. Clique no primeiro item da lista.
3. Role até **Artifacts** e clique em **RaiNexa-windows-x64**. O GitHub guarda cada versão por 14 dias.

## Instalar
1. Clique com o botão direito no ZIP baixado e escolha **Extrair tudo**.
2. Abra a pasta extraída e dê dois cliques no **RaiNexa.exe**.
3. Se o Windows avisar que não conhece o arquivo: **Mais informações > Executar assim mesmo**. O aviso aparece porque o
   programa não tem assinatura digital paga.
4. Clique em **Salvar e começar** e espere a carinha no alto da tela terminar de baixar o ouvido (490 MB, uma vez só).
5. Pra ela poder trabalhar, instale o Claude Code. Abra o **PowerShell** pelo menu Iniciar, cole uma linha por vez e entre
   com a sua assinatura:

       irm https://claude.ai/install.ps1 | iex
       claude

6. Feche a RaiNexa (clique na carinha > **Fechar a RaiNexa**), abra de novo e diga: "Rainexa, abre a calculadora".

O passo a passo completo, com ChatGPT, cursos e anotações no Word, está no [guia](windows/GUIA-PT.md).

## Créditos
Feito a partir do [FreeFlow](https://github.com/zachlatta/freeflow), de Zach Latta, e do porte pra Windows
[blackenedstrang/freeflow](https://github.com/blackenedstrang/freeflow), licença MIT. O README original está em
[README-FREEFLOW.md](README-FREEFLOW.md).
