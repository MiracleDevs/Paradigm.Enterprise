namespace Paradigm.Enterprise.Cli;

internal sealed record TemplateParameter(
    string Name, string Option, string Label, string Description, string DefaultValue, IReadOnlyList<string> Choices)
{
    #region Public Methods

    public string Normalize(string value)
    {
        if (Choices.Count > 0)
            return Choices.FirstOrDefault(choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"--{Option} must be one of: {string.Join(", ", Choices)}.");
        return bool.TryParse(value, out var boolean)
            ? boolean.ToString().ToLowerInvariant()
            : throw new ArgumentException($"--{Option} must be true or false.");
    }

    #endregion
}
