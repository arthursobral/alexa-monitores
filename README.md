# Alexa → monitores

Diga **"Alexa, modo trabalho"** e todos os seus monitores trocam de PC. Diga **"Alexa, modo pessoal"** e eles voltam.

Para quem tem **dois computadores ligados nos mesmos monitores**. Funciona pela rede local: sem conta em serviço de
terceiros, sem skill, sem abrir porta no roteador e sem comprar nada.

> **Usa o Claude Code?** Clone o repositório, abra o Claude Code na pasta e peça:
> *"Leia o INSTALAR-COM-CLAUDE.md e instale para mim."* Ele faz o passo a passo com você.

## Como funciona

```
 você ──voz──> Echo ──> nuvem da Amazon (entende a frase)
                │
                └──rede local──> este programa (finge ser uma tomada WeMo) ──DDC/CI──> monitores
```

- O programa se apresenta ao Echo como duas tomadas inteligentes: **Monitores** (ligar/desligar = os dois modos) e
  **Alternar telas** (ligar = inverte).
- A troca usa **DDC/CI**, o canal de controle que passa pelo próprio cabo de vídeo.
- Depois de cada comando ele **lê a entrada e repete** se preciso: há monitores que respondem "ok" sem trocar.

## Requisitos

- Windows 10/11 e o [SDK do .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) (ou mais novo, com o runtime do .NET 8)
- Um Amazon Echo **na mesma rede** do PC. Testado com Echo Dot de 2ª geração; outros modelos **não foram testados**
- Monitores com DDC/CI ligado (costuma ficar no menu do próprio monitor) e cada PC numa entrada diferente

## Passo a passo

### 1. Compilar

```powershell
dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

### 2. Ver os monitores

Só lê, não troca nada:

```powershell
.\publish\AlexaMonitores.exe listar | Out-Host
```

O começo de cada linha é o identificador da tela (modelo e conector, como `ABC1234/UID256`). Ele não muda quando o Windows
renumera as telas; se você trocar o cabo de conector, rode de novo. Anote, para cada tela, o identificador, o código da entrada **deste PC** (a atual) e o da entrada do **outro PC**.

### 3. Testar a ida e a volta

Com o outro PC **ligado**, teste um monitor por vez. Ele vai para a outra entrada e volta sozinho em 15 segundos:

```powershell
.\publish\AlexaMonitores.exe testar MODELO/UID 17 | Out-Host
```

Se disser **NÃO VOLTOU**, use o botão do monitor e deixe-o de fora: alguns param de ouvir este PC quando saem dele.

### 4. Achar o IP e o MAC do Echo

No app Alexa: **Dispositivos → seu Echo → configurações → Sobre**. O MAC aparece ali; o IP, em alguns modelos, também.
Se não aparecer o IP, procure o MAC na lista de vizinhos do PC:

```powershell
Get-NetNeighbor -AddressFamily IPv4 | Where-Object State -ne Unreachable | Sort-Object LinkLayerAddress
```

### 5. Configurar

Copie `config.example.json` para `config.json` e preencha. O `config.json` está no `.gitignore`: **não publique esse arquivo**.

| Campo | O que é |
|---|---|
| `echoIp`, `echoMac` | do passo 4; o MAC com seis pares separados por hífen |
| `nome`, `nomeAlternar` | como os aparelhos aparecem no app Alexa |
| `monitores[].display` | do passo 2 |
| `monitores[].ligar` | código da entrada do **outro PC** |
| `monitores[].desligar` | código da entrada **deste PC** |

Códigos comuns: `1` VGA, `3` DVI, `15` DisplayPort 1, `16` DisplayPort 2, `17` HDMI 1, `18` HDMI 2. Nem todo monitor segue
a tabela: confie no passo 2.

### 6. Instalar

Num **PowerShell como administrador**, na pasta do projeto:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\instalar.ps1
```

### 7. Na Alexa

1. *"Alexa, descobrir dispositivos"* e espere uns 45 segundos. Devem aparecer **Monitores** e **Alternar telas**.
2. No app, em **Mais → Rotinas → +**, crie:

| Quando você disser | A Alexa vai (Casa inteligente) |
|---|---|
| "modo trabalho" | Monitores → **Ligar** |
| "modo pessoal" | Monitores → **Desligar** |
| "troca os monitores" | Alternar telas → **Ligar** |

## Segurança

O protocolo WeMo **não tem senha**. Estas são as travas que compensam isso:

- **Firewall:** só o IP do Echo, só este programa, só a placa de rede que o alcança, só as portas TCP 38877/38878 e UDP 1900.
- **O programa confere o IP de novo** e só escuta em IPv4, no endereço da rede local.
- **IP preso ao MAC do Echo:** falsificar só o IP não basta para completar uma conexão.
- **Sem privilégios de administrador**, instalado numa pasta que só administradores alteram.
- **Só troca monitores.** Nada recebido pela rede vira comando, caminho ou arquivo.
- **Limites:** pedido de até 8 KB, 4 segundos por conexão e uma troca a cada 5 segundos.

O que **não** está protegido:

- Alguém **já dentro da sua rede** que falsifique o IP **e** o MAC do Echo poderia trocar suas telas.
- **Qualquer voz** perto do Echo aciona as rotinas.
- Um programa malicioso já rodando no seu PC não precisa da Alexa para trocar as telas.

**Não redirecione essas portas no roteador.** Confira também se não há regras largas demais no seu firewall; regras que
liberam o Python ou o Node para qualquer origem são comuns e não dependem deste projeto.

## Problemas comuns

| Sintoma | O que ver |
|---|---|
| A Alexa não acha os aparelhos | Echo e PC na mesma rede (não na de visitas)? O IP do `config.json` ainda é o do Echo? Tente descobrir de novo e olhe o app, mesmo que ela diga que não achou |
| Parou de responder | O IP do Echo mudou: corrija o `config.json` e rode o `instalar.ps1`. Se mudou o do PC, peça para descobrir de novo |
| Parou depois de reiniciar, com "soquete" ou "permissões de acesso" no log | O Windows reservou a porta: `netsh int ipv4 show excludedportrange protocol=tcp`. As portas deste projeto ficam fora da faixa dinâmica padrão para evitar isso |
| O app mostra "não responde" | Descubra de novo. Se continuar, apague os aparelhos no app, descubra e refaça a ação das rotinas |
| Um monitor não troca | DDC/CI ligado no menu dele? Trocou o cabo de conector? Rode `listar` e confira o identificador |
| Um monitor não volta | O outro PC está desligado ou suspenso? Sem sinal, alguns entram em standby e param de responder |
| A Alexa diz "ok" e nada acontece | Ela confirma antes de a troca terminar. Veja `%LOCALAPPDATA%\AlexaMonitores\alexa.log` |

## Remover

```powershell
powershell -ExecutionPolicy Bypass -File scripts\remover.ps1
```

Depois apague os aparelhos e as rotinas no app Alexa.

## Créditos

A emulação WeMo segue o que o projeto [fauxmo](https://github.com/n8henrie/fauxmo) documentou sobre a conversa entre o Echo e
essas tomadas. Alexa, Echo e WeMo são marcas de seus donos; este projeto não tem ligação com eles.
