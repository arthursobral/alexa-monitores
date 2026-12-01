#Requires -RunAsAdministrator
# Instala em Arquivos de Programas (só admin altera), abre no logon SEM privilégios e libera só o Echo no firewall.
# Rode de novo sempre que mudar o config.json ou o IP do Echo mudar.
$ErrorActionPreference = 'Stop'
$nome = 'Alexa Monitores (WeMo)'
$raiz = Split-Path $PSScriptRoot
$dest = "$env:ProgramFiles\AlexaMonitores"
$exe  = "$dest\AlexaMonitores.exe"
$pub  = "$raiz\publish\AlexaMonitores.exe"
if (-not (Test-Path $pub)) { throw 'Compile antes: dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish' }
if (-not (Test-Path "$raiz\config.json")) { throw 'Crie o config.json a partir do config.example.json.' }

$txt = [IO.File]::ReadAllText("$raiz\config.json") -replace '(?m)^\s*//.*$', ''
$cfg = $txt | ConvertFrom-Json
$ip  = [ipaddress]$cfg.echoIp
if ($ip.AddressFamily -ne 'InterNetwork') { throw 'echoIp precisa ser IPv4.' }
$mac = "$($cfg.echoMac)".ToUpper() -replace ':', '-'
if ($mac -notmatch '^([0-9A-F]{2}-){5}[0-9A-F]{2}$') { throw 'echoMac inválido: use seis pares separados por hífen.' }
if (-not $cfg.monitores) { throw 'Nenhum monitor no config.json.' }

# Placa que alcança o Echo; ele precisa estar na mesma rede (sem passar pelo roteador)
$rota  = Find-NetRoute -RemoteIPAddress "$ip" | Where-Object NextHop | Select-Object -First 1
if ($rota.NextHop -ne '0.0.0.0') { throw 'O Echo não está na mesma rede deste PC.' }
$placa = $rota.InterfaceAlias

& "$PSScriptRoot\remover.ps1" -Silencioso

# Número de série aleatório, mantido entre instalações para o Echo reconhecer o aparelho
$serie = $null
if (Test-Path "$dest\config.json") { $serie = ([IO.File]::ReadAllText("$dest\config.json") | ConvertFrom-Json).serie }
if (-not $serie) { $serie = 'AM' + [guid]::NewGuid().ToString('N').Substring(0, 9).ToUpper() }
$cfg | Add-Member serie $serie -Force
$cfg.echoIp = "$ip"; $cfg.echoMac = $mac

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item $pub $exe -Force
[IO.File]::WriteAllText("$dest\config.json", ($cfg | ConvertTo-Json -Depth 5))

# Prende o IP do Echo ao MAC: quem falsificar só o IP não recebe as respostas e não completa a conexão
Get-NetNeighbor -InterfaceAlias $placa -IPAddress "$ip" -ErrorAction SilentlyContinue | Remove-NetNeighbor -Confirm:$false
New-NetNeighbor -InterfaceAlias $placa -IPAddress "$ip" -LinkLayerAddress $mac -State Permanent | Out-Null

# Só este exe, só o IP do Echo, só esta placa, só estas portas
$regra = @{ DisplayName = $nome; Direction = 'Inbound'; Action = 'Allow'; Profile = 'Any'; Program = $exe; RemoteAddress = "$ip"; InterfaceAlias = $placa }
New-NetFirewallRule @regra -Protocol TCP -LocalPort 38877, 38878 | Out-Null
New-NetFirewallRule @regra -Protocol UDP -LocalPort 1900 | Out-Null

$user = "$env:USERDOMAIN\$env:USERNAME"
Register-ScheduledTask -TaskName $nome -Force `
    -Action    (New-ScheduledTaskAction -Execute $exe -WorkingDirectory $dest) `
    -Trigger   (New-ScheduledTaskTrigger -AtLogOn -User $user) `
    -Principal (New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited) `
    -Settings  (New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
                    -MultipleInstances IgnoreNew -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)) | Out-Null
Start-ScheduledTask $nome
'Instalado. Agora diga: "Alexa, descobrir dispositivos".'
