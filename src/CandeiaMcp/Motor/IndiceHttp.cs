using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CandeiaMcp.Motor;

/// <summary>Falha ao obter o índice: rede, arquivo ausente ou hash que não confere.</summary>
public sealed class IndiceException(string mensagem, Exception? causa = null) : Exception(mensagem, causa);

/// <summary>
/// Baixa os arquivos do índice publicado, confere o sha256 contra o manifesto e guarda uma cópia em disco.
/// O servidor de dados vê qual arquivo foi pedido, nunca o endereço consultado.
/// </summary>
public sealed class IndiceHttp(HttpClient http, string pastaCache)
{
    // A pasta do índice é versionada (v1) e publicada como imutável, por isso o cache não expira.
    public const string UrlPadrao = "https://dados.lucasrikelmi.dev/cnefe2022/v1/";
    private const string Manifesto = "manifesto.json";

    private Dictionary<string, string>? _hashes;

    public static IndiceHttp CriarPadrao()
    {
        var baseUrl = Environment.GetEnvironmentVariable("CANDEIA_BASE") ?? UrlPadrao;
        var http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/"),
            Timeout = TimeSpan.FromSeconds(60),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("candeia-mcp/0.1");

        // Índices de endereços diferentes não podem dividir o mesmo cache.
        var chave = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(http.BaseAddress.ToString())))[..12];
        var raiz = Environment.GetEnvironmentVariable("CANDEIA_CACHE")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "candeia-mcp");
        return new IndiceHttp(http, Path.Combine(raiz, chave));
    }

    /// <summary>Devolve o conteúdo do arquivo como texto, já descomprimido.</summary>
    public string Ler(string caminho, CancellationToken ct)
    {
        if (caminho == Manifesto) return LerManifesto(ct);

        _hashes ??= ExtrairHashes(LerManifesto(ct));
        if (!_hashes.TryGetValue(caminho, out var esperado))
            throw new IndiceException($"O arquivo {caminho} não está no manifesto do índice.");

        var local = Path.Combine(pastaCache, caminho);
        if (File.Exists(local))
        {
            var guardado = File.ReadAllBytes(local);
            if (Sha256(guardado) == esperado) return Descomprimir(guardado);
        }

        var bytes = Baixar(caminho, ct);
        if (Sha256(bytes) != esperado)
            throw new IndiceException($"O sha256 de {caminho} não confere com o manifesto. O arquivo foi descartado.");
        Gravar(local, bytes);
        return Descomprimir(bytes);
    }

    private string LerManifesto(CancellationToken ct)
    {
        var local = Path.Combine(pastaCache, Manifesto);
        if (File.Exists(local))
        {
            var texto = File.ReadAllText(local);
            if (EhJson(texto)) return texto;
        }
        var bytes = Baixar(Manifesto, ct);
        var baixado = Descomprimir(bytes);
        if (!EhJson(baixado)) throw new IndiceException("O manifesto do índice veio em formato inesperado.");
        Gravar(local, Encoding.UTF8.GetBytes(baixado));
        return baixado;
    }

    private byte[] Baixar(string caminho, CancellationToken ct)
    {
        try
        {
            using var resposta = http.GetAsync(caminho, ct).GetAwaiter().GetResult();
            if (!resposta.IsSuccessStatusCode)
                throw new IndiceException($"O índice respondeu {(int)resposta.StatusCode} para {caminho}.");
            return resposta.Content.ReadAsByteArrayAsync(ct).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new IndiceException($"Sem acesso ao índice de dados ({caminho}). Verifique a conexão.", e);
        }
    }

    // Grava em arquivo temporário e renomeia, para outro processo nunca ler um arquivo pela metade.
    private static void Gravar(string destino, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            var temporario = $"{destino}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temporario, bytes);
            File.Move(temporario, destino, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Sem cache em disco a consulta ainda funciona, só baixa de novo na próxima vez.
        }
    }

    private static Dictionary<string, string> ExtrairHashes(string manifesto)
    {
        var hashes = new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(manifesto);
        foreach (var municipio in doc.RootElement.GetProperty("municipios").EnumerateObject())
        {
            if (!municipio.Value.TryGetProperty("arquivos", out var arquivos)) continue;
            var uf = municipio.Value.GetProperty("uf").GetString();
            var fatiado = municipio.Value.GetProperty("tipo").GetString() == "fatiado";
            var pasta = fatiado ? $"{uf}/{municipio.Name}/" : $"{uf}/";
            foreach (var a in arquivos.EnumerateArray())
                hashes[pasta + a.GetProperty("nome").GetString()] = a.GetProperty("sha256").GetString()!;
        }
        return hashes;
    }

    private static bool EhJson(string texto)
    {
        try { using var _ = JsonDocument.Parse(texto); return true; }
        catch (JsonException) { return false; }
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string Descomprimir(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return Encoding.UTF8.GetString(bytes);
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var leitor = new StreamReader(gzip, Encoding.UTF8);
        return leitor.ReadToEnd();
    }
}
