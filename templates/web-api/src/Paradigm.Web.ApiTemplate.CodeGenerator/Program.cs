using Paradigm.Web.ApiTemplate.CodeGenerator;
using Paradigm.Web.ApiTemplate.CodeGenerator.Generators;
using Paradigm.Web.ApiTemplate.Data.Sample.Context;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var host = Host.CreateDefaultBuilder(args)
    .ConfigureServices((hostingContext, services) =>
    {
        services.AddTransient<JsonContextGenerator>();
        services.AddSingleton(typeof(SampleDbContext).Assembly);
        services.AddTransient<StoredProcedureMapperGenerator>();
#if (!NoApiDocs)
        services.AddTransient<ProxiesGenerator>();
#endif
        services.AddSingleton<Application>();
    })
    .Build();

await host.Services.GetRequiredService<Application>().ExecuteAsync();
