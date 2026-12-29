using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace CandeiaMcp.Testes;

/// <summary>Sobe o programa de verdade e conversa com ele por stdio, como um cliente MCP faz.</summary>
public sealed class ServidorTestes : IAsyncLifetime
{
    private McpClient _cliente = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _cliente = await McpClient.CreateAsync(new StdioClientTransport(new()
    {
        Command = "dotnet",
        Arguments = [Path.Combine(AppContext.BaseDirectory, "candeia-mcp.dll")],
    }), cancellationToken: Ct);

    public ValueTask DisposeAsync() => _cliente.DisposeAsync();

    private async Task<(bool Erro, string Texto)> Chamar(string nome, Dictionary<string, object?> args)
    {
        var r = await _cliente.CallToolAsync(nome, args, cancellationToken: Ct);
        return (r.IsError ?? false, string.Join("\n", r.Content.OfType<TextContentBlock>().Select(c => c.Text)));
    }

    [Fact]
    public async Task ListaAsTresFerramentas()
    {
        var nomes = (await _cliente.ListToolsAsync(cancellationToken: Ct)).Select(f => f.Name).Order();
        Assert.Equal(["buscar_municipio", "geocodificar_endereco", "resumir_cnefe"], nomes);
    }

    [Fact]
    public async Task ResumeUmaCidade()
    {
        var (erro, texto) = await Chamar("resumir_cnefe", new() { ["municipio"] = "Goiânia GO" });
        Assert.False(erro, texto);
        Assert.Equal("5208707", JsonDocument.Parse(texto).RootElement.GetProperty("codigoIbge").GetString());
    }

    [Fact]
    public async Task EnderecoVazioVoltaComoErro()
    {
        var (erro, texto) = await Chamar("geocodificar_endereco", new() { ["endereco"] = " ", ["municipio"] = "Goiânia GO" });
        Assert.True(erro);
        Assert.Contains("Informe o endereço", texto);
    }

    [Fact]
    public async Task MunicipioAmbiguoVoltaComoErroExplicado()
    {
        var (erro, texto) = await Chamar("geocodificar_endereco", new() { ["endereco"] = "Rua 1", ["municipio"] = "Bom Jesus" });
        Assert.True(erro);
        Assert.Contains("Bom Jesus (PI)", texto);
    }
}
