using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CandeiaMcp.Motor;

namespace CandeiaMcp.Testes;

/// <summary>Servidor de dados em memória, com uma cidade fictícia no código de Trindade (GO).</summary>
public sealed class IndiceFalso : HttpMessageHandler
{
    public const string Codigo = "5221403";
    private const string Arquivo = $"/v1/GO/{Codigo}.json.gz";

    private readonly Dictionary<string, byte[]> _arquivos = [];
    public List<string> Pedidos { get; } = [];
    public bool SemRede { get; set; }
    public string Pasta { get; } = Path.Combine(Path.GetTempPath(), "candeia-teste-" + Guid.NewGuid().ToString("N"));

    public IndiceFalso()
    {
        object Ponto(string n, double lat) =>
            new { tp = "rua", n, q = (string?)null, l = (string?)null, b = "centro", c = "75380000", la = lat, lo = -49.49, g = 1, k = 1 };
        var cidade = new Dictionary<string, object[]> { ["das flores"] = [Ponto("100", -16.650), Ponto("200", -16.651)] };
        var bytes = Gzip(JsonSerializer.Serialize(cidade));
        _arquivos[Arquivo] = bytes;
        _arquivos["/v1/manifesto.json"] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            municipios = new Dictionary<string, object>
            {
                [Codigo] = new
                {
                    uf = "GO", tipo = "unico",
                    arquivos = new[] { new { nome = $"{Codigo}.json.gz", sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) } },
                },
            },
        });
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
