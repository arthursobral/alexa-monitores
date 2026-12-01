using System.Text.Json;

namespace AlexaMonitores;

// Códigos MCCS (VCP 60): a entrada do monitor em cada modo.
record MonitorCfg(string Display, uint Ligar, uint Desligar);

record Config(string EchoIp, string EchoMac, string Serie, string Nome, string NomeAlternar, MonitorCfg[] Monitores)
{
    public static Config Load(string path) =>
        JsonSerializer.Deserialize<Config>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip })
        ?? throw new InvalidDataException("config.json vazio");
}
