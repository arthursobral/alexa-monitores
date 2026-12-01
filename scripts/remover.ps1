#Requires -RunAsAdministrator
# Desfaz tudo: programa, tarefa, regras de firewall e amarração de MAC.
param([switch]$Silencioso)   # usado pelo instalar.ps1: mantém a pasta
$ErrorActionPreference = 'Stop'
$nome = 'Alexa Monitores (WeMo)'
$dest = "$env:ProgramFiles\AlexaMonitores"

if (Get-ScheduledTask $nome -ErrorAction SilentlyContinue) { Unregister-ScheduledTask $nome -Confirm:$false }
Stop-Process -Name AlexaMonitores -Force -ErrorAction SilentlyContinue
Start-Sleep 1
$regras = @(Get-NetFirewallRule -DisplayName $nome -ErrorAction SilentlyContinue)
foreach ($r in $regras) {
    $ip = ($r | Get-NetFirewallAddressFilter).RemoteAddress
    Get-NetNeighbor -IPAddress $ip -State Permanent -ErrorAction SilentlyContinue | Remove-NetNeighbor -Confirm:$false
}
$regras | Remove-NetFirewallRule
if (-not $Silencioso) {
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    'Removido: programa, tarefa, regras de firewall e amarração de MAC.'
}
