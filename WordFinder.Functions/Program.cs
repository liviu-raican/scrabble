using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Hosting;

FunctionsApplicationBuilder builder = FunctionsApplication.CreateBuilder(args);

// ASP.NET Core integration lets the function stream its response (Server-Sent Events).
builder.ConfigureFunctionsWebApplication();

builder.Build().Run();
