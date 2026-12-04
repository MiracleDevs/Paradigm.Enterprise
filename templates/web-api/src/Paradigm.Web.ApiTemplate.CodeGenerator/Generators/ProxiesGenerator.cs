using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSwag;
using NSwag.CodeGeneration.OperationNameGenerators;
using NSwag.CodeGeneration.TypeScript;

namespace Paradigm.Web.ApiTemplate.CodeGenerator.Generators;

internal sealed class ProxiesGenerator
{
    #region Fields

    private readonly IConfiguration _configuration;
    private readonly ILogger<ProxiesGenerator> _logger;

    #endregion

    #region Constructors

    public ProxiesGenerator(IConfiguration configuration, ILogger<ProxiesGenerator> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    #endregion

    #region Public Methods

    public async Task GenerateCodeAsync()
    {
        try
        {
            var configuration = _configuration.GetRequiredSection("proxiesGenerator");
            var swaggerUrl = configuration.GetValue<string>("swaggerUrl");
            ArgumentException.ThrowIfNullOrWhiteSpace(swaggerUrl);
            // Paths in appsettings.json are relative to this code-generator project.
            var outputPath = configuration.GetValue<string>("outputFile");
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
            var outputFile = Path.GetFullPath(outputPath);
            var settings = configuration.GetRequiredSection("typeScriptClient").Get<TypeScriptClientGeneratorSettings>()
                ?? throw new InvalidOperationException("Configure proxiesGenerator.typeScriptClient.");
            if (!string.IsNullOrWhiteSpace(settings.TypeScriptGeneratorSettings.ExtensionCode))
                settings.TypeScriptGeneratorSettings.ExtensionCode = await File.ReadAllTextAsync(
                    Path.GetFullPath(settings.TypeScriptGeneratorSettings.ExtensionCode));
            settings.TypeScriptGeneratorSettings.ExtensionCode ??= string.Empty;
            settings.OperationNameGenerator = new MultipleClientsFromFirstTagAndOperationIdGenerator();

            _logger.LogInformation("Generating TypeScript proxies into {OutputFile}.", outputFile);
            var document = await OpenApiDocument.FromUrlAsync(swaggerUrl);
            var code = new TypeScriptClientGenerator(document, settings).GenerateFile();
            Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
            await File.WriteAllTextAsync(outputFile, code);
            _logger.LogInformation("TypeScript proxy generation completed.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "TypeScript proxy generation failed.");
            throw;
        }
    }

    #endregion
}
