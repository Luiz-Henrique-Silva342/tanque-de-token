# Tanque

Dois tanques de combustível em pixel art na tela do Windows: a **sessão** e a **semana** do Claude Code. Eles mostram quanto resta do limite do seu plano.

![Os tanques em vários níveis, do cheio ao quase vazio](docs/tanques.png)

## Baixar

[**Baixar o instalador**](https://github.com/Luiz-Henrique-Silva342/tanque-de-token/releases/latest/download/TanqueSetup.exe) para Windows de 64 bits, ou veja [todas as versões](https://github.com/Luiz-Henrique-Silva342/tanque-de-token/releases).

Ele instala só para o usuário atual, sem administrador. Como não tem assinatura digital, o SmartScreen pode avisar: clique em **Mais informações** e em **Executar assim mesmo**. Depois, [ligue a leitura do limite](#ler-o-limite-do-claude).

## O que ele mostra

A janela é pequena, sem bordas e fica sempre por cima das outras. Arraste para mudar de lugar.

| Cor | Quanto resta |
| --- | --- |
| Verde | mais de 50% |
| Amarelo | de 20% a 50% |
| Vermelho piscando | menos de 20% |

- **Passe o mouse:** tokens de hoje, das últimas 5 horas e dos últimos 7 dias, com o cache à parte.
- **Clique:** gasto por projeto e por modelo.
- **Roda do mouse:** muda o tamanho.
- **Botão direito:** configurações (quais tanques mostrar), iniciar com o Windows e sair.

Cada tanque avisa uma vez ao chegar a 20% e outra ao chegar a 5%.

## De onde vem o nível

São as porcentagens reais que o Claude Code mostra no **terminal**: a da sessão (5 horas) e a da semana. Nada é estimado; sem uma leitura que ainda valha, o tanque mostra "Sem leitura". Precisa da configuração abaixo.

Os tokens do quadro e da lista de gastos vêm dos registros deste computador. O uso no navegador ou em outra máquina não entra nessa soma.

## Ler o limite do Claude

O Claude Code entrega as porcentagens a um programa local, a *status line*. Precisa do Node.js e de um plano que informe os limites, como o Pro.

1. Copie `scripts/limites.js` para a pasta `.claude\tanque`, dentro da sua pasta de usuário. Se você usa a variável `CLAUDE_CONFIG_DIR`, a pasta é a `tanque` dentro dela.
2. Em `.claude\settings.json`, acrescente a chave abaixo com o seu nome de usuário:

```json
"statusLine": { "type": "command", "command": "node \"C:/Users/SEU-NOME/.claude/tanque/limites.js\"" }
```

3. Abra o `claude` no terminal e mande uma mensagem.

A porcentagem **só muda quando você usa o Claude Code no terminal**. O aplicativo para desktop não executa a *status line*, então o que você gasta nele ou no claude.ai só aparece na próxima mensagem pelo terminal. O quadro do mouse mostra quando o número mudou pela última vez. Se a sessão renovar e houver gasto novo sem leitura, o Tanque mostra "Sem leitura" naquele tanque em vez de adivinhar.

Dentro da mesma janela, o script só aceita números maiores, para um terminal antigo não desfazer uma leitura nova. Se você trocar de plano ou o limite for zerado antes da hora, apague `limites.json` em `.claude\tanque` e mande outra mensagem.

## Como ele conta

A mesma mensagem pode aparecer várias vezes no registro. Cada `message.id` conta uma vez só, e os subagentes entram na soma.

## Privacidade

O programa só lê os registros locais, não os altera e não acessa a internet. Ele não guarda o texto das conversas. Grava apenas as próprias preferências, em `%LOCALAPPDATA%\Tanque\config.json`, o tipo e o lugar de um erro inesperado, em `erro.txt`, e o início com o Windows, se você ligar essa opção. O `limites.js`, se você o configurar, grava só as porcentagens, os horários de renovação e a hora da leitura.

## Instalar e remover

O programa fica em `%LOCALAPPDATA%\Programs\Tanque`. Para atualizar, abra o instalador novo por cima.

Deixe o instalador sozinho em uma pasta antes de abrir. O Windows pode carregar arquivos que estejam ao lado de um programa, e a pasta de downloads costuma ter arquivos de várias origens.

Para remover, use **Configurações > Aplicativos** do Windows. Suas preferências são mantidas, caso queira instalar de novo.

## Compilar

Precisa do Windows e do SDK do .NET 10.

```powershell
dotnet run --project src\Tanque.App -- --demo
dotnet test tests\Tanque.Tests
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
```

O primeiro comando abre os tanques com dados de mentira. O último gera `dist\TanqueSetup.exe`.

## Licença

[MIT](LICENSE). A licença vale para o código deste projeto, não para as marcas das IAs.

As marcas pertencem às respectivas empresas; este projeto não tem ligação com elas.
