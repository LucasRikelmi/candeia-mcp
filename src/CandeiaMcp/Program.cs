using CandeiaMcp.Dados;
using CandeiaMcp.Ferramentas;
using CandeiaMcp.Motor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

var builder = Host.CreateApplicationBuilder(args);

// No transporte stdio, a saída padrão é o canal do protocolo. Qualquer log ali quebra o cliente.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton(_ => IndiceHttp.CriarPadrao());
builder.Services.AddSingleton<MotorCandeia>();
builder.Services.AddSingleton(_ => BaseMunicipal.Carregar());

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithRequestFilters(f => f.AddCallToolFilter(proximo => async (pedido, ct) =>
    {
        // Entrada inválida é resposta esperada para o cliente, não defeito do servidor: não vai para o log.
        try { return await proximo(pedido, ct); }
        catch (McpException e) { return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = e.Message }] }; }
    }))
    .WithTools<FerramentasCandeia>();

await builder.Build().RunAsync();
