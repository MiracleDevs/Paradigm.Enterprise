namespace Paradigm.Enterprise.Cli;

internal static class NewCommandLine
{
    #region Public Methods

    public static bool TryParse(string[] args, out ParsedCommand? command, out string? error)
    {
        command = null;
        error = null;
        string? name = null;
        string? output = null;
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        var nonInteractive = false;
        var dryRun = false;
        var format = OutputFormat.Text;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            for (var index = 0; index < args.Length; index++)
            {
                var option = args[index];
                if (option is "--help" or "-h")
                {
                    command = new("help", new HelpOptions());
                    return true;
                }
                if (!seen.Add(option)) throw new ArgumentException($"Option '{option}' was supplied more than once.");
                if (option == "--no-interactive") { nonInteractive = true; continue; }
                if (option == "--dry-run") { dryRun = true; continue; }
                var parameter = WebApiTemplateCatalog.Default.Parameters.FirstOrDefault(item => "--" + item.Option == option);
                string value;
                if (parameter is { Choices.Count: 0 } && (index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal)))
                    value = "true";
                else if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Option '{option}' requires a value.");
                else
                    value = args[index];
                switch (option)
                {
                    case "--name": name = value; break;
                    case "--output": output = value; break;
                    case "--format":
                        if (value is not ("text" or "json")) throw new ArgumentException("--format must be text or json.");
                        format = value == "json" ? OutputFormat.Json : OutputFormat.Text;
                        break;
                    default:
                        if (parameter is null) throw new ArgumentException($"Option '{option}' is not valid for 'new'.");
                        parameters.Add(parameter.Name, parameter.Normalize(value));
                        break;
                }
            }
            command = new("new", new NewOptions(name, output, parameters, nonInteractive, dryRun, format));
            return true;
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    #endregion
}
