namespace Paradigm.Enterprise.Cli;

internal sealed class NewCommandHandler(
    TextReader input, TextWriter prompts, bool inputRedirected,
    Func<IReadOnlyList<string>, CancellationToken, Task<(int ExitCode, string Output, string Error)>> runDotNet)
    : CliCommandHandler<NewOptions>
{
    #region Properties

    public override string Route => "new";

    #endregion

    #region Overrides

    public override async Task<CommandResponse> ExecuteAsync(NewOptions options, CancellationToken cancellationToken)
    {
        var catalog = WebApiTemplateCatalog.Default;
        var interactive = !options.NonInteractive && !inputRedirected && options.Format == OutputFormat.Text;
        try
        {
            var name = options.Name;
            if (interactive && string.IsNullOrWhiteSpace(name))
                name = await ReadAsync("Solution name", null, cancellationToken);
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("'new' requires --name when input is noninteractive.");
            var output = options.Output;
            if (interactive && string.IsNullOrWhiteSpace(output))
                output = await ReadAsync("Output directory", "src/api", cancellationToken);
            output = Path.GetFullPath(string.IsNullOrWhiteSpace(output) ? "src/api" : output);
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var parameter in catalog.Parameters)
            {
                var value = options.Parameters.TryGetValue(parameter.Name, out var selected) ? selected : parameter.DefaultValue;
                if (interactive && !options.Parameters.ContainsKey(parameter.Name))
                {
                    await prompts.WriteLineAsync(parameter.Description);
                    value = await ReadParameterAsync(parameter, cancellationToken);
                }
                values.Add(parameter.Name, parameter.Normalize(value));
            }
            if (values["Redis"] == "true" || values["Storage"] == "true") values["Aspire"] = "true";

            var arguments = new List<string> { "new", catalog.ShortName, "--name", name, "--output", output };
            foreach (var parameter in catalog.Parameters)
                if (values[parameter.Name].Length > 0)
                    arguments.AddRange(["--" + parameter.Option, values[parameter.Name]]);
            var preview = await runDotNet([.. arguments, "--dry-run"], cancellationToken);
            if (preview.ExitCode != 0) return Failure(preview.Output + preview.Error);
            if (options.DryRun)
                return ResponseFactory.Create(Route, [], [new("template-preview", name, preview.Output)], []);
            if (interactive)
            {
                await prompts.WriteLineAsync($"Create {name} in {output}");
                foreach (var parameter in catalog.Parameters)
                    await prompts.WriteLineAsync($"  {parameter.Label}: {values[parameter.Name]}");
                await prompts.WriteLineAsync(preview.Output);
                var confirm = await ReadAsync("Generate this solution? (y/N)", "n", cancellationToken);
                if (!confirm.Equals("y", StringComparison.OrdinalIgnoreCase) && !confirm.Equals("yes", StringComparison.OrdinalIgnoreCase))
                    return ResponseFactory.Create(Route, [], [new("template-canceled", name, "No files were generated.")], []);
            }
            var result = await runDotNet(arguments, cancellationToken);
            return result.ExitCode == 0
                ? ResponseFactory.Create(Route, [], [new("generated-solution", name, output), new("template-output", catalog.ShortName, result.Output)], [])
                : Failure(result.Output + result.Error);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return Failure(exception.Message);
        }
    }

    #endregion

    #region Private Methods

    private CommandResponse Failure(string detail) => ResponseFactory.Create(Route, [], [],
        [new("PE9001", "error", $"Template creation failed. Install the matching Paradigm.Enterprise.Templates.WebApi package with 'dotnet new install' if it is missing. {detail}")]);

    private async Task<string> ReadParameterAsync(TemplateParameter parameter, CancellationToken cancellationToken)
    {
        var choices = parameter.IsBoolean ? " (true/false)" : parameter.Choices.Count > 0 ? $" ({string.Join('/', parameter.Choices)})" : string.Empty;
        while (true)
        {
            var value = await ReadAsync(parameter.Label + choices, parameter.DefaultValue, cancellationToken);
            if (parameter.IsBoolean)
                value = value.ToLowerInvariant() switch { "y" or "yes" => "true", "n" or "no" => "false", _ => value };
            try { return parameter.Normalize(value); }
            catch (ArgumentException exception) { await prompts.WriteLineAsync(exception.Message); }
        }
    }

    private async Task<string> ReadAsync(string label, string? defaultValue, CancellationToken cancellationToken)
    {
        while (true)
        {
            await prompts.WriteAsync($"{label}{(defaultValue is null ? "" : $" [{defaultValue}]")}: ");
            await prompts.FlushAsync(cancellationToken);
            var line = await input.ReadLineAsync(cancellationToken)
                ?? throw new InvalidOperationException("Wizard input ended. No files were generated.");
            if (!string.IsNullOrWhiteSpace(line)) return line.Trim();
            if (defaultValue is not null) return defaultValue;
        }
    }

    #endregion
}
