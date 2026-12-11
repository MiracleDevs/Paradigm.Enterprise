using System.Text.Json;

namespace Paradigm.Enterprise.Cli;

internal sealed class WebApiTemplateCatalog
{
    #region Properties

    public static WebApiTemplateCatalog Default { get; } = new();
    public string ShortName { get; }
    public IReadOnlyList<TemplateParameter> Parameters { get; }

    #endregion

    #region Constructors

    private WebApiTemplateCatalog()
    {
        using var metadata = ReadResource("Paradigm.WebApiTemplate.json");
        using var aliases = ReadResource("Paradigm.WebApiTemplate.Cli.json");
        ShortName = metadata.RootElement.GetProperty("shortName").GetString()!;
        Parameters = metadata.RootElement.GetProperty("symbols").EnumerateObject()
            .Where(symbol => symbol.Value.GetProperty("type").GetString() == "parameter")
            .Select(symbol => new TemplateParameter(
                symbol.Name,
                aliases.RootElement.GetProperty("symbolInfo").GetProperty(symbol.Name).GetProperty("longName").GetString()!,
                symbol.Value.GetProperty("displayName").GetString()!,
                symbol.Value.GetProperty("description").GetString()!,
                symbol.Value.GetProperty("defaultValue").GetString()!,
                symbol.Value.TryGetProperty("choices", out var choices)
                    ? choices.EnumerateArray().Select(choice => choice.GetProperty("choice").GetString()!).ToArray()
                    : [],
                symbol.Value.GetProperty("datatype").GetString()!))
            .ToArray();
    }

    #endregion

    #region Private Methods

    private static JsonDocument ReadResource(string name)
    {
        using var stream = typeof(WebApiTemplateCatalog).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded template metadata '{name}' is missing.");
        return JsonDocument.Parse(stream);
    }

    #endregion
}
