# Roteiro para o Claude Code

Este arquivo é para um agente (Claude Code) instalar o projeto **junto com a pessoa**, no Windows.
Pessoa: abra o Claude Code na pasta clonada e peça *"Leia o INSTALAR-COM-CLAUDE.md e instale para mim"*.

## Regras

1. **Leia antes de agir:** `README.md`, `src/` e `scripts/`. Explique em poucas linhas o que será instalado.
2. **Trocar a entrada de um monitor apaga a tela da pessoa.** Antes de cada teste, diga o que vai acontecer, peça um "sim" e
   ensine a voltar pelo botão do monitor. Um monitor por vez.
3. **Administrador:** não tente contornar o UAC. Mostre o comando e peça para a pessoa rodar ou aprovar a janela.
4. **Privacidade:** IP, MAC, nome do PC e `config.json` ficam no computador. Não faça commit, não publique, não mande para
   serviços externos e não ponha em exemplos. Confirme com `git check-ignore config.json`.
5. **Não enfraqueça a segurança:** nada de liberar o firewall para qualquer origem, escutar em todas as interfaces, rodar
   como administrador ou mexer no roteador. Se algo só funcionar assim, pare e explique.
6. **Não altere regras de firewall que já existiam.** Se achar uma larga demais, avise e deixe a pessoa decidir.
7. **Não suponha:** confirme cada resultado pelos comandos abaixo e diga o que não foi testado.
8. Antes de apagar ou sobrescrever algo que já exista (`config.json`, instalação anterior), pergunte.

## Passo 1: perguntas

Pergunte só o que não dá para descobrir:

- Qual é o modelo do Echo, e ele está na mesma rede do PC (não na de visitas)?
- Em qual entrada de cada monitor está o outro PC? (confirme no passo 3)
- Quais frases quer usar? Padrão: "modo trabalho", "modo pessoal" e "troca os monitores".

## Passo 2: compilar

```powershell
dotnet --list-sdks
dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Sem SDK do .NET 8 ou mais novo, peça para a pessoa instalar pelo site oficial e espere.

## Passo 3: monitores (só leitura)

```powershell
.\publish\AlexaMonitores.exe listar | Out-Host
```

O começo de cada linha é o identificador (`MODELO/UIDn`), que vai no `config.json`. **Nunca use o número do DISPLAY:** o Windows
renumera as telas ao reiniciar e o comando iria para o monitor errado. Linha com identificador vazio não pode ser usada.

Mostre uma tabela: identificador, posição, entrada atual e entradas aceitas. A posição ajuda a pessoa a saber qual é qual.
Se um monitor não responder, peça para ligar o DDC/CI no menu dele e tente de novo.

## Passo 4: testar a volta, um por vez

Peça para deixar o outro PC **ligado e acordado**. Depois do "sim":

```powershell
.\publish\AlexaMonitores.exe testar MODELO/UID 17 | Out-Host
```

O comando leva de 18 a 75 segundos; dê tempo de sobra ao timeout e não o interrompa no meio.
Só entra no `config.json` o monitor que disse **VOLTOU**. Avise que a volta com o outro PC suspenso não foi testada.

## Passo 5: achar o Echo

Peça o MAC pelo app Alexa (Dispositivos → Echo → configurações → Sobre) e ache o IP correspondente:

```powershell
Get-NetNeighbor -AddressFamily IPv4 | Where-Object State -ne Unreachable | Select-Object IPAddress, LinkLayerAddress, State, InterfaceAlias
```

Se ele não aparecer, descubra-o só **dentro da rede local** e com o consentimento da pessoa. O Echo costuma responder nas portas
TCP 4070, 55442 e 55443. **Confira o MAC com o do app:** liberar o aparelho errado é uma falha de segurança.

## Passo 6: configurar

Copie `config.example.json` para `config.json` e preencha. `desligar` = entrada **deste** PC; `ligar` = entrada do **outro** PC.
Confira com `git check-ignore config.json` (tem de responder `config.json`).

## Passo 7: testar sem rede e sem trocar telas

Copie o `config.json` para `publish\` acrescentando `"serie": "AMTESTE"`, e rode em segundo plano:

```powershell
$p = Start-Process .\publish\AlexaMonitores.exe -ArgumentList '--teste' -PassThru
```

O modo `--teste` escuta só no próprio PC e simula as trocas. Em `http://localhost:38877/setup.xml` deve aparecer o `nome`, e em
`http://localhost:38878/setup.xml` o `nomeAlternar`. Encerre com `Stop-Process -Id $p.Id` e apague o `publish\config.json`.

## Passo 8: instalar

Mostre o que o `instalar.ps1` faz (pasta protegida, MAC fixo, duas regras de firewall, tarefa no logon) e, com o "sim", a pessoa
roda num PowerShell **como administrador**:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\instalar.ps1
```

Depois confira **tudo** isto, sem administrador:

```powershell
Get-NetFirewallRule -DisplayName 'Alexa Monitores (WeMo)' | ForEach-Object { $_ | Get-NetFirewallAddressFilter; $_ | Get-NetFirewallPortFilter; $_ | Get-NetFirewallApplicationFilter; $_ | Get-NetFirewallInterfaceFilter }
(Get-ScheduledTask 'Alexa Monitores (WeMo)').Principal.RunLevel
Get-NetNeighbor -State Permanent -AddressFamily IPv4
Get-NetTCPConnection -State Listen -LocalPort 38877, 38878
netstat -ano -p UDP | Select-String ':1900'
```

- [ ] as duas regras têm como origem **só o IP do Echo**, com o caminho do exe e a placa certa
- [ ] a tarefa é `Limited`
- [ ] o IP do Echo está preso ao MAC certo
- [ ] as portas escutam **só no IP da rede local** do PC, nunca em todas as interfaces
- [ ] criar um arquivo em `$env:ProgramFiles\AlexaMonitores` sem administrador **falha**
- [ ] abrir `setup.xml` pelo IP do próprio PC é recusado (só o Echo entra) e a recusa aparece no log

## Passo 9: Alexa

Peça para a pessoa:

1. Dizer *"Alexa, descobrir dispositivos"* e olhar o app depois de 45 segundos, mesmo que ela diga que não achou.
2. Criar as rotinas da tabela do `README.md`.
3. Falar cada frase, com uns 20 segundos entre elas.

Confirme pelo log, que mostra o que chegou de verdade:

```powershell
Get-Content "$env:LOCALAPPDATA\AlexaMonitores\alexa.log" -Encoding UTF8 -Tail 20
```

Frase que "funcionou" mas não aparece no log está ligada a outro aparelho ou ação: corrija a rotina.

## Passo 10: encerrar

Peça para a pessoa reiniciar o PC quando puder e testar de novo: é o que confirma que a instalação sobrevive.

Resuma: o que foi instalado e onde, o que foi testado e o que não foi, os limites da seção **Segurança** do `README.md`, o que
fazer se o IP do Echo mudar e como remover (`scripts\remover.ps1`).
