using CandeiaMcp.Dados;
using CandeiaMcp.Ferramentas;
using CandeiaMcp.Motor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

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
    .WithTools<FerramentasCandeia>();

await builder.Build().RunAsync();
