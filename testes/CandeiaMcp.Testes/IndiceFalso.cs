using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CandeiaMcp.Motor;

namespace CandeiaMcp.Testes;

/// <summary>Servidor de dados em memória, com cidades fictícias nos códigos de Trindade e Goiânia (GO).</summary>
public sealed class IndiceFalso : HttpMessageHandler
{
    public const string Codigo = "5221403";
    public const string CodigoFatiado = "5208707";
    private const string Arquivo = $"/v1/GO/{Codigo}.json.gz";

    private readonly Dictionary<string, byte[]> _arquivos = [];
    public List<string> Pedidos { get; } = [];
    public bool SemRede { get; set; }
    public string Pasta { get; } = Path.Combine(Path.GetTempPath(), "candeia-teste-" + Guid.NewGuid().ToString("N"));

    public IndiceFalso()
    {
        static object[] Rua(string tipo, double lat, params string[] numeros) =>
            [.. numeros.Select((n, i) => (object)new
            {
                tp = tipo, n, q = (string?)null, l = (string?)null, b = "centro", c = "75380000",
                la = lat - i * 0.001, lo = -49.49, g = 1, k = 1,
            })];

        // Cidade pequena: um arquivo com todas as vias.
        var vias = new Dictionary<string, object[]>
        {
            ["das flores"] = Rua("rua", -16.650, "100", "200"),
            ["das acacias"] = Rua("rua", -16.700, "10", "20", "30"),
            ["ruy barbosa"] = Rua("rua", -16.750, "100", "200"),
            // 540 existe como número gravado, a ~20 km dos demais: era a armadilha do km lido como porta.
            ["br 153"] = [.. Rua("rodovia", -16.800, "10", "20", "30", "40"), .. Rua("rodovia", -17.000, "540")],
            // Ruas com o número de uma rodovia: a BR 153 está no índice, a BR 070 não.
            ["153"] = Rua("rua", -16.850, "10", "20", "30"),
            ["70"] = Rua("rua", -16.900, "10", "20", "30"),
            // Em Palmas e Brasília, a quadra faz parte do nome da via.
            ["26 qd 133"] = Rua("rua", -16.950, "10", "20", "30"),
            ["26"] = Rua("rua", -16.980, "10", "20", "30", "40", "50"),
            // Tem o lote 20, mas nenhuma casa 20.
            ["dos lotes"] =
            [
                .. new[] { "10", "20", "30" }.Select((l, i) => (object)new
                {
                    tp = "rua", n = (string?)null, q = "3", l, b = "centro", c = "75380000",
                    la = -17.100 - i * 0.001, lo = -49.49, g = 1, k = 1,
                }),
            ],
        };
        var cidade = Publicar(Arquivo, vias);

        // Cidade grande: a mesma via em duas grafias, em fatias diferentes. "c-2" tem mais pontos.
        const string pasta = $"/v1/GO/{CodigoFatiado}/";
        object[] poucos = Rua("rua", -16.100, "10", "20", "30"), muitos = Rua("rua", -16.300, "10", "20", "30", "40", "50", "60");
        object[] fatias =
        [
            Publicar(pasta + "index.json.gz", new
            {
                v = 1, cod = CodigoFatiado, entradas = 9, fatias = 2, centroide = new[] { -16.2, -49.49 },
                vias = new Dictionary<string, int[]> { ["c 2"] = [0, poucos.Length], ["c-2"] = [1, muitos.Length] },
                ceps = new Dictionary<string, object>(),
            }),
            Publicar(pasta + "f000.json.gz", new Dictionary<string, object[]> { ["c 2"] = poucos }),
            Publicar(pasta + "f001.json.gz", new Dictionary<string, object[]> { ["c-2"] = muitos }),
        ];

        _arquivos["/v1/manifesto.json"] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            municipios = new Dictionary<string, object>
            {
                [Codigo] = new { uf = "GO", tipo = "unico", arquivos = new[] { cidade } },
                [CodigoFatiado] = new { uf = "GO", tipo = "fatiado", arquivos = fatias },
            },
        });
    }

    /// <summary>Guarda o arquivo e devolve a entrada dele no manifesto.</summary>
    private object Publicar(string caminho, object conteudo)
    {
        var bytes = _arquivos[caminho] = Gzip(JsonSerializer.Serialize(conteudo));
        return new { nome = Path.GetFileName(caminho), sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) };
    }

    public IndiceHttp CriarIndice() => new(new HttpClient(this, false) { BaseAddress = new Uri("https://dados.teste/v1/") }, Pasta);

    public void Adulterar() => _arquivos[Arquivo] = Gzip("{}");

    public string CaminhoEmCache => Path.Combine(Pasta, "GO", $"{Codigo}.json.gz");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        if (SemRede) throw new HttpRequestException("sem rede");
        var caminho = pedido.RequestUri!.PathAndQuery;
        Pedidos.Add(caminho);
        return Task.FromResult(_arquivos.TryGetValue(caminho, out var b)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(b) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static byte[] Gzip(string texto)
    {
        using var saida = new MemoryStream();
        using (var gzip = new GZipStream(saida, CompressionMode.Compress)) gzip.Write(Encoding.UTF8.GetBytes(texto));
        return saida.ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        if (Directory.Exists(Pasta)) Directory.Delete(Pasta, true);
        base.Dispose(disposing);
    }
}
