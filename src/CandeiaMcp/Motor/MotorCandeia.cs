using Jint;
using Jint.Native;
using Jint.Runtime;

namespace CandeiaMcp.Motor;

/// <summary>
/// Executa o candeia (JavaScript, sem alteração, em <c>candeia/</c>) dentro do .NET com o Jint.
/// O JavaScript só calcula. Rede, hash e cache ficam em <see cref="IndiceHttp"/>.
/// </summary>
public sealed class MotorCandeia(IndiceHttp indice) : IDisposable
{
    // Cada município em memória custa dezenas de MB. O disco cobre os demais.
    private const int MaxMunicipios = 3;
    private const string BaseFicticia = "indice:/";

    // Um Engine do Jint não aceita uso concorrente, e o cliente MCP pode chamar em paralelo.
    private readonly SemaphoreSlim _vez = new(1, 1);
    private readonly Dictionary<int, string> _textos = [];
    private int _proximoTexto;
    private Engine? _engine;
    private JsValue? _consultar;
    private CancellationToken _ct;

    /// <summary>Devolve o JSON exatamente como o candeia o produz.</summary>
    public async Task<string> GeocodificarAsync(
        string endereco, string municipio, string? bairro = null, string? cep = null, CancellationToken ct = default)
    {
        await _vez.WaitAsync(ct);
        try
        {
            return await Task.Run(() => Executar(endereco, municipio, bairro ?? "", cep ?? "", ct), ct);
        }
        finally
        {
            _vez.Release();
        }
    }

    private string Executar(string endereco, string municipio, string bairro, string cep, CancellationToken ct)
    {
        _ct = ct;
        try
        {
            _engine ??= Criar();
            return _engine.Invoke(_consultar!, endereco, municipio, bairro, cep).UnwrapIfPromise(ct).AsString();
        }
        catch (Exception e)
        {
            // Uma falha no meio do download deixa promessas penduradas no candeia. Recomeçar é mais
            // seguro que reaproveitar o estado, e o que já foi baixado continua em disco.
            Descartar();
            if (e is PromiseRejectedException rejeitada) throw new IndiceException(rejeitada.Message, e);
            throw;
        }
        finally
        {
            _textos.Clear();
        }
    }

    private Engine Criar()
    {
        var engine = new Engine(o => o.EnableModules(Path.Combine(AppContext.BaseDirectory, "candeia")));
        engine.SetValue("__baixar", new Func<string, int>(url =>
        {
            var id = _proximoTexto = (_proximoTexto + 1) & 0xFFFF;
            _textos[id] = indice.Ler(url[BaseFicticia.Length..], _ct);
            return id;
        }));
        engine.SetValue("__texto", new Func<int, string>(id => _textos.Remove(id, out var t) ? t : ""));

        // O candeia usa fetch e TextDecoder, que não existem no Jint. Os dois passam um número de
        // 2 bytes no lugar do conteúdo, para não copiar megabytes entre o .NET e o JavaScript.
        engine.Execute("""
            globalThis.fetch = async (url) => {
              const id = __baixar(url);
              return { ok: true, arrayBuffer: async () => new Uint8Array([0, id & 255, id >> 8]).buffer };
            };
            globalThis.TextDecoder = class { decode(b) { return __texto(b[1] | (b[2] << 8)); } };
            """);
        engine.Modules.Add("ponte", $$"""
            import { criarGeocodificador } from "./index.js";
            const geo = criarGeocodificador({
              base: "{{BaseFicticia}}", fetch: globalThis.fetch,
              verificarHash: false, // o C# já conferiu
              maxMunicipios: {{MaxMunicipios}},
            });
            export const consultar = async (endereco, municipio, bairro, cep) =>
              JSON.stringify(await geo.geocodificar(endereco, { municipio, bairro, cep }));
            """);
        _consultar = engine.Modules.Import("ponte").Get("consultar");
        return engine;
    }

    private void Descartar()
    {
        _engine?.Dispose();
        _engine = null;
        _consultar = null;
    }

    public void Dispose()
    {
        Descartar();
        _vez.Dispose();
    }
}
